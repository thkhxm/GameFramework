using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Audio;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Localization;
using TGF.Game.Logging;
using TGF.Game.Platform;
using TGF.Game.Resource;
using TGF.Game.Save;
using TGF.Game.Telemetry;
using UnityEngine;

namespace TGF.Game.Bootstrap
{
    public enum BootstrapLifecycleState
    {
        Created = 0,
        Initializing = 1,
        Running = 2,
        Faulted = 3,
        ShuttingDown = 4,
        Shutdown = 5,
    }

    /// <summary>
    /// 唯一显式装配入口。该类型不执行反射扫描，也不提供业务层服务定位器。
    /// </summary>
    public sealed class BootstrapCompositionRoot
    {
        private readonly SemaphoreSlim lifecycleGate = new SemaphoreSlim(1, 1);
        private readonly IReadOnlyList<IFrameworkService> servicesInStartOrder;
        private readonly BootstrapPipeline pipeline;
        private readonly BootstrapContext bootstrapContext;

        public BootstrapCompositionRoot(
            ILogService log,
            ITimeService time,
            IResourceService resources,
            IConfigService config,
            INetworkService network,
            ISaveService save,
            IPlatformService platform,
            ILocalizationService localization,
            IAudioService audio,
            IPerformanceService performance,
            ITelemetryService telemetry)
        {
            Log = log ?? throw new ArgumentNullException(nameof(log));
            Telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
            Context = new GameContext(
                log,
                time,
                resources,
                config,
                network,
                save,
                platform,
                localization,
                audio,
                performance);

            servicesInStartOrder = new IFrameworkService[]
            {
                telemetry,
                platform,
                resources,
                config,
                save,
                localization,
                audio,
                network,
                performance,
            };

            bootstrapContext = new BootstrapContext(Context, telemetry);
            pipeline = new BootstrapPipeline(CreateSteps(servicesInStartOrder), log);
            State = BootstrapLifecycleState.Created;
        }

        /// <summary>
        /// 仅供 Bootstrap 场景适配边界观察，业务代码应使用构造函数接收最小接口。
        /// </summary>
        public static BootstrapCompositionRoot Current { get; private set; }

        public IGameContext Context { get; }

        public ILogService Log { get; }

        public ITelemetryService Telemetry { get; }

        public BootstrapLifecycleState State { get; private set; }

        public BootstrapRunResult LastResult { get; private set; }

        public static BootstrapCompositionRoot CreateDefault()
        {
            var identity = new BuildIdentity(
                string.IsNullOrWhiteSpace(Application.buildGUID)
                    ? Application.version
                    : Application.buildGUID,
                "builtin",
                "aot",
                "default");
            var log = new UnityStructuredLogService(
                identity,
                Debug.isDebugBuild ? LogSeverity.Trace : LogSeverity.Information);
            var time = new UnityTimeService();
            var resources = new BootstrapResourceService(log);
            var config = new MemoryConfigService("stage2-bootstrap");
            config.Register(new ConfigSnapshot(
                new ConfigId("framework.bootstrap"),
                "1",
                Encoding.UTF8.GetBytes("{\"offlineModeAllowed\":true}")));
            var network = new DeferredNetworkService();
            var save = new MemorySaveService();
            var platform = new UnityPlatformService(log, "default");
            var localization = new FallbackLocalizationService(log, "zh-CN");
            localization.RegisterLocale(
                "zh-CN",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "framework.ready", "框架基础服务已就绪" },
                    { "framework.failed", "框架基础服务启动失败" },
                });
            var audio = new UnityAudioService(resources, log);
            var performance = new ManagedPerformanceService();
            var telemetry = new StructuredTelemetryService(log);

