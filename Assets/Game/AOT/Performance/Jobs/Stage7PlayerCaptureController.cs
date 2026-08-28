using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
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
        public const string DiagnosticModeSwitch = "-tgfStage7DiagnosticMode";
        public const string ReadyLogMarker = "[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY]";
        public const string FailureLogMarker = "[FRAMEWORK_STAGE7_PLAYER_CAPTURE_FAILED]";
        public const string DiagnosticModeReadyLogMarker =
            "[FRAMEWORK_STAGE7_DIAGNOSTIC_MODE_READY]";
        public const string DiagnosticReadyLogMarker = "[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY]";
        public const string ProductionCaptureMode = "production";
        public const string ProductionBaselineDiagnosticMode = "production-baseline";
        public const string ThreeWithoutShutdownCaptureMode = "three-no-shutdown";
        public const string SingleAfterShutdownCaptureMode = "single-after-shutdown";
        public const string SnapshotProgressFileName = "snapshot-progress.json";
        public const string CaptureMetadataSchemaVersion = "4";
        public const string SnapshotProgressSchemaVersion = "4";
        public const int AfterPeakSettleFrames = 1;
        public const int AfterShutdownSettleFrames = 120;
        public const double AfterShutdownSettleSeconds = 2.0;
        public const CaptureFlags SnapshotCaptureFlags =
            CaptureFlags.ManagedObjects |
            CaptureFlags.NativeObjects |
            CaptureFlags.NativeAllocations;

        private const int EntityCount = 10_000;
        private const int WarmupFrames = 300;
        private const int MeasurementFrames = 300;
        private const int SnapshotTimeoutFrames = 1_800;
        private const int RequiredStableRawProfilerFrames = 5;
        private const int RawProfilerBufferBytes = 256 * 1024 * 1024;
        private static readonly TimeSpan RawProfilerFlushTimeout = TimeSpan.FromSeconds(120.0);
        private static readonly TimeSpan RequiredRawProfilerStableDuration = TimeSpan.FromSeconds(1.0);
        private const string RawProfilerFileName = "stage7-player.raw";
        private const string MetadataFileName = "capture-metadata.json";
        private const string SteadySnapshotFileName = "memory-steady.snap";
        private const string PeakSnapshotFileName = "memory-peak.snap";
        private const string ShutdownSnapshotFileName = "memory-after-shutdown.snap";

        private JobsBurstPerformanceService service;
        private SimulationCommandBatch workload;
        private string outputDirectory;
        private CaptureMetadata metadata;
        private string captureMode;
        private CapturePhase phase;
        private int warmupFrameCount;
        private int measurementFrameCount;
        private int snapshotWaitFrames;
        private int stableRawProfilerFrames;
        private long previousRawProfilerLength = -1L;
        private long previousRawProfilerWriteTicks = -1L;
        private bool snapshotRequested;
        private bool memoryMetadataSubscribed;
        private bool completed;
        private string currentSnapshotName;
        private string currentSnapshotStartedUtc;
        private string currentSnapshotTemporaryPath;
        private int currentSnapshotSequence;
        private int snapshotSequence;
        private long playerLoopSequence;
        private long activeSnapshotRequestId;
        private DateTimeOffset rawProfilerWaitStartedUtc;
        private DateTimeOffset rawProfilerStableStartedUtc;
        private string finalizedRawProfilerSha256;
        private Stage7ProfilerSessionMetadata sessionMetadata;
        private readonly Stage7SnapshotCompletionLatch snapshotCompletionLatch =
            new Stage7SnapshotCompletionLatch();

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
                FrameworkApplicationLifetime.RequestQuit(2);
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
                captureMode = ReadCaptureMode();
                workload = CreateWorkload();
                metadata = new CaptureMetadata
                {
                    schemaVersion = CaptureMetadataSchemaVersion,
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
                    captureMode = captureMode,
                    rawProfilerPath = Path.Combine(outputDirectory, RawProfilerFileName),
                    steadySnapshotPath = Path.Combine(outputDirectory, SteadySnapshotFileName),
                    peakSnapshotPath = Path.Combine(outputDirectory, PeakSnapshotFileName),
                    afterShutdownSnapshotPath = Path.Combine(outputDirectory, ShutdownSnapshotFileName),
                    entityCount = EntityCount,
                    warmupFrames = WarmupFrames,
                    requestedMeasurementFrames = MeasurementFrames,
                    configuredAfterPeakSettleFrames = AfterPeakSettleFrames,
                    configuredAfterShutdownSettleFrames = AfterShutdownSettleFrames,
                    configuredAfterShutdownSettleSeconds = AfterShutdownSettleSeconds,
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
                if (captureMode != ProductionCaptureMode)
                {
                    Debug.Log(
                        $"{DiagnosticModeReadyLogMarker} mode={captureMode} " +
                        $"captureId={metadata.captureId}");
                }

                MemoryProfiler.CreatingMetadata += OnCreatingMemorySnapshotMetadata;
                memoryMetadataSubscribed = true;
                StopProfiler();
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

            long currentPlayerLoopSequence = Interlocked.Increment(ref playerLoopSequence);
            try
            {
                switch (phase)
                {
                    case CapturePhase.Warmup:
                        ExecuteWorkloadFrame();
                        warmupFrameCount++;
                        if (warmupFrameCount >= WarmupFrames)
                        {
                            if (captureMode == SingleAfterShutdownCaptureMode)
                            {
                                phase = CapturePhase.StartingProfiler;
                            }
                            else
                            {
                                RequestSnapshot(CapturePhase.SteadySnapshot, metadata.steadySnapshotPath);
                            }
                        }

                        break;
                    case CapturePhase.StartingProfiler:
                        StartProfiler();
                        phase = CapturePhase.Measuring;
                        break;
                    case CapturePhase.Measuring:
                        if (measurementFrameCount >= MeasurementFrames)
                        {
                            throw new InvalidOperationException("阶段七测量帧计数已越过固定上限。");
                        }

                        ExecuteWorkloadFrame();
                        if (measurementFrameCount == 0)
                        {
                            metadata.firstMeasurementUnityFrame = Time.frameCount;
                        }

                        EmitMeasurementFrameMetadata(measurementFrameCount);
                        measurementFrameCount++;
                        if (measurementFrameCount == MeasurementFrames)
                        {
                            metadata.lastMeasurementUnityFrame = Time.frameCount;
                            phase = CapturePhase.StoppingProfiler;
                        }

                        break;
                    case CapturePhase.StoppingProfiler:
                        StopProfiler();
                        stableRawProfilerFrames = 0;
                        previousRawProfilerLength = -1L;
                        previousRawProfilerWriteTicks = -1L;
                        rawProfilerWaitStartedUtc = DateTimeOffset.UtcNow;
                        rawProfilerStableStartedUtc = rawProfilerWaitStartedUtc;
                        phase = CapturePhase.WaitingForRawProfilerFlush;
                        break;
                    case CapturePhase.WaitingForRawProfilerFlush:
                        WaitForRawProfilerFlush();
                        break;
                    case CapturePhase.ReadyForPeakSnapshot:
                        if (captureMode == SingleAfterShutdownCaptureMode)
                        {
                            phase = CapturePhase.ShuttingDown;
                        }
                        else
                        {
                            RequestSnapshot(CapturePhase.PeakSnapshot, metadata.peakSnapshotPath);
                        }

                        break;
                    case CapturePhase.SettlingAfterPeak:
                        if (captureMode == ThreeWithoutShutdownCaptureMode)
                        {
                            if (metadata.diagnosticNoShutdownAnchorUnityFrame <= 0)
                            {
                                if (Time.frameCount - metadata.peakSnapshotCompletedUnityFrame <
                                    AfterPeakSettleFrames + 1)
                                {
                                    break;
                                }

                                metadata.diagnosticNoShutdownAnchorUtc =
                                    DateTimeOffset.UtcNow.ToString("O");
                                metadata.diagnosticNoShutdownAnchorUnityFrame = Time.frameCount;
                                metadata.diagnosticNoShutdownAnchorRealtimeSeconds =
                                    Time.realtimeSinceStartupAsDouble;
                                break;
                            }

                            int diagnosticSettledFrames =
                                Time.frameCount - metadata.diagnosticNoShutdownAnchorUnityFrame;
                            double diagnosticSettledSeconds =
                                Time.realtimeSinceStartupAsDouble -
                                metadata.diagnosticNoShutdownAnchorRealtimeSeconds;
                            if (diagnosticSettledFrames >= AfterShutdownSettleFrames &&
                                diagnosticSettledSeconds >= AfterShutdownSettleSeconds)
                            {
                                RequestSnapshot(
                                    CapturePhase.AfterShutdownSnapshot,
                                    metadata.afterShutdownSnapshotPath);
                            }

                            break;
                        }

                        if (Time.frameCount - metadata.peakSnapshotCompletedUnityFrame >=
                            AfterPeakSettleFrames)
                        {
                            phase = CapturePhase.ShuttingDown;
                        }

                        break;
                    case CapturePhase.ShuttingDown:
                    {
                        JobsBurstPerformanceService shuttingDownService = service ??
                            throw new InvalidOperationException("阶段七性能服务在关闭前已丢失。");
                        service = null;
                        metadata.shutdownInvocationCount++;
                        metadata.persistentContainersBeforeShutdown =
                            shuttingDownService.Diagnostics.PersistentContainerCount;
                        try
                        {
                            shuttingDownService.ShutdownAsync(default).GetAwaiter().GetResult();
                            metadata.persistentContainersAfterShutdown =
                                shuttingDownService.Diagnostics.PersistentContainerCount;
                        }
                        finally
                        {
                            shuttingDownService.Dispose();
                            metadata.serviceDisposeCompletedUtc =
                                DateTimeOffset.UtcNow.ToString("O");
                        }

                        metadata.shutdownCompletedUtc = DateTimeOffset.UtcNow.ToString("O");
                        metadata.shutdownCompletedUnityFrame = Time.frameCount;
                        metadata.shutdownCompletedRealtimeSeconds =
                            Time.realtimeSinceStartupAsDouble;
                        phase = CapturePhase.SettlingAfterShutdown;
                        break;
                    }
                    case CapturePhase.SettlingAfterShutdown:
                    {
                        int settledFrames =
                            Time.frameCount - metadata.shutdownCompletedUnityFrame;
                        double settledSeconds =
                            Time.realtimeSinceStartupAsDouble -
                            metadata.shutdownCompletedRealtimeSeconds;
                        if (settledFrames >= AfterShutdownSettleFrames &&
                            settledSeconds >= AfterShutdownSettleSeconds)
                        {
                            RequestSnapshot(
                                CapturePhase.AfterShutdownSnapshot,
                                metadata.afterShutdownSnapshotPath);
                        }

                        break;
                    }
                    case CapturePhase.WaitingForSnapshot:
                        if (snapshotCompletionLatch.TryTake(
                                currentPlayerLoopSequence,
                                out Stage7SnapshotCompletion completion))
                        {
                            phase = CapturePhase.FinalizingSnapshot;
                            FinalizeSnapshotCompletion(completion, currentPlayerLoopSequence);
                            break;
                        }

                        snapshotWaitFrames++;
                        if (snapshotWaitFrames > SnapshotTimeoutFrames)
                        {
                            throw new TimeoutException("Memory Profiler 快照回调超时。");
                        }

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
            CloseSnapshotLifecycle();
            TryCleanup(StopProfiler, "关闭 Profiler");
            TryCleanup(UnsubscribeMemoryMetadata, "取消 Memory Profiler 元数据订阅");
            TryCleanup(DisposeService, "释放阶段七性能服务");
        }

        private void OnDestroy()
        {
            CloseSnapshotLifecycle();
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

            if (Profiler.enabled ||
                Profiler.enableBinaryLog ||
                !string.IsNullOrEmpty(Profiler.logFile))
            {
                throw new InvalidOperationException(
                    "Memory Profiler 快照请求期间二进制 Profiler 仍处于活动状态。");
            }

            currentSnapshotName = Path.GetFileName(path);
            currentSnapshotSequence = GetExpectedSnapshotSequence(requestedPhase);
            if (currentSnapshotSequence != snapshotSequence + 1)
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 快照顺序不连续：期望 {snapshotSequence + 1}，实际 {currentSnapshotSequence}。");
            }

            activeSnapshotRequestId = checked(activeSnapshotRequestId + 1L);
            snapshotCompletionLatch.Begin(activeSnapshotRequestId);
            snapshotRequested = true;
            snapshotWaitFrames = 0;
            snapshotSequence = currentSnapshotSequence;
            phase = CapturePhase.WaitingForSnapshot;
            string temporaryPath = Path.ChangeExtension(path, ".tmpsnap");
            currentSnapshotTemporaryPath = temporaryPath;
            DeleteIfExists(temporaryPath);
            DeleteIfExists(path);
            currentSnapshotStartedUtc = DateTimeOffset.UtcNow.ToString("O");
            if (requestedPhase == CapturePhase.AfterShutdownSnapshot)
            {
                metadata.afterShutdownSnapshotRequestedUtc = currentSnapshotStartedUtc;
                metadata.afterShutdownSnapshotRequestedUnityFrame = Time.frameCount;
                metadata.afterShutdownSnapshotRequestedRealtimeSeconds =
                    Time.realtimeSinceStartupAsDouble;
                int settleAnchorFrame = captureMode == ThreeWithoutShutdownCaptureMode
                    ? metadata.diagnosticNoShutdownAnchorUnityFrame
                    : metadata.shutdownCompletedUnityFrame;
                double settleAnchorSeconds = captureMode == ThreeWithoutShutdownCaptureMode
                    ? metadata.diagnosticNoShutdownAnchorRealtimeSeconds
                    : metadata.shutdownCompletedRealtimeSeconds;
                metadata.actualAfterShutdownSettleFrames =
                    metadata.afterShutdownSnapshotRequestedUnityFrame - settleAnchorFrame;
                metadata.actualAfterShutdownSettleSeconds =
                    metadata.afterShutdownSnapshotRequestedRealtimeSeconds - settleAnchorSeconds;
            }

            WriteSnapshotProgress(
                currentSnapshotName,
                currentSnapshotSequence,
                "started",
                currentSnapshotStartedUtc,
                string.Empty);
            Debug.Log($"[FRAMEWORK_STAGE7_SNAPSHOT_BEGIN] 开始采集 {currentSnapshotName}。");
            long requestId = activeSnapshotRequestId;
            int requestedSequence = currentSnapshotSequence;
            MemoryProfiler.TakeSnapshot(
                temporaryPath,
                (snapshotPath, succeeded) => OnSnapshotCompleted(
                    requestId,
                    requestedPhase,
                    requestedSequence,
                    path,
                    temporaryPath,
                    snapshotPath,
                    succeeded),
                SnapshotCaptureFlags);
        }

        private void OnSnapshotCompleted(
            long requestId,
            CapturePhase requestedPhase,
            int requestedSequence,
            string finalPath,
            string temporaryPath,
            string reportedPath,
            bool succeeded)
        {
            snapshotCompletionLatch.RecordCallback(
                requestId,
                (int)requestedPhase,
                requestedSequence,
                finalPath,
                temporaryPath,
                reportedPath,
                succeeded,
                Interlocked.Read(ref playerLoopSequence),
                DateTimeOffset.UtcNow);
        }

        private void FinalizeSnapshotCompletion(
            Stage7SnapshotCompletion completion,
            long finalizationPlayerLoopSequence)
        {
            if (!snapshotRequested ||
                completion.RequestId != activeSnapshotRequestId ||
                currentSnapshotSequence != completion.RequestedSequence)
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 快照完成记录已过期或顺序错误：{completion.RequestedSequence}。");
            }

            var requestedPhase = (CapturePhase)completion.RequestedPhase;
            if (requestedPhase != CapturePhase.SteadySnapshot &&
                requestedPhase != CapturePhase.PeakSnapshot &&
                requestedPhase != CapturePhase.AfterShutdownSnapshot)
            {
                throw new InvalidOperationException($"未知快照阶段：{completion.RequestedPhase}。");
            }

            snapshotRequested = false;
            metadata.acceptedSnapshotCallbackCount++;
            metadata.lastSnapshotCallbackPlayerLoopSequence = completion.CallbackLoopSequence;
            metadata.lastSnapshotCallbackReceivedUtc = completion.CallbackUtc.ToString("O");
            long deferredPlayerLoopCount =
                finalizationPlayerLoopSequence - completion.CallbackLoopSequence;
            if (deferredPlayerLoopCount < 1L || deferredPlayerLoopCount > int.MaxValue)
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 快照最终化延迟无效：{deferredPlayerLoopCount} 个 PlayerLoop。");
            }

            if (!completion.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 未成功写入快照：{completion.FinalPath}。");
            }

            string actualTemporaryPath = string.IsNullOrWhiteSpace(completion.ReportedPath)
                ? completion.TemporaryPath
                : completion.ReportedPath;
            if (!File.Exists(actualTemporaryPath))
            {
                throw new FileNotFoundException(
                    "Memory Profiler 回调成功但临时快照文件不存在。",
                    actualTemporaryPath);
            }

            if (!PathsEqual(actualTemporaryPath, completion.TemporaryPath))
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 返回了未请求的临时快照路径：{actualTemporaryPath}，" +
                    $"期望为 {completion.TemporaryPath}。");
            }

            DeleteIfExists(completion.FinalPath);
            File.Move(actualTemporaryPath, completion.FinalPath);
            if (!File.Exists(completion.FinalPath) ||
                new FileInfo(completion.FinalPath).Length <= 0L)
            {
                throw new InvalidOperationException(
                    $"Memory Profiler 最终快照为空：{completion.FinalPath}。");
            }

            metadata.completedSnapshotFinalizationCount++;
            metadata.lastSnapshotFinalizationPlayerLoopSequence =
                finalizationPlayerLoopSequence;
            int finalizationDelay = checked((int)deferredPlayerLoopCount);
            if (metadata.minimumSnapshotFinalizationPlayerLoopDelay == 0 ||
                finalizationDelay < metadata.minimumSnapshotFinalizationPlayerLoopDelay)
            {
                metadata.minimumSnapshotFinalizationPlayerLoopDelay = finalizationDelay;
            }

            Debug.Log(
                $"[FRAMEWORK_STAGE7_SNAPSHOT_READY] 已完成 {Path.GetFileName(completion.FinalPath)}。");
            string completedUtc = DateTimeOffset.UtcNow.ToString("O");
            if (requestedPhase == CapturePhase.PeakSnapshot)
            {
                metadata.peakSnapshotCompletedUtc = completedUtc;
                metadata.peakSnapshotCompletedUnityFrame = Time.frameCount;
                metadata.peakSnapshotCompletedRealtimeSeconds =
                    Time.realtimeSinceStartupAsDouble;
            }

            WriteSnapshotProgress(
                currentSnapshotName,
                currentSnapshotSequence,
                "completed",
                currentSnapshotStartedUtc,
                completedUtc,
                metadata.lastSnapshotCallbackReceivedUtc,
                completion.CallbackLoopSequence,
                finalizationPlayerLoopSequence,
                deferredPlayerLoopCount);
            currentSnapshotName = null;
            currentSnapshotStartedUtc = null;
            currentSnapshotTemporaryPath = null;
            currentSnapshotSequence = 0;

            switch (requestedPhase)
            {
                case CapturePhase.SteadySnapshot:
                    phase = CapturePhase.StartingProfiler;
                    break;
                case CapturePhase.PeakSnapshot:
                    phase = CapturePhase.SettlingAfterPeak;
                    break;
                case CapturePhase.AfterShutdownSnapshot:
                    CompleteCapture();
                    break;
                default:
                    throw new InvalidOperationException($"未知快照阶段：{requestedPhase}。");
            }
        }

        private void CompleteCapture()
        {
            int expectedSnapshotCount = captureMode == SingleAfterShutdownCaptureMode ? 1 : 3;
            if (metadata.acceptedSnapshotCallbackCount != expectedSnapshotCount ||
                metadata.completedSnapshotFinalizationCount != expectedSnapshotCount ||
                metadata.minimumSnapshotFinalizationPlayerLoopDelay < 1 ||
                metadata.lastSnapshotFinalizationPlayerLoopSequence <=
                    metadata.lastSnapshotCallbackPlayerLoopSequence)
            {
                throw new InvalidOperationException(
                    "阶段七快照回调与延迟最终化计数未形成完整闭包。");
            }

            metadata.sampleFrameCount = measurementFrameCount;
            metadata.captureEndedUtc = DateTimeOffset.UtcNow.ToString("O");
            if (metadata.rawProfilerBytes <= 0L ||
                !File.Exists(metadata.rawProfilerPath) ||
                new FileInfo(metadata.rawProfilerPath).Length != metadata.rawProfilerBytes ||
                string.IsNullOrWhiteSpace(finalizedRawProfilerSha256) ||
                !string.Equals(
                    metadata.rawProfilerSha256,
                    finalizedRawProfilerSha256,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    ComputeSha256(metadata.rawProfilerPath),
                    finalizedRawProfilerSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Profiler 原始日志在内存快照阶段发生大小或内容漂移。");
            }

            CloseSnapshotLifecycle();
            WriteMetadata();
            UnsubscribeMemoryMetadata();
            completed = true;
            string readyMarker = captureMode == ProductionCaptureMode
                ? ReadyLogMarker
                : $"{DiagnosticReadyLogMarker} mode={captureMode}";
            Debug.Log(
                $"{readyMarker} raw={metadata.rawProfilerPath} frames={measurementFrameCount} " +
                $"steady={metadata.steadySnapshotPath} peak={metadata.peakSnapshotPath} " +
                $"shutdown={metadata.afterShutdownSnapshotPath}");
            FrameworkApplicationLifetime.RequestQuit(0);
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
        }

        private void StopProfiler()
        {
            Profiler.enabled = false;
            Profiler.enableBinaryLog = false;
            Profiler.logFile = string.Empty;
        }

        private void WaitForRawProfilerFlush()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now - rawProfilerWaitStartedUtc > RawProfilerFlushTimeout)
            {
                throw new TimeoutException("Profiler 原始日志在规定时间内未完成写入。");
            }

            if (!File.Exists(metadata.rawProfilerPath))
            {
                return;
            }

            var rawProfilerFile = new FileInfo(metadata.rawProfilerPath);
            long currentLength = rawProfilerFile.Length;
            if (currentLength <= 0L)
            {
                return;
            }

            long currentWriteTicks = rawProfilerFile.LastWriteTimeUtc.Ticks;
            if (currentLength == previousRawProfilerLength &&
                currentWriteTicks == previousRawProfilerWriteTicks)
            {
                stableRawProfilerFrames++;
            }
            else
            {
                previousRawProfilerLength = currentLength;
                previousRawProfilerWriteTicks = currentWriteTicks;
                stableRawProfilerFrames = 0;
                rawProfilerStableStartedUtc = now;
            }

            if (stableRawProfilerFrames < RequiredStableRawProfilerFrames ||
                now - rawProfilerStableStartedUtc < RequiredRawProfilerStableDuration)
            {
                return;
            }

            metadata.rawProfilerBytes = currentLength;
            finalizedRawProfilerSha256 = ComputeSha256(metadata.rawProfilerPath);
            metadata.rawProfilerSha256 = finalizedRawProfilerSha256;
            phase = CapturePhase.ReadyForPeakSnapshot;
        }

        private void Fail(Exception exception)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            CloseSnapshotLifecycle();
            TryCleanup(StopProfiler, "关闭 Profiler");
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
                TryCleanup(UnsubscribeMemoryMetadata, "取消 Memory Profiler 元数据订阅");
                TryCleanup(DisposeService, "释放阶段七性能服务");
            }

            Debug.LogError($"{FailureLogMarker} {exception}");
            FrameworkApplicationLifetime.RequestQuit(2);
        }

        private void DisposeService()
        {
            if (service == null)
            {
                return;
            }

            JobsBurstPerformanceService disposingService = service;
            service = null;
            disposingService.Dispose();
        }

        private void CloseSnapshotLifecycle()
        {
            snapshotCompletionLatch.Close();
            snapshotRequested = false;
            if (!string.IsNullOrWhiteSpace(currentSnapshotTemporaryPath))
            {
                string temporaryPath = currentSnapshotTemporaryPath;
                TryCleanup(
                    () => DeleteIfExists(temporaryPath),
                    "删除未最终化的 Memory Profiler 临时快照");
            }

            currentSnapshotName = null;
            currentSnapshotStartedUtc = null;
            currentSnapshotTemporaryPath = null;
            currentSnapshotSequence = 0;
        }

        private static void TryCleanup(Action cleanup, string description)
        {
            try
            {
                cleanup();
            }
            catch (Exception exception)
            {
                Debug.LogError($"阶段七清理失败（{description}）：{exception}");
            }
        }

        private void WriteMetadata()
        {
            string path = Path.Combine(outputDirectory, MetadataFileName);
            File.WriteAllText(path, JsonUtility.ToJson(metadata, true), new UTF8Encoding(false));
        }

        private void WriteSnapshotProgress(
            string snapshotName,
            int sequence,
            string state,
            string startedUtc,
            string completedUtc,
            string callbackReceivedUtc = "",
            long callbackPlayerLoopSequence = 0L,
            long finalizationPlayerLoopSequence = 0L,
            long deferredPlayerLoopCount = 0L)
        {
            var progress = new SnapshotProgress
            {
                schemaVersion = SnapshotProgressSchemaVersion,
                captureId = metadata.captureId,
                captureMode = metadata.captureMode,
                sequence = sequence,
                snapshot = snapshotName,
                state = state,
                startedUtc = startedUtc,
                completedUtc = completedUtc,
                configuredAfterPeakSettleFrames = metadata.configuredAfterPeakSettleFrames,
                configuredAfterShutdownSettleFrames = metadata.configuredAfterShutdownSettleFrames,
                configuredAfterShutdownSettleSeconds = metadata.configuredAfterShutdownSettleSeconds,
                peakSnapshotCompletedUtc = metadata.peakSnapshotCompletedUtc,
                peakSnapshotCompletedUnityFrame = metadata.peakSnapshotCompletedUnityFrame,
                peakSnapshotCompletedRealtimeSeconds = metadata.peakSnapshotCompletedRealtimeSeconds,
                shutdownCompletedUtc = metadata.shutdownCompletedUtc,
                shutdownCompletedUnityFrame = metadata.shutdownCompletedUnityFrame,
                shutdownCompletedRealtimeSeconds = metadata.shutdownCompletedRealtimeSeconds,
                afterShutdownSnapshotRequestedUtc = metadata.afterShutdownSnapshotRequestedUtc,
                afterShutdownSnapshotRequestedUnityFrame =
                    metadata.afterShutdownSnapshotRequestedUnityFrame,
                afterShutdownSnapshotRequestedRealtimeSeconds =
                    metadata.afterShutdownSnapshotRequestedRealtimeSeconds,
                actualAfterShutdownSettleFrames = metadata.actualAfterShutdownSettleFrames,
                actualAfterShutdownSettleSeconds = metadata.actualAfterShutdownSettleSeconds,
                shutdownInvocationCount = metadata.shutdownInvocationCount,
                persistentContainersBeforeShutdown = metadata.persistentContainersBeforeShutdown,
                persistentContainersAfterShutdown = metadata.persistentContainersAfterShutdown,
                serviceDisposeCompletedUtc = metadata.serviceDisposeCompletedUtc,
                callbackReceivedUtc = callbackReceivedUtc,
                callbackPlayerLoopSequence = callbackPlayerLoopSequence,
                finalizationPlayerLoopSequence = finalizationPlayerLoopSequence,
                deferredPlayerLoopCount = deferredPlayerLoopCount,
                diagnosticNoShutdownAnchorUtc = metadata.diagnosticNoShutdownAnchorUtc,
                diagnosticNoShutdownAnchorUnityFrame =
                    metadata.diagnosticNoShutdownAnchorUnityFrame,
                diagnosticNoShutdownAnchorRealtimeSeconds =
                    metadata.diagnosticNoShutdownAnchorRealtimeSeconds,
            };
            string path = Path.Combine(outputDirectory, SnapshotProgressFileName);
            string temporaryPath = path + ".tmp";
            File.WriteAllText(
                temporaryPath,
                JsonUtility.ToJson(progress, true),
                new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, null);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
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

        private int GetExpectedSnapshotSequence(CapturePhase requestedPhase)
        {
            if (captureMode == SingleAfterShutdownCaptureMode &&
                requestedPhase == CapturePhase.AfterShutdownSnapshot)
            {
                return 1;
            }

            return requestedPhase switch
            {
                CapturePhase.SteadySnapshot => 1,
                CapturePhase.PeakSnapshot => 2,
                CapturePhase.AfterShutdownSnapshot => 3,
                _ => throw new InvalidOperationException($"未知快照阶段：{requestedPhase}。"),
            };
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha256 = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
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

        private static string ReadCaptureMode()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length; index++)
            {
                if (!string.Equals(arguments[index], DiagnosticModeSwitch, StringComparison.Ordinal))
                {
                    continue;
                }

                if (index == arguments.Length - 1)
                {
                    throw new InvalidOperationException($"{DiagnosticModeSwitch} 缺少诊断模式值。");
                }

                string mode = arguments[index + 1];
                if (mode == ProductionBaselineDiagnosticMode ||
                    mode == ThreeWithoutShutdownCaptureMode ||
                    mode == SingleAfterShutdownCaptureMode)
                {
                    return mode;
                }

                throw new InvalidOperationException(
                    $"未知阶段七诊断模式：{mode}。只允许 {ProductionBaselineDiagnosticMode}、" +
                    $"{ThreeWithoutShutdownCaptureMode} 或 {SingleAfterShutdownCaptureMode}。");
            }

            return ProductionCaptureMode;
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
            StartingProfiler = 2,
            Measuring = 3,
            StoppingProfiler = 4,
            WaitingForRawProfilerFlush = 5,
            ReadyForPeakSnapshot = 6,
            PeakSnapshot = 7,
            SettlingAfterPeak = 8,
            ShuttingDown = 9,
            SettlingAfterShutdown = 10,
            AfterShutdownSnapshot = 11,
            WaitingForSnapshot = 12,
            FinalizingSnapshot = 13,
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
    }
}
