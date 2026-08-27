using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using TGF.Game.Contracts;
using TGF.Game.Performance.Jobs;
using Unity.Burst;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TGF.Game.Editor.Stage7
{
    public sealed class Stage7BenchmarkOutcome
    {
        public Stage7BenchmarkOutcome(
            int entityCount,
            double jobsMedianMilliseconds,
            double managedMedianMilliseconds,
            double allowedJobsMilliseconds,
            string snapshotSha256,
            bool passed)
        {
            EntityCount = entityCount;
            JobsMedianMilliseconds = jobsMedianMilliseconds;
            ManagedMedianMilliseconds = managedMedianMilliseconds;
            AllowedJobsMilliseconds = allowedJobsMilliseconds;
            SnapshotSha256 = snapshotSha256;
            Passed = passed;
        }

        public int EntityCount { get; }

        public double JobsMedianMilliseconds { get; }

        public double ManagedMedianMilliseconds { get; }

        public double AllowedJobsMilliseconds { get; }

        public string SnapshotSha256 { get; }

        public bool Passed { get; }
    }

    /// <summary>
    /// 固定数据集的编辑器基准。门禁采用相对基线和宽松绝对上限，只拦截明显退化。
    /// </summary>
    public static class Stage7BenchmarkRunner
    {
        public const int DefaultEntityCount = 10_000;
        public const int WorkloadSeed = 20_260_827;
        public const int WarmupCount = 2;
        public const int MeasurementCount = 7;
        public const double RelativeLimit = 12.0;
        public const double AbsoluteFloorMilliseconds = 250.0;
        public const string ReportPath = "Logs/Stage7/benchmark-report.json";
        public const string SourceRevisionEnvironmentVariable = "TGF_SOURCE_REVISION";

        [MenuItem("TGF/阶段7/运行一万对象基准")]
        public static void RunFromMenu()
        {
            Stage7BenchmarkOutcome outcome = Run(DefaultEntityCount, true);
            if (!outcome.Passed)
            {
                throw new InvalidOperationException(
                    $"阶段7基准未通过：Jobs 中位数 {outcome.JobsMedianMilliseconds:F3} ms，" +
                    $"宽松上限 {outcome.AllowedJobsMilliseconds:F3} ms。");
            }

            Debug.Log(
                $"[FRAMEWORK_STAGE7_BENCHMARK_READY] {outcome.EntityCount} 对象；" +
                $"Jobs {outcome.JobsMedianMilliseconds:F3} ms；" +
                $"托管参考 {outcome.ManagedMedianMilliseconds:F3} ms；" +
                $"报告 {ReportPath}。");
        }

        public static void RunForCli()
        {
            RunFromMenu();
        }

        public static Stage7BenchmarkOutcome Run(int entityCount, bool writeReport)
        {
            if (entityCount < DefaultEntityCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(entityCount),
                    $"阶段7基准至少需要 {DefaultEntityCount} 个对象。");
            }

            SimulationCommandBatch batch = CreateWorkload(entityCount);
            var jobsSamples = new double[MeasurementCount];
            var managedSamples = new double[MeasurementCount];
            SimulationSnapshot latest;
            using (var service = new JobsBurstPerformanceService())
            {
                service.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
                for (var index = 0; index < WarmupCount; index++)
                {
                    service.Reset();
                    service.Submit(batch);
                    service.Tick(1f / 60f);
                }

                for (var index = 0; index < MeasurementCount; index++)
                {
                    service.Reset();
                    service.Submit(batch);
                    long started = Stopwatch.GetTimestamp();
                    service.Tick(1f / 60f);
                    jobsSamples[index] = ElapsedMilliseconds(started);
                }

                latest = service.GetLatestSnapshot();
            }

            SimulationSnapshot managed = null;
            for (var index = 0; index < MeasurementCount; index++)
            {
                long started = Stopwatch.GetTimestamp();
                managed = ExecuteManagedReference(batch);
                managedSamples[index] = ElapsedMilliseconds(started);
            }

            string jobsHash = ComputeSnapshotSha256(latest);
            string managedHash = ComputeSnapshotSha256(managed);
            if (!string.Equals(jobsHash, managedHash, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Jobs/Burst 快照与托管参考不一致：{jobsHash} != {managedHash}。");
            }

            double jobsMedian = Median(jobsSamples);
            double managedMedian = Median(managedSamples);
            double allowed = Math.Max(
                AbsoluteFloorMilliseconds,
                managedMedian * RelativeLimit);
            bool passed = latest.Count == entityCount && jobsMedian <= allowed;
            var outcome = new Stage7BenchmarkOutcome(
                entityCount,
                jobsMedian,
                managedMedian,
                allowed,
                jobsHash,
                passed);
            if (writeReport)
            {
                WriteReport(outcome, jobsSamples, managedSamples);
            }

            return outcome;
        }

        private static SimulationCommandBatch CreateWorkload(int entityCount)
        {
            var ids = Enumerable.Range(1, entityCount).ToArray();
            var random = new System.Random(WorkloadSeed);
            for (var index = ids.Length - 1; index > 0; index--)
            {
                int swapIndex = random.Next(index + 1);
                (ids[index], ids[swapIndex]) = (ids[swapIndex], ids[index]);
            }

            var commands = new SimulationCommand[entityCount];
            for (var index = 0; index < ids.Length; index++)
            {
                int entityId = ids[index];
                commands[index] = new SimulationCommand(
                    entityId,
                    SimulationCommandKind.SetPosition,
                    entityId % 100,
                    entityId / 100);
            }

            return new SimulationCommandBatch(commands);
        }

        private static SimulationSnapshot ExecuteManagedReference(SimulationCommandBatch batch)
        {
            var positions = new Dictionary<int, ManagedPosition>(batch.Count);
            for (var index = 0; index < batch.Count; index++)
            {
                SimulationCommand command = batch[index];
                positions[command.EntityId] = new ManagedPosition(command.X, command.Y);
            }

            int[] ids = positions.Keys.OrderBy(item => item).ToArray();
            var entities = new SimulationEntitySnapshot[ids.Length];
            for (var index = 0; index < ids.Length; index++)
            {
                int entityId = ids[index];
                ManagedPosition position = positions[entityId];
                entities[index] = new SimulationEntitySnapshot(entityId, position.X, position.Y);
            }

            return new SimulationSnapshot(1, entities);
        }

        private static string ComputeSnapshotSha256(SimulationSnapshot snapshot)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false), true))
            {
                writer.Write(snapshot.Count);
                for (var index = 0; index < snapshot.Count; index++)
                {
                    SimulationEntitySnapshot entity = snapshot[index];
                    writer.Write(entity.EntityId);
                    writer.Write(entity.X);
                    writer.Write(entity.Y);
                }
            }

            stream.Position = 0;
            using SHA256 sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(stream).Select(value => value.ToString("x2")));
        }

        private static void WriteReport(
            Stage7BenchmarkOutcome outcome,
            double[] jobsSamples,
            double[] managedSamples)
        {
            string sourceRevision = ResolveSourceRevision();
            var report = new BenchmarkReport
            {
                schemaVersion = "2",
                unityVersion = Application.unityVersion,
                sourceRevision = sourceRevision,
                burstVersion = "1.8.30",
                collectionsVersion = "6.5.0",
                burstEnabled = BurstCompiler.IsEnabled,
                entitiesEnabled = false,
                workloadSeed = WorkloadSeed,
                entityCount = outcome.EntityCount,
                warmupCount = WarmupCount,
                measurementCount = MeasurementCount,
                relativeLimit = RelativeLimit,
                absoluteFloorMilliseconds = AbsoluteFloorMilliseconds,
                jobsSamplesMilliseconds = jobsSamples,
                managedSamplesMilliseconds = managedSamples,
                jobsMedianMilliseconds = outcome.JobsMedianMilliseconds,
                managedMedianMilliseconds = outcome.ManagedMedianMilliseconds,
                allowedJobsMilliseconds = outcome.AllowedJobsMilliseconds,
                snapshotSha256 = outcome.SnapshotSha256,
                passed = outcome.Passed,
            };

            string root = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            string path = Path.GetFullPath(Path.Combine(root, ReportPath));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        }

        private static string ResolveSourceRevision()
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            string headRevision = RunGit(root, "rev-parse", "--verify", "HEAD").Trim().ToLowerInvariant();
            if (headRevision.Length != 40 || headRevision.Any(character => !Uri.IsHexDigit(character)))
            {
                throw new InvalidOperationException("阶段7基准无法取得四十位 Git HEAD 修订号。");
            }

            string requestedRevision = Environment.GetEnvironmentVariable(SourceRevisionEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(requestedRevision) &&
                !string.Equals(requestedRevision, headRevision, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"{SourceRevisionEnvironmentVariable} 与当前 Git HEAD 不一致：" +
                    $"{requestedRevision} != {headRevision}。");
            }

            string status = RunGit(root, "status", "--porcelain", "--untracked-files=all");
            if (!string.IsNullOrWhiteSpace(status))
            {
                throw new InvalidOperationException("阶段7编辑器基准只允许在干净 Git 工作区生成可发布证据。");
            }

            return headRevision;
        }

        private static string RunGit(string root, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = string.Join(" ", arguments),
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 Git 进程。");
            string standardOutput = process.StandardOutput.ReadToEnd();
            string standardError = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Git 命令执行失败，退出码 {process.ExitCode}：{standardError.Trim()}。");
            }

            return standardOutput;
        }

        private static double Median(double[] values)
        {
            double[] ordered = (double[])values.Clone();
            Array.Sort(ordered);
            return ordered[ordered.Length / 2];
        }

        private static double ElapsedMilliseconds(long started) =>
            (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;

        private readonly struct ManagedPosition
        {
            public ManagedPosition(float x, float y)
            {
                X = x;
                Y = y;
            }

            public float X { get; }

            public float Y { get; }
        }

        [Serializable]
        private sealed class BenchmarkReport
        {
            public string schemaVersion;
            public string unityVersion;
            public string sourceRevision;
            public string burstVersion;
            public string collectionsVersion;
            public bool burstEnabled;
            public bool entitiesEnabled;
            public int workloadSeed;
            public int entityCount;
            public int warmupCount;
            public int measurementCount;
            public double relativeLimit;
            public double absoluteFloorMilliseconds;
            public double[] jobsSamplesMilliseconds;
            public double[] managedSamplesMilliseconds;
            public double jobsMedianMilliseconds;
            public double managedMedianMilliseconds;
            public double allowedJobsMilliseconds;
            public string snapshotSha256;
            public bool passed;
        }
    }
}
