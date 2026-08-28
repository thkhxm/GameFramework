using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TGF.Game.Performance.Jobs;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace TGF.Game.Editor.Stage7
{
    /// <summary>
    /// 将 Windows Player 的原始 Profiler 与 Memory Profiler 数据转换为可复核指标。
    /// Profile Analyzer 和 Memory Profiler 当前没有稳定的公开自动化 API，因此本类固定校验
    /// 1.4.0/1.1.12 的内部接口；任何接口或数据格式漂移都会抛出异常，绝不退回到估算值。
    /// </summary>
    public static class Stage7PlayerEvidenceImporter
    {
        public const string CaptureDirectoryEnvironmentVariable = "TGF_STAGE7_CAPTURE_DIRECTORY";
        public const string ImportReadyLogMarker = "[FRAMEWORK_STAGE7_PLAYER_EVIDENCE_IMPORTED]";
        private const string MetadataFileName = "capture-metadata.json";
        private const string SnapshotProgressFileName = "snapshot-progress.json";
        private const string RawProfilerFileName = "stage7-player.raw";
        private const string ProfileAnalyzerFileName = "stage7-player.pdata";
        private const string MetricsFileName = "target-metrics.json";
        private const string SummaryFileName = "analysis-summary.json";
        private const string MemoryProfilerPackage = "com.unity.memoryprofiler";
        private const string MemoryProfilerVersion = "1.1.12";
        private const string ProfileAnalyzerPackage = "com.unity.performance.profile-analyzer";
        private const string ProfileAnalyzerVersion = "1.4.0";

        [MenuItem("TGF/阶段7/导入 Windows Player 原始性能证据")]
        public static void ImportFromMenu()
        {
            string directory = EditorUtility.OpenFolderPanel("选择阶段7 Windows Player 采集目录", string.Empty, string.Empty);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                ImportOrThrow(directory);
            }
        }

        public static void ImportForCli()
        {
            string directory = Environment.GetEnvironmentVariable(CaptureDirectoryEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException(
                    $"缺少环境变量 {CaptureDirectoryEnvironmentVariable}，无法定位 Player 采集目录。");
            }

            ImportOrThrow(directory);
        }

        public static void ImportOrThrow(string captureDirectory)
        {
            string directory = Path.GetFullPath(captureDirectory ?? throw new ArgumentNullException(nameof(captureDirectory)));
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException($"阶段七采集目录不存在：{directory}。");
            }

            ValidateApiContract();
            var metadata = LoadMetadata(RequireFile(directory, MetadataFileName));
            ValidateMetadata(metadata, directory);
            var snapshotProgress = LoadSnapshotProgress(
                RequireFile(directory, SnapshotProgressFileName));
            ValidateSnapshotProgress(snapshotProgress, metadata);
            string rawPath = RequireExactPath(directory, RawProfilerFileName, metadata.rawProfilerPath);
            RequireFile(rawPath);
            ValidateRawProfilerEvidence(rawPath, metadata);

            string profileAnalyzerPath = Path.Combine(directory, ProfileAnalyzerFileName);
            ProfileAnalysisResult profile = ImportProfilerRaw(rawPath, profileAnalyzerPath, metadata);
            MemorySnapshotResult steady = ImportMemorySnapshot(
                RequireExactPath(directory, "memory-steady.snap", metadata.steadySnapshotPath),
                metadata,
                "memory-steady.snap");
            MemorySnapshotResult peak = ImportMemorySnapshot(
                RequireExactPath(directory, "memory-peak.snap", metadata.peakSnapshotPath),
                metadata,
                "memory-peak.snap");
            MemorySnapshotResult afterShutdown = ImportMemorySnapshot(
                RequireExactPath(directory, "memory-after-shutdown.snap", metadata.afterShutdownSnapshotPath),
                metadata,
                "memory-after-shutdown.snap");

            var metrics = new TargetMetrics
            {
                schemaVersion = "1",
                platform = metadata.platform,
                unityVersion = metadata.unityVersion,
                developmentBuild = metadata.developmentBuild,
                autoconnectProfiler = metadata.autoconnectProfiler,
                deviceModel = metadata.deviceModel,
                operatingSystem = metadata.operatingSystem,
                buildProfile = metadata.buildProfile,
                buildNumber = metadata.buildNumber,
                buildManifestSha256 = metadata.buildManifestSha256,
                sourceRevision = metadata.sourceRevision,
                sampleFrameCount = profile.sampleFrameCount,
                captureStartedUtc = metadata.captureStartedUtc,
                captureEndedUtc = metadata.captureEndedUtc,
                mainThreadMedianMilliseconds = profile.mainThreadMedianMilliseconds,
                renderThreadMedianMilliseconds = profile.renderThreadMedianMilliseconds,
                workerMedianMilliseconds = profile.workerMedianMilliseconds,
                applySimulationCommandsJobMedianMilliseconds = profile.applySimulationCommandsJobMedianMilliseconds,
                copyHashMapToStatesJobMedianMilliseconds = profile.copyHashMapToStatesJobMedianMilliseconds,
                gcAllocBytesPerFrame = profile.gcAllocBytesPerFrame,
                nativePeakBytes = peak.nativeCommittedBytes,
                nativeAfterShutdownBytes = afterShutdown.nativeCommittedBytes,
            };
            string metricsPath = Path.Combine(directory, MetricsFileName);
            WriteJson(metricsPath, metrics);
            WriteJson(Path.Combine(directory, SummaryFileName), new ImportSummary
            {
                schemaVersion = "1",
                rawProfilerPath = rawPath,
                profileAnalyzerPath = profileAnalyzerPath,
                steadyTotalCommittedBytes = steady.totalCommittedBytes,
                steadyNativeCommittedBytes = steady.nativeCommittedBytes,
                peakTotalCommittedBytes = peak.totalCommittedBytes,
                peakNativeCommittedBytes = peak.nativeCommittedBytes,
                afterShutdownTotalCommittedBytes = afterShutdown.totalCommittedBytes,
                afterShutdownNativeCommittedBytes = afterShutdown.nativeCommittedBytes,
                mainThreadMedianMilliseconds = profile.mainThreadMedianMilliseconds,
                renderThreadMedianMilliseconds = profile.renderThreadMedianMilliseconds,
                workerMedianMilliseconds = profile.workerMedianMilliseconds,
                applySimulationCommandsJobMedianMilliseconds = profile.applySimulationCommandsJobMedianMilliseconds,
                copyHashMapToStatesJobMedianMilliseconds = profile.copyHashMapToStatesJobMedianMilliseconds,
                gcAllocBytesPerFrame = profile.gcAllocBytesPerFrame,
                sampleFrameCount = profile.sampleFrameCount,
            });

            Debug.Log(
                $"{ImportReadyLogMarker} raw={rawPath} pdata={profileAnalyzerPath} metrics={metricsPath} " +
                $"frames={profile.sampleFrameCount}。");
        }

        /// <summary>
        /// 验证当前锁定包的内部自动化接口。此处不得放宽为名称相近的候选接口。
        /// </summary>
        public static void ValidateApiContract()
        {
            RequirePackageVersion(MemoryProfilerPackage, MemoryProfilerVersion);
            RequirePackageVersion(ProfileAnalyzerPackage, ProfileAnalyzerVersion);

            Type profilerDriver = RequireType("UnityEditor", "UnityEditorInternal.ProfilerDriver");
            RequireMethod(profilerDriver, "LoadProfile", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string), typeof(bool) });
            RequireMethod(profilerDriver, "GetRawFrameDataView", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(int), typeof(int) });
            RequireStaticProperty(profilerDriver, "firstFrameIndex");
            RequireStaticProperty(profilerDriver, "lastFrameIndex");

            Type analyzerAssemblyType = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProfileData");
            Type progressBar = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProgressBarDisplay");
            Type profilerWindow = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProfilerWindowInterface");
            RequireConstructor(progressBar, Type.EmptyTypes);
            RequireConstructor(profilerWindow, new[] { progressBar });
            RequireMethod(profilerWindow, "PullFromProfiler", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(int), typeof(int) });
            RequireMethod(analyzerAssemblyType, "Save", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string), analyzerAssemblyType });
            RequireMethod(analyzerAssemblyType, "GetFrameCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                Type.EmptyTypes);
            RequireMethod(analyzerAssemblyType, "OffsetToDisplayFrame", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(int) });
            RequireMethod(analyzerAssemblyType, "GetThreadNames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                Type.EmptyTypes);
            RequireMethod(analyzerAssemblyType, "Load", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string), analyzerAssemblyType.MakeByRefType() });
            FieldInfo latestVersion = analyzerAssemblyType.GetField(
                "latestVersion",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (latestVersion == null || Convert.ToInt32(latestVersion.GetValue(null), CultureInfo.InvariantCulture) != 9)
            {
                throw new MissingMemberException(analyzerAssemblyType.FullName, "latestVersion=9");
            }

            Type reader = RequireType(
                "Unity.MemoryProfiler.Editor",
                "Unity.MemoryProfiler.Editor.Format.QueriedSnapshot.FileReader");
            Type cachedSnapshot = RequireType(
                "Unity.MemoryProfiler.Editor",
                "Unity.MemoryProfiler.Editor.CachedSnapshot");
            Type summaryBuilder = RequireType(
                "Unity.MemoryProfiler.Editor",
                "Unity.MemoryProfiler.Editor.UI.AllMemorySummaryModelBuilder");
            RequireConstructor(reader, Type.EmptyTypes);
            RequireMethod(reader, "Open", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string) });
            RequireConstructor(cachedSnapshot, new[] { reader.GetInterfaces().Single(item => item.Name == "IFileReader") });
            RequireMethod(cachedSnapshot, "PostProcess", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(bool) });
            RequireConstructor(summaryBuilder, new[] { cachedSnapshot, cachedSnapshot });
            RequireMethod(summaryBuilder, "Build", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                Type.EmptyTypes);
        }

        private static RawMeasurementRange LocateRawMeasurementRange(
            Type profilerDriver,
            int firstRawFrame,
            int lastRawFrame,
            CaptureMetadata metadata)
        {
            Stage7ProfilerSessionMetadata expectedSession = ParseCaptureSessionMetadata(metadata);
            var records = new List<RawMeasurementRecord>();
            bool sessionFound = false;
            for (int rawFrame = firstRawFrame; rawFrame <= lastRawFrame; rawFrame++)
            {
                using (RawFrameDataView frameData = ProfilerDriver.GetRawFrameDataView(rawFrame, 0))
                {
                    if (!frameData.valid)
                    {
                        throw new InvalidOperationException($"原始 Profiler 第 {rawFrame} 帧缺少主线程数据。");
                    }

                    int sessionChunkCount = frameData.GetSessionMetaDataCount(
                        Stage7ProfilerCaptureProtocol.StreamId,
                        Stage7ProfilerCaptureProtocol.SessionTag);
                    if (sessionChunkCount != 1)
                    {
                        throw new InvalidOperationException(
                            $"原始 Profiler 第 {rawFrame} 帧的阶段七会话元数据块数应为 1，实际为 {sessionChunkCount}。");
                    }

                    var sessionChunk = frameData.GetSessionMetaData<Stage7ProfilerSessionMetadata>(
                        Stage7ProfilerCaptureProtocol.StreamId,
                        Stage7ProfilerCaptureProtocol.SessionTag,
                        0);
                    if (sessionChunk.Length != 1 || !SessionMetadataEquals(sessionChunk[0], expectedSession))
                    {
                        throw new InvalidOperationException($"原始 Profiler 第 {rawFrame} 帧的阶段七会话身份不匹配。");
                    }

                    sessionFound = true;
                    int frameChunkCount = frameData.GetFrameMetaDataCount(
                        Stage7ProfilerCaptureProtocol.StreamId,
                        Stage7ProfilerCaptureProtocol.FrameTag);
                    if (frameChunkCount == 0)
                    {
                        continue;
                    }

                    if (frameChunkCount != 1)
                    {
                        throw new InvalidOperationException(
                            $"原始 Profiler 第 {rawFrame} 帧的阶段七测量元数据块数应为 1，实际为 {frameChunkCount}。");
                    }

                    var frameChunk = frameData.GetFrameMetaData<Stage7ProfilerFrameMetadata>(
                        Stage7ProfilerCaptureProtocol.StreamId,
                        Stage7ProfilerCaptureProtocol.FrameTag,
                        0);
                    if (frameChunk.Length != 1)
                    {
                        throw new InvalidOperationException(
                            $"原始 Profiler 第 {rawFrame} 帧的阶段七测量元数据长度应为 1，实际为 {frameChunk.Length}。");
                    }

                    Stage7ProfilerFrameMetadata entry = frameChunk[0];
                    if (!FrameMetadataMatchesSession(entry, expectedSession))
                    {
                        throw new InvalidOperationException($"原始 Profiler 第 {rawFrame} 帧的阶段七测量身份不匹配。");
                    }

                    records.Add(new RawMeasurementRecord
                    {
                        rawFrame = rawFrame,
                        measurementSequence = entry.measurementSequence,
                        unityFrame = entry.unityFrame,
                    });
                }
            }

            if (!sessionFound)
            {
                throw new InvalidOperationException("原始 Profiler 不包含阶段七会话元数据。");
            }

            if (records.Count != metadata.sampleFrameCount ||
                records.Count != metadata.requestedMeasurementFrames ||
                records.Count < 300)
            {
                throw new InvalidOperationException(
                    $"原始 Profiler 阶段七测量元数据帧数为 {records.Count}，期望为 {metadata.sampleFrameCount}。");
            }

            for (int index = 0; index < records.Count; index++)
            {
                RawMeasurementRecord record = records[index];
                if (record.measurementSequence != index)
                {
                    throw new InvalidOperationException(
                        $"原始 Profiler 阶段七测量序号不连续：位置 {index} 实际为 {record.measurementSequence}。");
                }

                if (index > 0 && record.rawFrame != records[index - 1].rawFrame + 1)
                {
                    throw new InvalidOperationException(
                        $"原始 Profiler 阶段七测量原始帧不连续：{records[index - 1].rawFrame} 到 {record.rawFrame}。");
                }
            }

            if (records[0].unityFrame != metadata.firstMeasurementUnityFrame ||
                records[records.Count - 1].unityFrame != metadata.lastMeasurementUnityFrame)
            {
                throw new InvalidOperationException("原始 Profiler 测量元数据与 Player 声明的 Unity 帧诊断值不匹配。");
            }

            return new RawMeasurementRange
            {
                firstRawFrame = records[0].rawFrame,
                lastRawFrame = records[records.Count - 1].rawFrame,
                firstDisplayFrame = checked(records[0].rawFrame + 1),
                lastDisplayFrame = checked(records[records.Count - 1].rawFrame + 1),
            };
        }

        private static Stage7ProfilerSessionMetadata ParseCaptureSessionMetadata(CaptureMetadata metadata)
        {
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(metadata.captureId);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("阶段七 Player captureId 不是有效 Base64 GUID。", exception);
            }

            if (bytes.Length != 16)
            {
                throw new InvalidOperationException("阶段七 Player captureId 必须包含 16 字节 GUID。");
            }

            return new Stage7ProfilerSessionMetadata
            {
                schemaVersion = Stage7ProfilerCaptureProtocol.SchemaVersion,
                captureIdPart0 = BitConverter.ToInt32(bytes, 0),
                captureIdPart1 = BitConverter.ToInt32(bytes, 4),
                captureIdPart2 = BitConverter.ToInt32(bytes, 8),
                captureIdPart3 = BitConverter.ToInt32(bytes, 12),
                requestedMeasurementFrames = metadata.requestedMeasurementFrames,
                entityCount = metadata.entityCount,
            };
        }

        private static bool SessionMetadataEquals(
            Stage7ProfilerSessionMetadata left,
            Stage7ProfilerSessionMetadata right) =>
            left.schemaVersion == right.schemaVersion &&
            left.captureIdPart0 == right.captureIdPart0 &&
            left.captureIdPart1 == right.captureIdPart1 &&
            left.captureIdPart2 == right.captureIdPart2 &&
            left.captureIdPart3 == right.captureIdPart3 &&
            left.requestedMeasurementFrames == right.requestedMeasurementFrames &&
            left.entityCount == right.entityCount;

        private static bool FrameMetadataMatchesSession(
            Stage7ProfilerFrameMetadata entry,
            Stage7ProfilerSessionMetadata session) =>
            entry.schemaVersion == session.schemaVersion &&
            entry.captureIdPart0 == session.captureIdPart0 &&
            entry.captureIdPart1 == session.captureIdPart1 &&
            entry.captureIdPart2 == session.captureIdPart2 &&
            entry.captureIdPart3 == session.captureIdPart3;

        private static ProfileAnalysisResult ImportProfilerRaw(
            string rawPath,
            string profileAnalyzerPath,
            CaptureMetadata metadata)
        {
            Type profilerDriver = RequireType("UnityEditor", "UnityEditorInternal.ProfilerDriver");
            MethodInfo loadProfile = RequireMethod(
                profilerDriver,
                "LoadProfile",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string), typeof(bool) });
            object loadResult = Invoke(loadProfile, null, rawPath, false);
            if (loadResult is bool loaded && !loaded)
            {
                throw new InvalidOperationException("Unity Profiler 拒绝加载 Player 原始数据。");
            }

            int firstFrame = Convert.ToInt32(ReadStaticProperty(profilerDriver, "firstFrameIndex"), CultureInfo.InvariantCulture);
            int lastFrame = Convert.ToInt32(ReadStaticProperty(profilerDriver, "lastFrameIndex"), CultureInfo.InvariantCulture);
            if (lastFrame <= firstFrame)
            {
                throw new InvalidOperationException($"Unity Profiler 帧范围无效：{firstFrame}..{lastFrame}。");
            }

            RawMeasurementRange measurementRange = LocateRawMeasurementRange(
                profilerDriver,
                firstFrame,
                lastFrame,
                metadata);

            Type profileDataType = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProfileData");
            Type progressBarType = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProgressBarDisplay");
            Type profilerWindowType = RequireType(
                "Unity.Performance.Profile-Analyzer.Editor",
                "UnityEditor.Performance.ProfileAnalyzer.ProfilerWindowInterface");
            object progressBar = Create(progressBarType, Type.EmptyTypes);
            object profilerWindow = Create(profilerWindowType, new[] { progressBarType }, progressBar);
            object profileData = Invoke(
                RequireMethod(
                    profilerWindowType,
                    "PullFromProfiler",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    new[] { typeof(int), typeof(int) }),
                profilerWindow,
                measurementRange.firstDisplayFrame,
                measurementRange.lastDisplayFrame);
            if (profileData == null || !profileDataType.IsInstanceOfType(profileData))
            {
                throw new InvalidOperationException("Profile Analyzer 未返回有效的 ProfileData。");
            }

            string temporaryProfileAnalyzerPath = Path.Combine(
                Path.GetDirectoryName(profileAnalyzerPath) ?? throw new InvalidOperationException(".pdata 输出目录无效。"),
                "stage7-player.tmp.pdata");
            DeleteIfExists(temporaryProfileAnalyzerPath);
            DeleteIfExists(profileAnalyzerPath);
            object saved = Invoke(
                RequireMethod(
                    profileDataType,
                    "Save",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    new[] { typeof(string), profileDataType }),
                null,
                temporaryProfileAnalyzerPath,
                profileData);
            if (!(saved is bool success) || !success || !File.Exists(temporaryProfileAnalyzerPath))
            {
                throw new InvalidOperationException("Profile Analyzer 未成功写入 .pdata 文件。");
            }

            MethodInfo load = RequireMethod(
                profileDataType,
                "Load",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(string), profileDataType.MakeByRefType() });
            object[] loadArguments = { temporaryProfileAnalyzerPath, null };
            object reloadResult = Invoke(load, null, loadArguments);
            object loadedProfileData = loadArguments[1];
            if (!(reloadResult is bool loadSucceeded) || !loadSucceeded ||
                loadedProfileData == null || !profileDataType.IsInstanceOfType(loadedProfileData) ||
                Convert.ToInt32(ReadProperty(loadedProfileData, "Version"), CultureInfo.InvariantCulture) != 9 ||
                Convert.ToInt32(Invoke(
                    RequireMethod(profileDataType, "GetFrameCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        Type.EmptyTypes),
                    loadedProfileData),
                    CultureInfo.InvariantCulture) != metadata.sampleFrameCount)
            {
                throw new InvalidOperationException("Profile Analyzer 写入的 .pdata 未能重新加载为完整的版本 9 采样数据。");
            }

            File.Move(temporaryProfileAnalyzerPath, profileAnalyzerPath);

            return AnalyzeProfileData(profileDataType, profileData, metadata, measurementRange);
        }

        private static ProfileAnalysisResult AnalyzeProfileData(
            Type profileDataType,
            object profileData,
            CaptureMetadata metadata,
            RawMeasurementRange measurementRange)
        {
            int frameCount = Convert.ToInt32(
                Invoke(RequireMethod(profileDataType, "GetFrameCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    Type.EmptyTypes), profileData),
                CultureInfo.InvariantCulture);
            if (frameCount <= 0)
            {
                throw new InvalidOperationException("Profile Analyzer 数据不包含帧。");
            }

            var threadNames = ((IEnumerable)Invoke(
                    RequireMethod(profileDataType, "GetThreadNames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        Type.EmptyTypes),
                    profileData))
                ?.Cast<object>()
                .Select(item => Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty)
                .ToArray();
            if (threadNames == null || threadNames.Length == 0)
            {
                throw new InvalidOperationException("Profile Analyzer 数据不包含线程名称。");
            }

            var markerNames = ((IEnumerable)RequireField(profileDataType, "markerNames").GetValue(profileData))
                ?.Cast<object>()
                .Select(item => Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty)
                .ToArray();
            if (markerNames == null || markerNames.Length == 0)
            {
                throw new InvalidOperationException("Profile Analyzer 数据不包含 marker 名称。");
            }

            FieldInfo framesField = RequireField(profileDataType, "frames");
            var frames = ((IEnumerable)framesField.GetValue(profileData))?.Cast<object>().ToArray();
            if (frames == null || frames.Length != frameCount)
            {
                throw new InvalidOperationException("Profile Analyzer 帧集合与帧计数不一致。");
            }

            var main = new List<double>();
            var render = new List<double>();
            var worker = new List<double>();
            var applySimulationCommandsJob = new List<double>();
            var copyHashMapToStatesJob = new List<double>();
            var gcAlloc = new List<double>();
            MethodInfo offsetToDisplay = RequireMethod(
                profileDataType,
                "OffsetToDisplayFrame",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                new[] { typeof(int) });
            for (var index = 0; index < frames.Length; index++)
            {
                int displayFrame = Convert.ToInt32(Invoke(offsetToDisplay, profileData, index), CultureInfo.InvariantCulture);
                int expectedDisplayFrame = measurementRange.firstDisplayFrame + index;
                if (displayFrame != expectedDisplayFrame)
                {
                    throw new InvalidOperationException(
                        $"Profile Analyzer 帧映射漂移：第 {index} 个样本映射为 {displayFrame}，期望 {expectedDisplayFrame}。");
                }

                object frame = frames[index];
                Type frameType = frame.GetType();
                var threads = ((IEnumerable)RequireField(frameType, "threads").GetValue(frame))?.Cast<object>().ToArray();
                if (threads == null || threads.Length == 0)
                {
                    throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧不包含线程数据。");
                }

                double mainValue = GetRequiredThreadRootMilliseconds(threads, threadNames, "Main Thread", displayFrame);
                double renderValue = GetRequiredThreadRootMilliseconds(threads, threadNames, "Render Thread", displayFrame);
                WorkerFrameMetrics workerValue = GetRequiredWorkerMilliseconds(
                    threads,
                    threadNames,
                    markerNames,
                    displayFrame);
                long gcValue = Convert.ToInt64(RequireField(frameType, "bytesFrame").GetValue(frame), CultureInfo.InvariantCulture);
                if (gcValue < 0)
                {
                    throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧 GC 分配值无效。");
                }

                main.Add(mainValue);
                render.Add(renderValue);
                worker.Add(workerValue.maximumRequiredJobMilliseconds);
                applySimulationCommandsJob.Add(workerValue.applySimulationCommandsJobMilliseconds);
                copyHashMapToStatesJob.Add(workerValue.copyHashMapToStatesJobMilliseconds);
                gcAlloc.Add(gcValue);
            }

            if (main.Count != metadata.sampleFrameCount || main.Count < metadata.requestedMeasurementFrames)
            {
                throw new InvalidOperationException(
                    $"Profile Analyzer 过滤后的采样帧数 {main.Count} 与 Player 声明的 {metadata.sampleFrameCount} 不一致。\n" +
                    "原始 Profiler 数据与 Player 帧编号无法一一对应，拒绝生成指标。");
            }

            return new ProfileAnalysisResult
            {
                sampleFrameCount = main.Count,
                mainThreadMedianMilliseconds = Median(main),
                renderThreadMedianMilliseconds = Median(render),
                workerMedianMilliseconds = Median(worker),
                applySimulationCommandsJobMedianMilliseconds = Median(applySimulationCommandsJob),
                copyHashMapToStatesJobMedianMilliseconds = Median(copyHashMapToStatesJob),
                gcAllocBytesPerFrame = Median(gcAlloc),
            };
        }

        private static double GetRequiredThreadRootMilliseconds(
            IReadOnlyList<object> threads,
            IReadOnlyList<string> threadNames,
            string requiredName,
            int displayFrame)
        {
            object thread = threads.FirstOrDefault(candidate =>
                GetThreadName(candidate, threadNames).IndexOf(requiredName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (thread == null)
            {
                throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧缺少 {requiredName}。");
            }

            return GetRootMarkerMilliseconds(thread, displayFrame, requiredName);
        }

        private static WorkerFrameMetrics GetRequiredWorkerMilliseconds(
            IReadOnlyList<object> threads,
            IReadOnlyList<string> threadNames,
            IReadOnlyList<string> markerNames,
            int displayFrame)
        {
            object[] workers = threads
                .Where(candidate => GetThreadName(candidate, threadNames)
                    .IndexOf("Job.Worker", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            if (workers.Length == 0)
            {
                throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧缺少 Job.Worker 线程。");
            }

            double applySimulationCommandsJob = GetRequiredWorkerMarkerMilliseconds(
                workers,
                markerNames,
                "ApplySimulationCommandsJob",
                displayFrame);
            double copyHashMapToStatesJob = GetRequiredWorkerMarkerMilliseconds(
                workers,
                markerNames,
                "CopyHashMapToStatesJob",
                displayFrame);
            return new WorkerFrameMetrics
            {
                applySimulationCommandsJobMilliseconds = applySimulationCommandsJob,
                copyHashMapToStatesJobMilliseconds = copyHashMapToStatesJob,
                maximumRequiredJobMilliseconds = Math.Max(applySimulationCommandsJob, copyHashMapToStatesJob),
            };
        }

        private static double GetRequiredWorkerMarkerMilliseconds(
            IReadOnlyList<object> workerThreads,
            IReadOnlyList<string> markerNames,
            string requiredMarkerName,
            int displayFrame)
        {
            var values = workerThreads
                .SelectMany(worker => ((IEnumerable)RequireField(worker.GetType(), "markers").GetValue(worker))
                    ?.Cast<object>() ?? Enumerable.Empty<object>())
                .Where(marker =>
                {
                    int nameIndex = Convert.ToInt32(
                        RequireField(marker.GetType(), "nameIndex").GetValue(marker),
                        CultureInfo.InvariantCulture);
                    return nameIndex >= 0 && nameIndex < markerNames.Count &&
                           markerNames[nameIndex].IndexOf(requiredMarkerName, StringComparison.Ordinal) >= 0;
                })
                .Select(marker => Convert.ToDouble(
                    RequireField(marker.GetType(), "msMarkerTotal").GetValue(marker),
                    CultureInfo.InvariantCulture))
                .Where(value => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d)
                .ToArray();
            if (values.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Profile Analyzer 第 {displayFrame} 帧的 Job.Worker 缺少阶段七 Job 标记 {requiredMarkerName}。");
            }

            return values.Max();
        }

        private static string GetThreadName(object thread, IReadOnlyList<string> threadNames)
        {
            int index = Convert.ToInt32(RequireField(thread.GetType(), "threadIndex").GetValue(thread), CultureInfo.InvariantCulture);
            if (index < 0 || index >= threadNames.Count)
            {
                throw new InvalidOperationException($"Profile Analyzer 线程索引 {index} 越界。");
            }

            return threadNames[index];
        }

        private static double GetRootMarkerMilliseconds(object thread, int displayFrame, string threadName)
        {
            var markers = ((IEnumerable)RequireField(thread.GetType(), "markers").GetValue(thread))?.Cast<object>().ToArray();
            if (markers == null || markers.Length == 0)
            {
                throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧的 {threadName} 未加载 marker 数据。");
            }

            // Profile Analyzer 的 GetDataRaw 跳过线程名 sample，并从深度 1 开始保存 marker。
            var roots = markers
                .Where(marker => Convert.ToInt32(RequireField(marker.GetType(), "depth").GetValue(marker), CultureInfo.InvariantCulture) == 1)
                .Select(marker => Convert.ToDouble(RequireField(marker.GetType(), "msMarkerTotal").GetValue(marker), CultureInfo.InvariantCulture))
                .Where(value => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d)
                .ToArray();
            if (roots.Length == 0)
            {
                throw new InvalidOperationException($"Profile Analyzer 第 {displayFrame} 帧的 {threadName} 不包含根 marker。");
            }

            return roots.Max();
        }

        private static MemorySnapshotResult ImportMemorySnapshot(
            string path,
            CaptureMetadata metadata,
            string expectedSnapshotName)
        {
            Type readerType = RequireType(
                "Unity.MemoryProfiler.Editor",
                "Unity.MemoryProfiler.Editor.Format.QueriedSnapshot.FileReader");
            object reader = Create(readerType, Type.EmptyTypes);
            object snapshot = null;
            try
            {
                object openResult = Invoke(
                    RequireMethod(readerType, "Open", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        new[] { typeof(string) }),
                    reader,
                    path);
                if (!string.Equals(Convert.ToString(openResult, CultureInfo.InvariantCulture), "Success", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Memory Profiler 拒绝读取快照 {path}：{openResult}。");
                }

                Type cachedSnapshotType = RequireType("Unity.MemoryProfiler.Editor", "Unity.MemoryProfiler.Editor.CachedSnapshot");
                Type fileReaderInterface = readerType.GetInterfaces().Single(item => item.Name == "IFileReader");
                snapshot = Create(cachedSnapshotType, new[] { fileReaderInterface }, reader);
                object iterator = Invoke(
                    RequireMethod(cachedSnapshotType, "PostProcess", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        new[] { typeof(bool) }),
                    snapshot,
                    true);
                if (!(iterator is IEnumerator enumerator))
                {
                    throw new InvalidOperationException("Memory Profiler PostProcess 未返回 IEnumerator。");
                }

                while (enumerator.MoveNext())
                {
                }

                ValidateMemorySnapshotMetadata(snapshot, metadata, expectedSnapshotName);

                Type builderType = RequireType(
                    "Unity.MemoryProfiler.Editor",
                    "Unity.MemoryProfiler.Editor.UI.AllMemorySummaryModelBuilder");
                object builder = Create(builderType, new[] { cachedSnapshotType, cachedSnapshotType }, snapshot, null);
                object summary = Invoke(
                    RequireMethod(builderType, "Build", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        Type.EmptyTypes),
                    builder);
                ulong total = Convert.ToUInt64(ReadProperty(summary, "TotalA"), CultureInfo.InvariantCulture);
                IEnumerable rows = ReadProperty(summary, "Rows") as IEnumerable;
                if (rows == null)
                {
                    throw new InvalidOperationException("Memory Profiler 摘要不包含分类行。");
                }

                object nativeRow = rows.Cast<object>().SingleOrDefault(row =>
                    string.Equals(Convert.ToString(ReadProperty(row, "StyleId"), CultureInfo.InvariantCulture), "native", StringComparison.Ordinal));
                if (nativeRow == null)
                {
                    throw new InvalidOperationException("Memory Profiler 摘要不包含 Native 分类。");
                }

                object nativeSize = ReadProperty(nativeRow, "BaseSize");
                ulong native = Convert.ToUInt64(ReadProperty(nativeSize, "Committed"), CultureInfo.InvariantCulture);
                if (total == 0 || native == 0)
                {
                    throw new InvalidOperationException("Memory Profiler 摘要总量或 Native 分类为零，拒绝作为真实 Player 证据。");
                }

                return new MemorySnapshotResult
                {
                    totalCommittedBytes = total,
                    nativeCommittedBytes = native,
                };
            }
            finally
            {
                (snapshot as IDisposable)?.Dispose();
                (reader as IDisposable)?.Dispose();
            }
        }

        private static void ValidateMemorySnapshotMetadata(
            object snapshot,
            CaptureMetadata metadata,
            string expectedSnapshotName)
        {
            object snapshotMetadata = ReadProperty(snapshot, "MetaData");
            string unityVersion = Convert.ToString(ReadProperty(snapshotMetadata, "UnityVersion"), CultureInfo.InvariantCulture);
            string platform = Convert.ToString(ReadProperty(snapshotMetadata, "Platform"), CultureInfo.InvariantCulture);
            bool isEditorCapture = Convert.ToBoolean(ReadProperty(snapshotMetadata, "IsEditorCapture"), CultureInfo.InvariantCulture);
            string description = Convert.ToString(ReadProperty(snapshotMetadata, "Description"), CultureInfo.InvariantCulture);
            if (!string.Equals(unityVersion, metadata.unityVersion, StringComparison.Ordinal) ||
                platform.IndexOf("WindowsPlayer", StringComparison.OrdinalIgnoreCase) < 0 ||
                isEditorCapture)
            {
                throw new InvalidOperationException("Memory Profiler 快照不是当前 Windows Player 的真实采集。");
            }

            string requiredDescription =
                $"stage7|captureId={metadata.captureId}|snapshot={expectedSnapshotName}|" +
                $"profile={metadata.buildProfile}|build={metadata.buildNumber}|revision={metadata.sourceRevision}|" +
                $"manifestSha256={metadata.buildManifestSha256}";
            if (!string.Equals(description, requiredDescription, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Memory Profiler 快照 {expectedSnapshotName} 的阶段七身份描述不匹配。");
            }

            object captureFlags = ReadProperty(snapshotMetadata, "CaptureFlags");
            string captureFlagsText = Convert.ToString(captureFlags, CultureInfo.InvariantCulture) ?? string.Empty;
            string[] requiredFlags = { "ManagedObjects", "NativeObjects", "NativeAllocations" };
            if (requiredFlags.Any(flag => captureFlagsText.IndexOf(flag, StringComparison.Ordinal) < 0))
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 快照 {expectedSnapshotName} 缺少必需 CaptureFlags：{captureFlagsText}。");
            }
        }

        private static void ValidateMetadata(CaptureMetadata metadata, string directory)
        {
            if (metadata == null ||
                !string.Equals(
                    metadata.schemaVersion,
                    Stage7PlayerCaptureController.CaptureMetadataSchemaVersion,
                    StringComparison.Ordinal) ||
                !string.Equals(metadata.platform, "Windows", StringComparison.Ordinal) ||
                !string.Equals(metadata.unityVersion, Application.unityVersion, StringComparison.Ordinal) ||
                !metadata.developmentBuild ||
                !metadata.autoconnectProfiler ||
                !string.Equals(
                    metadata.captureMode,
                    Stage7PlayerCaptureController.ProductionCaptureMode,
                    StringComparison.Ordinal) ||
                metadata.entityCount != 10_000 ||
                metadata.requestedMeasurementFrames < 300 ||
                metadata.configuredAfterPeakSettleFrames !=
                    Stage7PlayerCaptureController.AfterPeakSettleFrames ||
                metadata.configuredAfterShutdownSettleFrames !=
                    Stage7PlayerCaptureController.AfterShutdownSettleFrames ||
                !IsFinitePositive(metadata.configuredAfterShutdownSettleSeconds) ||
                Math.Abs(
                    metadata.configuredAfterShutdownSettleSeconds -
                    Stage7PlayerCaptureController.AfterShutdownSettleSeconds) > 0.000001 ||
                metadata.sampleFrameCount < metadata.requestedMeasurementFrames ||
                string.IsNullOrWhiteSpace(metadata.captureId) ||
                metadata.firstMeasurementUnityFrame <= 0 ||
                metadata.lastMeasurementUnityFrame < metadata.firstMeasurementUnityFrame ||
                metadata.rawProfilerBytes <= 0 ||
                string.IsNullOrWhiteSpace(metadata.rawProfilerSha256) ||
                metadata.rawProfilerSha256.Length != 64 ||
                !string.Equals(
                    metadata.rawProfilerSha256,
                    metadata.rawProfilerSha256.ToLowerInvariant(),
                    StringComparison.Ordinal) ||
                metadata.rawProfilerSha256.Any(character => !Uri.IsHexDigit(character)) ||
                metadata.peakSnapshotCompletedUnityFrame <= 0 ||
                metadata.shutdownCompletedUnityFrame <= 0 ||
                metadata.afterShutdownSnapshotRequestedUnityFrame <= 0 ||
                metadata.actualAfterShutdownSettleFrames <= 0 ||
                metadata.shutdownInvocationCount != 1 ||
                metadata.persistentContainersBeforeShutdown != 3 ||
                metadata.persistentContainersAfterShutdown != 0 ||
                metadata.acceptedSnapshotCallbackCount != 3 ||
                metadata.completedSnapshotFinalizationCount != 3 ||
                metadata.minimumSnapshotFinalizationPlayerLoopDelay < 1 ||
                metadata.lastSnapshotCallbackPlayerLoopSequence <= 0L ||
                metadata.lastSnapshotFinalizationPlayerLoopSequence <=
                    metadata.lastSnapshotCallbackPlayerLoopSequence ||
                metadata.lastSnapshotFinalizationPlayerLoopSequence -
                    metadata.lastSnapshotCallbackPlayerLoopSequence <
                    metadata.minimumSnapshotFinalizationPlayerLoopDelay ||
                !IsFinitePositive(metadata.peakSnapshotCompletedRealtimeSeconds) ||
                !IsFinitePositive(metadata.shutdownCompletedRealtimeSeconds) ||
                !IsFinitePositive(metadata.afterShutdownSnapshotRequestedRealtimeSeconds) ||
                !IsFinitePositive(metadata.actualAfterShutdownSettleSeconds) ||
                !string.IsNullOrWhiteSpace(metadata.failure))
            {
                throw new InvalidOperationException("阶段七 Player 采集元数据不满足真实性能采集契约。");
            }

            RequireText(metadata.deviceModel, "deviceModel");
            RequireText(metadata.operatingSystem, "operatingSystem");
            RequireText(metadata.buildProfile, "buildProfile");
            RequireText(metadata.buildNumber, "buildNumber");
            if (string.IsNullOrWhiteSpace(metadata.buildManifestSha256) ||
                metadata.buildManifestSha256.Length != 64 ||
                metadata.buildManifestSha256.Any(character => !Uri.IsHexDigit(character)))
            {
                throw new InvalidOperationException("buildManifestSha256 必须是 64 位十六进制 SHA-256。");
            }
            if (string.IsNullOrWhiteSpace(metadata.sourceRevision) ||
                metadata.sourceRevision.Length < 40 ||
                metadata.sourceRevision.Any(character => !Uri.IsHexDigit(character)))
            {
                throw new InvalidOperationException("sourceRevision 必须是至少 40 位十六进制修订号。");
            }

            if (!TryParseRoundtrip(metadata.captureStartedUtc, out DateTimeOffset started) ||
                !TryParseRoundtrip(metadata.peakSnapshotCompletedUtc, out DateTimeOffset peakCompleted) ||
                !TryParseRoundtrip(
                    metadata.serviceDisposeCompletedUtc,
                    out DateTimeOffset serviceDisposeCompleted) ||
                !TryParseRoundtrip(metadata.shutdownCompletedUtc, out DateTimeOffset shutdownCompleted) ||
                !TryParseRoundtrip(
                    metadata.afterShutdownSnapshotRequestedUtc,
                    out DateTimeOffset afterShutdownRequested) ||
                !TryParseRoundtrip(
                    metadata.lastSnapshotCallbackReceivedUtc,
                    out DateTimeOffset lastSnapshotCallbackReceived) ||
                !TryParseRoundtrip(metadata.captureEndedUtc, out DateTimeOffset ended) ||
                peakCompleted <= started ||
                serviceDisposeCompleted < peakCompleted ||
                shutdownCompleted < serviceDisposeCompleted ||
                shutdownCompleted <= peakCompleted ||
                afterShutdownRequested <= shutdownCompleted ||
                lastSnapshotCallbackReceived <= afterShutdownRequested ||
                ended <= lastSnapshotCallbackReceived)
            {
                throw new InvalidOperationException("阶段七 Player 采集元数据的 UTC 审计时间顺序无效。");
            }

            int peakToShutdownFrames =
                metadata.shutdownCompletedUnityFrame -
                metadata.peakSnapshotCompletedUnityFrame;
            int afterShutdownFrames =
                metadata.afterShutdownSnapshotRequestedUnityFrame -
                metadata.shutdownCompletedUnityFrame;
            double afterShutdownSeconds =
                metadata.afterShutdownSnapshotRequestedRealtimeSeconds -
                metadata.shutdownCompletedRealtimeSeconds;
            if (peakToShutdownFrames < metadata.configuredAfterPeakSettleFrames ||
                metadata.shutdownCompletedRealtimeSeconds <=
                    metadata.peakSnapshotCompletedRealtimeSeconds ||
                metadata.afterShutdownSnapshotRequestedRealtimeSeconds <=
                    metadata.shutdownCompletedRealtimeSeconds ||
                afterShutdownFrames != metadata.actualAfterShutdownSettleFrames ||
                afterShutdownFrames < metadata.configuredAfterShutdownSettleFrames ||
                Math.Abs(afterShutdownSeconds - metadata.actualAfterShutdownSettleSeconds) > 0.001 ||
                afterShutdownSeconds < metadata.configuredAfterShutdownSettleSeconds)
            {
                throw new InvalidOperationException(
                    "阶段七 Player 的峰值回调退场或关闭后单调时钟冷却证据不足。");
            }

            if (!PathsEqual(directory, Path.GetDirectoryName(metadata.rawProfilerPath)) ||
                !PathsEqual(directory, Path.GetDirectoryName(metadata.steadySnapshotPath)) ||
                !PathsEqual(directory, Path.GetDirectoryName(metadata.peakSnapshotPath)) ||
                !PathsEqual(directory, Path.GetDirectoryName(metadata.afterShutdownSnapshotPath)))
            {
                throw new InvalidOperationException("阶段七 Player 采集文件必须位于本次采集目录中。");
            }
        }

        private static void ValidateSnapshotProgress(
            SnapshotProgress progress,
            CaptureMetadata metadata)
        {
            if (progress == null ||
                !string.Equals(
                    progress.schemaVersion,
                    Stage7PlayerCaptureController.SnapshotProgressSchemaVersion,
                    StringComparison.Ordinal) ||
                !string.Equals(progress.captureId, metadata.captureId, StringComparison.Ordinal) ||
                !string.Equals(progress.captureMode, metadata.captureMode, StringComparison.Ordinal) ||
                progress.sequence != 3 ||
                !string.Equals(progress.snapshot, "memory-after-shutdown.snap", StringComparison.Ordinal) ||
                !string.Equals(progress.state, "completed", StringComparison.Ordinal) ||
                !string.Equals(
                    progress.startedUtc,
                    metadata.afterShutdownSnapshotRequestedUtc,
                    StringComparison.Ordinal) ||
                progress.configuredAfterPeakSettleFrames !=
                    metadata.configuredAfterPeakSettleFrames ||
                progress.configuredAfterShutdownSettleFrames !=
                    metadata.configuredAfterShutdownSettleFrames ||
                !IsFinitePositive(progress.configuredAfterShutdownSettleSeconds) ||
                Math.Abs(
                    progress.configuredAfterShutdownSettleSeconds -
                    metadata.configuredAfterShutdownSettleSeconds) > 0.000001 ||
                !string.Equals(
                    progress.peakSnapshotCompletedUtc,
                    metadata.peakSnapshotCompletedUtc,
                    StringComparison.Ordinal) ||
                progress.peakSnapshotCompletedUnityFrame !=
                    metadata.peakSnapshotCompletedUnityFrame ||
                !IsFinitePositive(progress.peakSnapshotCompletedRealtimeSeconds) ||
                Math.Abs(
                    progress.peakSnapshotCompletedRealtimeSeconds -
                    metadata.peakSnapshotCompletedRealtimeSeconds) > 0.001 ||
                !string.Equals(
                    progress.shutdownCompletedUtc,
                    metadata.shutdownCompletedUtc,
                    StringComparison.Ordinal) ||
                progress.shutdownCompletedUnityFrame !=
                    metadata.shutdownCompletedUnityFrame ||
                !IsFinitePositive(progress.shutdownCompletedRealtimeSeconds) ||
                Math.Abs(
                    progress.shutdownCompletedRealtimeSeconds -
                    metadata.shutdownCompletedRealtimeSeconds) > 0.001 ||
                !string.Equals(
                    progress.afterShutdownSnapshotRequestedUtc,
                    metadata.afterShutdownSnapshotRequestedUtc,
                    StringComparison.Ordinal) ||
                progress.afterShutdownSnapshotRequestedUnityFrame !=
                    metadata.afterShutdownSnapshotRequestedUnityFrame ||
                !IsFinitePositive(progress.afterShutdownSnapshotRequestedRealtimeSeconds) ||
                Math.Abs(
                    progress.afterShutdownSnapshotRequestedRealtimeSeconds -
                    metadata.afterShutdownSnapshotRequestedRealtimeSeconds) > 0.001 ||
                progress.actualAfterShutdownSettleFrames !=
                    metadata.actualAfterShutdownSettleFrames ||
                !IsFinitePositive(progress.actualAfterShutdownSettleSeconds) ||
                Math.Abs(
                    progress.actualAfterShutdownSettleSeconds -
                    metadata.actualAfterShutdownSettleSeconds) > 0.001 ||
                progress.shutdownInvocationCount != metadata.shutdownInvocationCount ||
                progress.persistentContainersBeforeShutdown !=
                    metadata.persistentContainersBeforeShutdown ||
                progress.persistentContainersAfterShutdown !=
                    metadata.persistentContainersAfterShutdown ||
                !string.Equals(
                    progress.serviceDisposeCompletedUtc,
                    metadata.serviceDisposeCompletedUtc,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    progress.callbackReceivedUtc,
                    metadata.lastSnapshotCallbackReceivedUtc,
                    StringComparison.Ordinal) ||
                progress.callbackPlayerLoopSequence !=
                    metadata.lastSnapshotCallbackPlayerLoopSequence ||
                progress.finalizationPlayerLoopSequence !=
                    metadata.lastSnapshotFinalizationPlayerLoopSequence ||
                progress.callbackPlayerLoopSequence <= 0L ||
                progress.finalizationPlayerLoopSequence <=
                    progress.callbackPlayerLoopSequence ||
                progress.deferredPlayerLoopCount !=
                    progress.finalizationPlayerLoopSequence -
                    progress.callbackPlayerLoopSequence ||
                progress.deferredPlayerLoopCount < 1L ||
                progress.deferredPlayerLoopCount <
                    metadata.minimumSnapshotFinalizationPlayerLoopDelay ||
                !TryParseRoundtrip(progress.completedUtc, out DateTimeOffset completed) ||
                !TryParseRoundtrip(progress.startedUtc, out DateTimeOffset requested) ||
                !TryParseRoundtrip(
                    progress.callbackReceivedUtc,
                    out DateTimeOffset callbackReceived) ||
                !TryParseRoundtrip(metadata.captureEndedUtc, out DateTimeOffset captureEnded) ||
                callbackReceived <= requested ||
                completed <= callbackReceived ||
                captureEnded < completed)
            {
                throw new InvalidOperationException(
                    "阶段七最终快照进度没有与采集元数据形成同一轮冷却证据闭包。");
            }
        }

        private static void ValidateRawProfilerEvidence(string rawPath, CaptureMetadata metadata)
        {
            var rawFile = new FileInfo(rawPath);
            if (rawFile.Length != metadata.rawProfilerBytes)
            {
                throw new InvalidOperationException(
                    $"Profiler 原始日志长度与 Player 封口元数据不一致：{rawFile.Length} != {metadata.rawProfilerBytes}。");
            }

            string actualSha256 = ComputeSha256(rawPath);
            if (!string.Equals(actualSha256, metadata.rawProfilerSha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Profiler 原始日志 SHA-256 与 Player 封口元数据不一致。");
            }
        }

        private static string ComputeSha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] bytes = sha256.ComputeHash(stream);
                var builder = new StringBuilder(bytes.Length * 2);
                foreach (byte value in bytes)
                {
                    builder.Append(value.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static CaptureMetadata LoadMetadata(string path)
        {
            CaptureMetadata metadata = JsonUtility.FromJson<CaptureMetadata>(File.ReadAllText(path, Encoding.UTF8));
            return metadata ?? throw new InvalidOperationException("无法解析阶段七 Player 采集元数据 JSON。");
        }

        private static SnapshotProgress LoadSnapshotProgress(string path)
        {
            SnapshotProgress progress =
                JsonUtility.FromJson<SnapshotProgress>(File.ReadAllText(path, Encoding.UTF8));
            return progress ?? throw new InvalidOperationException("无法解析阶段七快照进度 JSON。");
        }

        private static bool TryParseRoundtrip(string value, out DateTimeOffset result) =>
            DateTimeOffset.TryParseExact(
                value,
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out result);

        private static bool IsFinitePositive(double value) =>
            value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static void RequirePackageVersion(string packageName, string expectedVersion)
        {
            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForPackageName(packageName);
            if (info == null || !string.Equals(info.version, expectedVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"阶段七性能导入要求 {packageName} {expectedVersion}，当前为 {info?.version ?? "未安装"}。");
            }
        }

        private static Type RequireType(string assemblyName, string fullName)
        {
            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, assemblyName, StringComparison.Ordinal));
            assembly ??= Assembly.Load(assemblyName);
            return assembly.GetType(fullName, false)
                   ?? throw new MissingMemberException($"缺少阶段七性能导入接口类型：{assemblyName}:{fullName}。");
        }

        private static ConstructorInfo RequireConstructor(Type type, Type[] parameterTypes) =>
            type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameterTypes, null)
            ?? throw new MissingMethodException(type.FullName, ".ctor");

        private static object Create(Type type, Type[] parameterTypes, params object[] arguments) =>
            RequireConstructor(type, parameterTypes).Invoke(arguments);

        private static MethodInfo RequireMethod(
            Type type,
            string name,
            BindingFlags flags,
            Type[] parameterTypes) =>
            type.GetMethod(name, flags, null, parameterTypes, null)
            ?? throw new MissingMethodException(type.FullName, name);

        private static FieldInfo RequireField(Type type, string name) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.FullName, name);

        private static void RequireStaticProperty(Type type, string name)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (property == null || property.GetMethod == null)
            {
                throw new MissingMemberException(type.FullName, name);
            }
        }

        private static object ReadStaticProperty(Type type, string name)
        {
            RequireStaticProperty(type, name);
            return type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
        }

        private static object ReadProperty(object instance, string name) =>
            instance?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(instance)
            ?? throw new MissingMemberException(instance?.GetType().FullName, name);

        private static object Invoke(MethodInfo method, object instance, params object[] arguments)
        {
            try
            {
                return method.Invoke(instance, arguments);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw new InvalidOperationException(
                    $"调用阶段七性能导入接口 {method.DeclaringType?.FullName}.{method.Name} 失败。",
                    exception.InnerException);
            }
        }

        private static string RequireFile(string directory, string fileName) =>
            RequireFile(Path.Combine(directory, fileName));

        private static string RequireFile(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                throw new FileNotFoundException("阶段七性能证据文件不存在或为空。", path);
            }

            return path;
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static string RequireExactPath(string directory, string expectedName, string metadataPath)
        {
            if (string.IsNullOrWhiteSpace(metadataPath) ||
                !PathsEqual(Path.Combine(directory, expectedName), metadataPath))
            {
                throw new InvalidOperationException($"阶段七元数据中的 {expectedName} 路径不符合本次采集目录。");
            }

            return RequireFile(metadataPath);
        }

        private static void RequireText(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException($"阶段七 Player 采集元数据缺少 {name}。");
            }
        }

        private static bool PathsEqual(string left, string right) =>
            !string.IsNullOrWhiteSpace(left) &&
            !string.IsNullOrWhiteSpace(right) &&
            string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

        private static double Median(IEnumerable<double> source)
        {
            double[] values = source.OrderBy(value => value).ToArray();
            if (values.Length == 0 || values.Any(value => double.IsNaN(value) || double.IsInfinity(value)))
            {
                throw new InvalidOperationException("阶段七性能样本为空或包含无效数值。");
            }

            return values[values.Length / 2];
        }

        private static void WriteJson<T>(string path, T value) =>
            File.WriteAllText(path, JsonUtility.ToJson(value, true), new UTF8Encoding(false));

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
            public string captureMode;
            public string rawProfilerPath;
            public string steadySnapshotPath;
            public string peakSnapshotPath;
            public string afterShutdownSnapshotPath;
            public int entityCount;
            public int warmupFrames;
            public int requestedMeasurementFrames;
            public int configuredAfterPeakSettleFrames;
            public int configuredAfterShutdownSettleFrames;
            public double configuredAfterShutdownSettleSeconds;
            public string captureId;
            public int firstMeasurementUnityFrame;
            public int lastMeasurementUnityFrame;
            public int sampleFrameCount;
            public long rawProfilerBytes;
            public string rawProfilerSha256;
            public string peakSnapshotCompletedUtc;
            public int peakSnapshotCompletedUnityFrame;
            public double peakSnapshotCompletedRealtimeSeconds;
            public string shutdownCompletedUtc;
            public int shutdownCompletedUnityFrame;
            public double shutdownCompletedRealtimeSeconds;
            public string afterShutdownSnapshotRequestedUtc;
            public int afterShutdownSnapshotRequestedUnityFrame;
            public double afterShutdownSnapshotRequestedRealtimeSeconds;
            public int actualAfterShutdownSettleFrames;
            public double actualAfterShutdownSettleSeconds;
            public int shutdownInvocationCount;
            public int persistentContainersBeforeShutdown;
            public int persistentContainersAfterShutdown;
            public string serviceDisposeCompletedUtc;
            public int acceptedSnapshotCallbackCount;
            public int completedSnapshotFinalizationCount;
            public int minimumSnapshotFinalizationPlayerLoopDelay;
            public long lastSnapshotCallbackPlayerLoopSequence;
            public long lastSnapshotFinalizationPlayerLoopSequence;
            public string lastSnapshotCallbackReceivedUtc;
            public string diagnosticNoShutdownAnchorUtc;
            public int diagnosticNoShutdownAnchorUnityFrame;
            public double diagnosticNoShutdownAnchorRealtimeSeconds;
            public string captureStartedUtc;
            public string captureEndedUtc;
            public string failure;
        }

        [Serializable]
        private sealed class SnapshotProgress
        {
            public string schemaVersion;
            public string captureId;
            public string captureMode;
            public int sequence;
            public string snapshot;
            public string state;
            public string startedUtc;
            public string completedUtc;
            public int configuredAfterPeakSettleFrames;
            public int configuredAfterShutdownSettleFrames;
            public double configuredAfterShutdownSettleSeconds;
            public string peakSnapshotCompletedUtc;
            public int peakSnapshotCompletedUnityFrame;
            public double peakSnapshotCompletedRealtimeSeconds;
            public string shutdownCompletedUtc;
            public int shutdownCompletedUnityFrame;
            public double shutdownCompletedRealtimeSeconds;
            public string afterShutdownSnapshotRequestedUtc;
            public int afterShutdownSnapshotRequestedUnityFrame;
            public double afterShutdownSnapshotRequestedRealtimeSeconds;
            public int actualAfterShutdownSettleFrames;
            public double actualAfterShutdownSettleSeconds;
            public int shutdownInvocationCount;
            public int persistentContainersBeforeShutdown;
            public int persistentContainersAfterShutdown;
            public string serviceDisposeCompletedUtc;
            public string callbackReceivedUtc;
            public long callbackPlayerLoopSequence;
            public long finalizationPlayerLoopSequence;
            public long deferredPlayerLoopCount;
            public string diagnosticNoShutdownAnchorUtc;
            public int diagnosticNoShutdownAnchorUnityFrame;
            public double diagnosticNoShutdownAnchorRealtimeSeconds;
        }

        [Serializable]
        private sealed class TargetMetrics
        {
            public string schemaVersion;
            public string platform;
            public string unityVersion;
            public bool developmentBuild;
            public bool autoconnectProfiler;
            public string deviceModel;
            public string operatingSystem;
            public string buildProfile;
            public string buildNumber;
            public string buildManifestSha256;
            public string sourceRevision;
            public int sampleFrameCount;
            public string captureStartedUtc;
            public string captureEndedUtc;
            public double mainThreadMedianMilliseconds;
            public double renderThreadMedianMilliseconds;
            public double workerMedianMilliseconds;
            public double applySimulationCommandsJobMedianMilliseconds;
            public double copyHashMapToStatesJobMedianMilliseconds;
            public double gcAllocBytesPerFrame;
            public ulong nativePeakBytes;
            public ulong nativeAfterShutdownBytes;
        }

        [Serializable]
        private sealed class ImportSummary
        {
            public string schemaVersion;
            public string rawProfilerPath;
            public string profileAnalyzerPath;
            public ulong steadyTotalCommittedBytes;
            public ulong steadyNativeCommittedBytes;
            public ulong peakTotalCommittedBytes;
            public ulong peakNativeCommittedBytes;
            public ulong afterShutdownTotalCommittedBytes;
            public ulong afterShutdownNativeCommittedBytes;
            public double mainThreadMedianMilliseconds;
            public double renderThreadMedianMilliseconds;
            public double workerMedianMilliseconds;
            public double applySimulationCommandsJobMedianMilliseconds;
            public double copyHashMapToStatesJobMedianMilliseconds;
            public double gcAllocBytesPerFrame;
            public int sampleFrameCount;
        }

        private sealed class ProfileAnalysisResult
        {
            public int sampleFrameCount;
            public double mainThreadMedianMilliseconds;
            public double renderThreadMedianMilliseconds;
            public double workerMedianMilliseconds;
            public double applySimulationCommandsJobMedianMilliseconds;
            public double copyHashMapToStatesJobMedianMilliseconds;
            public double gcAllocBytesPerFrame;
        }

        private sealed class RawMeasurementRange
        {
            public int firstRawFrame;
            public int lastRawFrame;
            public int firstDisplayFrame;
            public int lastDisplayFrame;
        }

        private sealed class RawMeasurementRecord
        {
            public int rawFrame;
            public int measurementSequence;
            public int unityFrame;
        }

        private sealed class WorkerFrameMetrics
        {
            public double maximumRequiredJobMilliseconds;
            public double applySimulationCommandsJobMilliseconds;
            public double copyHashMapToStatesJobMilliseconds;
        }

        private sealed class MemorySnapshotResult
        {
            public ulong totalCommittedBytes;
            public ulong nativeCommittedBytes;
        }
    }
}