            return new BootstrapCompositionRoot(
                log,
                time,
                resources,
                config,
                network,
                save,
                platform,
                localization,
                audio,
                performance,
                telemetry);
        }

        public async UniTask<BootstrapRunResult> InitializeAsync(
            CancellationToken token,
            IProgress<float> progress = null)
        {
            await lifecycleGate.WaitAsync(token);
            try
            {
                if (State == BootstrapLifecycleState.Running)
                {
                    return LastResult ?? BootstrapRunResult.Success();
                }

                if (State != BootstrapLifecycleState.Created)
                {
                    throw new FrameworkOperationException(
                        "Bootstrap.Initialize",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Lifecycle,
                            FrameworkErrorCode.StateTransitionRejected,
                            $"Composition Root 当前状态 {State} 不允许初始化。"));
                }

                State = BootstrapLifecycleState.Initializing;
                try
                {
                    LastResult = await pipeline.ExecuteAsync(bootstrapContext, progress, token);
                }
                catch (OperationCanceledException)
                {
                    await ShutdownStartedServicesAsync(CancellationToken.None);
                    State = BootstrapLifecycleState.Faulted;
                    throw;
                }

                if (!LastResult.Succeeded)
                {
                    await ShutdownStartedServicesAsync(CancellationToken.None);
                    State = BootstrapLifecycleState.Faulted;
                    return LastResult;
                }

                State = BootstrapLifecycleState.Running;
                Telemetry.Report(new TelemetryEvent(
                    "Bootstrap",
                    "Ready",
                    string.Empty,
                    new[] { new TelemetryField("state", State.ToString()) }));
                return LastResult;
            }
            finally
            {
                lifecycleGate.Release();
            }
        }

        public void Tick(float deltaTime)
        {
            if (State == BootstrapLifecycleState.Running)
            {
                Context.Performance.Tick(deltaTime);
            }
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            await lifecycleGate.WaitAsync(token);
            try
            {
                if (State == BootstrapLifecycleState.Shutdown)
                {
                    DetachCurrent(this);
                    return;
                }

                State = BootstrapLifecycleState.ShuttingDown;
                Exception firstFailure = null;
                var cancellationObserved = false;

                for (var index = servicesInStartOrder.Count - 1; index >= 0; index--)
                {
                    var service = servicesInStartOrder[index];
                    if (!service.IsInitialized)
                    {
                        continue;
                    }

                    try
                    {
                        await service.ShutdownAsync(token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancellationObserved = true;
                        try
                        {
                            await service.ShutdownAsync(CancellationToken.None);
                        }
                        catch (Exception cleanupException)
                        {
                            firstFailure = firstFailure ?? cleanupException;
                            Log.Error(
                                cleanupException,
                                "Bootstrap",
                                $"Shutdown.{service.GetType().Name}");
                        }
                    }
                    catch (Exception exception)
                    {
                        firstFailure = firstFailure ?? exception;
                        Log.Error(
                            exception,
                            "Bootstrap",
                            $"Shutdown.{service.GetType().Name}");
                    }
                }

                State = BootstrapLifecycleState.Shutdown;
                DetachCurrent(this);

                if (firstFailure != null)
                {
                    throw new FrameworkOperationException(
                        "Bootstrap.Shutdown",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Lifecycle,
                            FrameworkErrorCode.LifecycleFailure,
                            "一个或多个框架服务关闭失败。"),
                        firstFailure);
                }

                if (cancellationObserved)
                {
                    throw new OperationCanceledException(token);
                }
            }
            finally
            {
                lifecycleGate.Release();
            }
        }

        internal static bool TryAttachCurrent(BootstrapCompositionRoot root)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            if (Current != null && !ReferenceEquals(Current, root))
            {
                return false;
            }

            Current = root;
            return true;
        }

        internal static void ResetCurrentBoundary()
        {
            Current = null;
        }

        private static IReadOnlyList<IBootstrapStep> CreateSteps(
            IReadOnlyList<IFrameworkService> services)
        {
            var steps = new List<IBootstrapStep>
            {
                new DelegateBootstrapStep(
                    "ValidateEnvironment",
                    1f,
                    (_, token) => ValidateEnvironmentAsync(token)),
            };

            for (var index = 0; index < services.Count; index++)
            {
                var service = services[index];
                steps.Add(new DelegateBootstrapStep(
                    $"Initialize{service.GetType().Name}",
                    1f,
                    (_, token) => service.InitializeAsync(token)));
            }

            return steps;
        }

        private static UniTask ValidateEnvironmentAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Application.unityVersion.StartsWith("6000.5.", StringComparison.Ordinal))
            {
                throw new FrameworkOperationException(
                    "Bootstrap.ValidateEnvironment",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Environment,
                        FrameworkErrorCode.OperationFailed,
                        $"框架要求 Unity 6000.5.x，当前版本为 {Application.unityVersion}。"));
            }

            return UniTask.CompletedTask;
        }

        private async UniTask ShutdownStartedServicesAsync(CancellationToken token)
        {
            for (var index = servicesInStartOrder.Count - 1; index >= 0; index--)
            {
                var service = servicesInStartOrder[index];
                if (!service.IsInitialized)
                {
                    continue;
                }

                try
                {
                    await service.ShutdownAsync(token);
                }
                catch (Exception exception)
                {
                    Log.Error(
                        exception,
                        "Bootstrap",
                        $"Rollback.{service.GetType().Name}");
                }
            }
        }

        private static void DetachCurrent(BootstrapCompositionRoot root)
        {
            if (ReferenceEquals(Current, root))
            {
                Current = null;
            }
        }
    }
}
