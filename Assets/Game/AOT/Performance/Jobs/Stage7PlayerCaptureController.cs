using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using TGF.Game.Contracts;
using Unity.Profiling.Memory;
using UnityEngine;
using UnityEngine.Networking.PlayerConnection;
using UnityEngine.Profiling;

namespace TGF.Game.Performance.Jobs
{
    /// <summary>
    /// Windows Development Player 的阶段七真实性能采集控制器。
    /// 仅在显式命令行开关存在时运行，避免正常玩家包产生额外采样开销。
    /// </summary>
    public sealed class Stage7PlayerCaptureController : MonoBehaviour
    {
        public const string CaptureSwitch = "-tgfStage7Capture";
        public const string OutputSwitch = "-tgfStage7Output";
        public const string SourceRevisionSwitch = "-tgfStage7SourceRevision";
        public const string BuildProfileSwitch = "-tgfStage7BuildProfile";
        public const string BuildNumberSwitch = "-tgfStage7BuildNumber";
        public const string BuildManifestSha256Switch = "-tgfStage7BuildManifestSha256";
        public const string AutoconnectProfilerSwitch = "-tgfStage7AutoconnectProfiler";
        public const string ReadyLogMarker = "[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY]";
        public const string FailureLogMarker = "[FRAMEWORK_STAGE7_PLAYER_CAPTURE_FAILED]";

        private const int EntityCount = 10_000;
        private const int WarmupFrames = 300;
        private const int MeasurementFrames = 300;
        private const int SnapshotTimeoutFrames = 1_800;
        private const int RawProfilerFlushTimeoutFrames = 600;
        private const int RequiredStableRawProfilerFrames = 5;
        private const int RawProfilerBufferBytes = 256 * 1024 * 1024;
        private const string RawProfilerFileName = "stage7-player.raw";
        private const string MetadataFileName = "capture-metadata.json";
        private const string SteadySnapshotFileName = "memory-steady.snap";
        private const string PeakSnapshotFileName = "memory-peak.snap";
        private const string ShutdownSnapshotFileName = "memory-after-shutdown.snap";

        private JobsBurstPerformanceService service;
        private SimulationCommandBatch workload;
        private string outputDirectory;
        private CaptureMetadata metadata;
        private CapturePhase phase;
        private int warmupFrameCount;
        private int measurementFrameCount;
        private int snapshotWaitFrames;
        private int rawProfilerWaitFrames;
        private int stableRawProfilerFrames;
        private long previousRawProfilerLength = -1L;
        private bool snapshotRequested;
        private bool profilerStarted;
        private bool memoryMetadataSubscribed;
        private bool completed;
        private string currentSnapshotName;
        private Stage7ProfilerSessionMetadata sessionMetadata;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateWhenRequested()
        {
            if (!HasArgument(CaptureSwitch))
            {
                return;
            }

            if (Application.platform != RuntimePlatform.WindowsPlayer)
            {
                Debug.LogError(
                    $"{FailureLogMarker} 阶段七目标 Player 采集仅允许 WindowsPlayer，当前为 {Application.platform}。");
                Application.Quit(2);
                return;
            }

            var host = new GameObject(nameof(Stage7PlayerCaptureController));
            DontDestroyOnLoad(host);
            host.AddComponent<Stage7PlayerCaptureController>();
        }

        private void Awake()
        {
            try
            {
                outputDirectory = RequireAbsoluteArgument(OutputSwitch);
                Directory.CreateDirectory(outputDirectory);
                workload = CreateWorkload();
                metadata = new CaptureMetadata
                {
                    schemaVersion = "1",
                    platform = "Windows",
                    unityVersion = Application.unityVersion,
                    deviceModel = SystemInfo.deviceModel,
                    operatingSystem = SystemInfo.operatingSystem,
                    buildProfile = RequireArgument(BuildProfileSwitch),
                    buildNumber = RequireArgument(BuildNumberSwitch),
                    buildManifestSha256 = RequireSha256Argument(BuildManifestSha256Switch),
                    sourceRevision = RequireArgument(SourceRevisionSwitch),
                    developmentBuild = Debug.isDebugBuild,
                    autoconnectProfiler = HasArgument(AutoconnectProfilerSwitch),
                    rawProfilerPath = Path.Combine(outputDirectory, RawProfilerFileName),
                    steadySnapshotPath = Path.Combine(outputDirectory, SteadySnapshotFileName),
                    peakSnapshotPath = Path.Combine(outputDirectory, PeakSnapshotFileName),
                    afterShutdownSnapshotPath = Path.Combine(outputDirectory, ShutdownSnapshotFileName),
                    entityCount = EntityCount,
                    warmupFrames = WarmupFrames,
                    requestedMeasurementFrames = MeasurementFrames,
                };
                if (!metadata.developmentBuild)
                {
                    throw new InvalidOperationException("阶段七 Player 采集必须从 Development Build 执行。");
                }

                if (!metadata.autoconnectProfiler)
                {
                    throw new InvalidOperationException(
                        "阶段七 Player 采集必须由已启用 Autoconnect Profiler 的构建编排启动。");
                }

                PopulateCaptureIdentity();
                MemoryProfiler.CreatingMetadata += OnCreatingMemorySnapshotMetadata;
                memoryMetadataSubscribed = true;
                StartProfiler();
                service = new JobsBurstPerformanceService();
                service.InitializeAsync(default).GetAwaiter().GetResult();
                metadata.captureStartedUtc = DateTimeOffset.UtcNow.ToString("O");
                phase = CapturePhase.Warmup;
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private void Update()
        {
            if (completed)
            {
                return;
            }

            try
            {
                switch (phase)
                {
                    case CapturePhase.Warmup:
                        ExecuteWorkloadFrame();
                        warmupFrameCount++;
                        if (warmupFrameCount >= WarmupFrames)
                        {
                            RequestSnapshot(CapturePhase.SteadySnapshot, metadata.steadySnapshotPath);
                        }

                        break;
                    case CapturePhase.Measuring:
                        ExecuteWorkloadFrame();
                        if (measurementFrameCount == 0)
                        {
                            metadata.firstMeasurementUnityFrame = Time.frameCount;
                        }

                        EmitMeasurementFrameMetadata(measurementFrameCount);
                        measurementFrameCount++;
                        if (measurementFrameCount >= MeasurementFrames)
                        {
                            metadata.lastMeasurementUnityFrame = Time.frameCount;
                            RequestSnapshot(CapturePhase.PeakSnapshot, metadata.peakSnapshotPath);
                        }

                        break;
                    case CapturePhase.ShuttingDown:
                        service.ShutdownAsync(default).GetAwaiter().GetResult();
                        service.Dispose();
                        service = null;
                        RequestSnapshot(CapturePhase.AfterShutdownSnapshot, metadata.afterShutdownSnapshotPath);
                        break;
                    case CapturePhase.WaitingForSnapshot:
                        snapshotWaitFrames++;
                        if (snapshotWaitFrames > SnapshotTimeoutFrames)
                        {
                            throw new TimeoutException("Memory Profiler 快照回调超时。");
                        }

                        break;
                    case CapturePhase.FinalizingRawProfiler:
                        FinalizeRawProfiler();
                        break;
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private void OnApplicationQuit()
        {
            StopProfiler();
            UnsubscribeMemoryMetadata();
            DisposeService();
        }

        private void ExecuteWorkloadFrame()
        {
            if (service == null || !service.IsInitialized)
            {
                throw new InvalidOperationException("阶段七采集性能服务未初始化。");
            }

            Profiler.BeginSample("TGF.Stage7.PlayerCapture.Tick");
            try
            {
                service.Submit(workload);
                service.Tick(Time.unscaledDeltaTime);
                JobsPerformanceDiagnostics diagnostics = service.Diagnostics;
                long expectedSequence = warmupFrameCount + measurementFrameCount + 1L;
                if (diagnostics.PublishedSequence != expectedSequence ||
                    diagnostics.PublishedEntityCount != EntityCount)
                {
                    throw new InvalidOperationException(
                        "阶段七采集工作负载发布诊断不一致：" +
                        $"期望序列 {expectedSequence}、实体 {EntityCount}，" +
                        $"实际序列 {diagnostics.PublishedSequence}、实体 {diagnostics.PublishedEntityCount}。");
                }
            }
            finally
            {
                Profiler.EndSample();
            }
        }

        private void RequestSnapshot(CapturePhase requestedPhase, string path)
        {
            if (snapshotRequested)
            {
                throw new InvalidOperationException("Memory Profiler 快照请求重入。");
            }

            if (PlayerConnection.instance.isConnected)
            {
                throw new InvalidOperationException(
                    "阶段七 Player 已连接 Editor，Memory Profiler 快照不会按本地路径落盘，拒绝继续采集。");
            }

            snapshotRequested = true;
            snapshotWaitFrames = 0;
            currentSnapshotName = Path.GetFileName(path);
            phase = CapturePhase.WaitingForSnapshot;
            string temporaryPath = Path.ChangeExtension(path, ".tmpsnap");
            DeleteIfExists(temporaryPath);
            DeleteIfExists(path);
            MemoryProfiler.TakeSnapshot(
                temporaryPath,
                (snapshotPath, succeeded) => OnSnapshotCompleted(
                    requestedPhase,
                    path,
                    temporaryPath,
                    snapshotPath,
                    succeeded),
                CaptureFlags.ManagedObjects |
                CaptureFlags.NativeObjects |
                CaptureFlags.NativeAllocations |
                CaptureFlags.NativeAllocationSites);
        }

        private void OnSnapshotCompleted(
            CapturePhase requestedPhase,
            string finalPath,
            string temporaryPath,
            string reportedPath,
            bool succeeded)
        {
            try
            {
                snapshotRequested = false;
                currentSnapshotName = null;
                if (!succeeded)
                {
                    throw new InvalidOperationException($"Memory Profiler 未成功写入快照：{finalPath}。");
                }

                string actualTemporaryPath = string.IsNullOrWhiteSpace(reportedPath) ? temporaryPath : reportedPath;
                if (!File.Exists(actualTemporaryPath))
                {
                    throw new FileNotFoundException("Memory Profiler 回调成功但临时快照文件不存在。", actualTemporaryPath);
                }

                if (!PathsEqual(actualTemporaryPath, temporaryPath))
                {
                    throw new InvalidOperationException(
                        $"Memory Profiler 返回了未请求的临时快照路径：{actualTemporaryPath}，期望为 {temporaryPath}。");
                }

                DeleteIfExists(finalPath);
                File.Move(actualTemporaryPath, finalPath);
                if (!File.Exists(finalPath) || new FileInfo(finalPath).Length <= 0L)
                {
                    throw new InvalidOperationException($"Memory Profiler 最终快照为空：{finalPath}。");
                }

                switch (requestedPhase)
                {
                    case CapturePhase.SteadySnapshot:
                        phase = CapturePhase.Measuring;
                        break;
                    case CapturePhase.PeakSnapshot:
                        phase = CapturePhase.ShuttingDown;
                        break;
                    case CapturePhase.AfterShutdownSnapshot:
                        CompleteCapture();
                        break;
                    default:
                        throw new InvalidOperationException($"未知快照阶段：{requestedPhase}。");
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private void CompleteCapture()
        {
            metadata.sampleFrameCount = measurementFrameCount;
            metadata.captureEndedUtc = DateTimeOffset.UtcNow.ToString("O");
            StopProfiler();
            rawProfilerWaitFrames = 0;
            stableRawProfilerFrames = 0;
            previousRawProfilerLength = -1L;
            phase = CapturePhase.FinalizingRawProfiler;
        }

        private void StartProfiler()
        {
            string rawPath = metadata.rawProfilerPath;
            if (File.Exists(rawPath))
            {
                File.Delete(rawPath);
            }

            Profiler.logFile = rawPath;
            Profiler.maxUsedMemory = RawProfilerBufferBytes;
            Profiler.enableBinaryLog = true;
            Profiler.enabled = true;
            if (!Profiler.enabled || !Profiler.enableBinaryLog)
            {
                throw new InvalidOperationException("阶段七 Player 未能启用二进制 Profiler 原始日志。");
            }

            Profiler.EmitSessionMetaData(
                Stage7ProfilerCaptureProtocol.StreamId,
                Stage7ProfilerCaptureProtocol.SessionTag,
                new[] { sessionMetadata });
            profilerStarted = true;
        }

        private void StopProfiler()
        {
            if (!profilerStarted)
            {
                return;
            }

            Profiler.enableBinaryLog = false;
            Profiler.enabled = false;
            profilerStarted = false;
        }

        private void FinalizeRawProfiler()
        {
            rawProfilerWaitFrames++;
            if (rawProfilerWaitFrames > RawProfilerFlushTimeoutFrames)
            {
                throw new TimeoutException("Profiler 原始日志在规定时间内未完成写入。");
            }

            if (!File.Exists(metadata.rawProfilerPath))
            {
                return;
            }

            long currentLength = new FileInfo(metadata.rawProfilerPath).Length;
            if (currentLength <= 0L)
            {
                return;
            }

            if (currentLength == previousRawProfilerLength)
            {
                stableRawProfilerFrames++;
            }
            else
            {
                previousRawProfilerLength = currentLength;
                stableRawProfilerFrames = 0;
            }

            if (stableRawProfilerFrames < RequiredStableRawProfilerFrames)
            {
                return;
            }

            metadata.rawProfilerBytes = currentLength;
            WriteMetadata();
            UnsubscribeMemoryMetadata();
            completed = true;
            Debug.Log(
                $"{ReadyLogMarker} raw={metadata.rawProfilerPath} frames={measurementFrameCount} " +
                $"steady={metadata.steadySnapshotPath} peak={metadata.peakSnapshotPath} " +
                $"shutdown={metadata.afterShutdownSnapshotPath}");
            Application.Quit(0);
        }

        private void Fail(Exception exception)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            metadata ??= new CaptureMetadata();
            metadata.failure = exception.ToString();
            metadata.captureEndedUtc = DateTimeOffset.UtcNow.ToString("O");
            try
            {
                if (!string.IsNullOrWhiteSpace(outputDirectory))
                {
                    WriteMetadata();
                }
            }
            catch (Exception metadataException)
            {
                Debug.LogError($"{FailureLogMarker} 无法写入失败元数据：{metadataException}");
            }
            finally
            {
                StopProfiler();
                UnsubscribeMemoryMetadata();
                DisposeService();
            }

            Debug.LogError($"{FailureLogMarker} {exception}");
            Application.Quit(2);
        }

        private void DisposeService()
        {
            if (service == null)
            {
                return;
            }

            service.Dispose();
            service = null;
        }

        private void WriteMetadata()
        {
            string path = Path.Combine(outputDirectory, MetadataFileName);
            File.WriteAllText(path, JsonUtility.ToJson(metadata, true), new UTF8Encoding(false));
        }

        private void PopulateCaptureIdentity()
        {
            byte[] bytes = Guid.NewGuid().ToByteArray();
            sessionMetadata = new Stage7ProfilerSessionMetadata
            {
                schemaVersion = Stage7ProfilerCaptureProtocol.SchemaVersion,
                captureIdPart0 = BitConverter.ToInt32(bytes, 0),
                captureIdPart1 = BitConverter.ToInt32(bytes, 4),
                captureIdPart2 = BitConverter.ToInt32(bytes, 8),
                captureIdPart3 = BitConverter.ToInt32(bytes, 12),
                requestedMeasurementFrames = MeasurementFrames,
                entityCount = EntityCount,
            };
            metadata.captureId = Convert.ToBase64String(bytes);
        }

        private void EmitMeasurementFrameMetadata(int measurementSequence)
        {
            if (!Profiler.enabled)
            {
                throw new InvalidOperationException("测量帧写入元数据时 Profiler 未启用。");
            }

            Profiler.EmitFrameMetaData(
                Stage7ProfilerCaptureProtocol.StreamId,
                Stage7ProfilerCaptureProtocol.FrameTag,
                new[]
                {
                    new Stage7ProfilerFrameMetadata
                    {
                        schemaVersion = Stage7ProfilerCaptureProtocol.SchemaVersion,
                        captureIdPart0 = sessionMetadata.captureIdPart0,
                        captureIdPart1 = sessionMetadata.captureIdPart1,
                        captureIdPart2 = sessionMetadata.captureIdPart2,
                        captureIdPart3 = sessionMetadata.captureIdPart3,
                        measurementSequence = measurementSequence,
                        unityFrame = Time.frameCount,
                    },
                });
        }

        private void OnCreatingMemorySnapshotMetadata(MemorySnapshotMetadata snapshotMetadata)
        {
            if (snapshotMetadata == null || string.IsNullOrWhiteSpace(currentSnapshotName))
            {
                return;
            }

            snapshotMetadata.Description =
                $"stage7|captureId={metadata.captureId}|snapshot={currentSnapshotName}|" +
                $"profile={metadata.buildProfile}|build={metadata.buildNumber}|revision={metadata.sourceRevision}|" +
                $"manifestSha256={metadata.buildManifestSha256}";
        }

        private void UnsubscribeMemoryMetadata()
        {
            if (!memoryMetadataSubscribed)
            {
                return;
            }

            MemoryProfiler.CreatingMetadata -= OnCreatingMemorySnapshotMetadata;
            memoryMetadataSubscribed = false;
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static SimulationCommandBatch CreateWorkload()
        {
            var commands = new SimulationCommand[EntityCount];
            for (var index = 0; index < EntityCount; index++)
            {
                int entityId = EntityCount - index;
                commands[index] = new SimulationCommand(
                    entityId,
                    SimulationCommandKind.SetPosition,
                    entityId % 100,
                    entityId / 100);
            }

            return new SimulationCommandBatch(commands);
        }

        private static string RequireAbsoluteArgument(string switchName)
        {
            string value = RequireArgument(switchName);
            if (!Path.IsPathFullyQualified(value))
            {
                throw new InvalidOperationException($"{switchName} 必须是绝对路径。");
            }

            return Path.GetFullPath(value);
        }

        private static string RequireArgument(string switchName)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], switchName, StringComparison.Ordinal))
                {
                    string value = arguments[index + 1];
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value;
                    }
                }
            }

            throw new InvalidOperationException($"缺少阶段七采集参数：{switchName}。");
        }

        private static string RequireSha256Argument(string switchName)
        {
            string value = RequireArgument(switchName).ToLowerInvariant();
            if (value.Length != 64 || value.Any(character => !Uri.IsHexDigit(character)))
            {
                throw new InvalidOperationException($"{switchName} 必须是 64 位十六进制 SHA-256。");
            }

            return value;
        }

        private static bool HasArgument(string switchName) =>
            Environment.GetCommandLineArgs().Any(argument =>
                string.Equals(argument, switchName, StringComparison.Ordinal));

        private static bool PathsEqual(string left, string right) =>
            string.Equals(
                Path.GetFullPath(left),
                Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);

        private enum CapturePhase
        {
            Warmup = 0,
            SteadySnapshot = 1,
            Measuring = 2,
            PeakSnapshot = 3,
            ShuttingDown = 4,
            AfterShutdownSnapshot = 5,
            WaitingForSnapshot = 6,
            FinalizingRawProfiler = 7,
        }

        [Serializable]
        private sealed class CaptureMetadata
        {
            public string schemaVersion;
            public string platform;
            public string unityVersion;
            public string deviceModel;
            public string operatingSystem;
            public string buildProfile;
            public string buildNumber;
            public string buildManifestSha256;
            public string sourceRevision;
            public bool developmentBuild;
            public bool autoconnectProfiler;
            public string rawProfilerPath;
            public string steadySnapshotPath;
            public string peakSnapshotPath;
            public string afterShutdownSnapshotPath;
            public int entityCount;
            public int warmupFrames;
            public int requestedMeasurementFrames;
            public string captureId;
            public int firstMeasurementUnityFrame;
            public int lastMeasurementUnityFrame;
            public int sampleFrameCount;
            public long rawProfilerBytes;
            public string captureStartedUtc;
            public string captureEndedUtc;
            public string failure;
        }
    }
}
