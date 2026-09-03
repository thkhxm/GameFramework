using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Audio;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Localization;
using TGF.Game.Logging;
using TGF.Game.Network.Transport;
using TGF.Game.Performance.Jobs;
using TGF.Game.Platform;
using TGF.Game.Resource;
using TGF.Game.Save;
using TGF.Game.SDK.Composition;
using TGF.Game.SDK.Runtime;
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
        private readonly IHotUpdateRuntime hotUpdate;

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
            ITelemetryService telemetry,
            IHotUpdateRuntime hotUpdate = null)
            : this(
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
                telemetry,
                SdkCompositionFactory.Create(),
                hotUpdate)
        {
        }

        internal BootstrapCompositionRoot(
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
            ITelemetryService telemetry,
            SdkComposition sdkComposition,
            IHotUpdateRuntime hotUpdate = null)
        {
            Log = log ?? throw new ArgumentNullException(nameof(log));
            Telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
            Sdk = sdkComposition ?? throw new ArgumentNullException(nameof(sdkComposition));
            Context = new GameContext(
                log,
                time,
                resources,
                config,
                network,
                save,
                platform,
                Sdk.Authentication,
                Sdk.Advertisements,
                Sdk.Analytics,
                localization,
                audio,
                performance);

            var services = new List<IFrameworkService>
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
            for (var index = 0; index < Sdk.ServicesInStartOrder.Count; index++)
            {
                services.Add(Sdk.ServicesInStartOrder[index]);
            }
            servicesInStartOrder = services.AsReadOnly();

            bootstrapContext = new BootstrapContext(Context, telemetry);
            this.hotUpdate = hotUpdate;
            pipeline = new BootstrapPipeline(CreateSteps(servicesInStartOrder, hotUpdate), log);
            State = BootstrapLifecycleState.Created;
        }

        /// <summary>
        /// 仅供 Bootstrap 场景适配边界观察，业务代码应使用构造函数接收最小接口。
        /// </summary>
        public static BootstrapCompositionRoot Current { get; private set; }

        public IGameContext Context { get; }

        public ILogService Log { get; }

        public ITelemetryService Telemetry { get; }

        internal SdkComposition Sdk { get; }

        internal IReadOnlyList<IFrameworkService> ServicesInStartOrder =>
            servicesInStartOrder;

        public IHotUpdateRuntime HotUpdate => hotUpdate;

        public BootstrapLifecycleState State { get; private set; }

        public BootstrapRunResult LastResult { get; private set; }

        public static BootstrapCompositionRoot CreateDefault(BuildIdentity identity)
        {
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }

            var identityProvider = new AtomicBuildIdentityProvider(identity);
            var log = new UnityStructuredLogService(
                identityProvider,
                BootstrapBuildProfileRuntime.ValidateAndResolveLogSeverity(identity));
            UnityCrashIdentityReporter.Attach(identityProvider, log);
            var time = new UnityTimeService();
            var resources = new YooAssetResourceService(
                YooAssetRuntimeSettings.CreateDefault(identity),
                log,
                identityProvider);
            var config = new YooAssetConfigService(
                resources,
                identity,
                identityProvider);
            var platform = new UnityPlatformService(log, identity.Channel);
            var networkResult = TgfRuntimeNetworkFactory.CreateFromProcess(
                identity,
                platform.Platform,
                log);
            if (networkResult.Status == TgfRuntimeNetworkFactoryStatus.InvalidConfiguration)
            {
                throw new InvalidDataException(networkResult.Diagnostic);
            }

            INetworkService network = networkResult.IsConfigured
                ? networkResult.Service
                : new TgfUnconfiguredNetworkService(networkResult.Diagnostic, log);
            var save = new VersionedFileSaveService(
                new VersionedFileSaveOptions(
                    Path.Combine(Application.persistentDataPath, "TGF", "Saves"),
                    1),
                new SaveMigrationRegistry(),
                log);
            var localization = new YooStringTableLocalizationService(
                resources,
                log,
                FrameworkLocalizationCatalog.Create(),
                FrameworkLocalizationCatalog.DefaultLocaleCode);
            var audio = new UnityAudioService(resources, log);
            var performance = new JobsBurstPerformanceService();
            var telemetry = new StructuredTelemetryService(log);

            var hotUpdate = new HotUpdateRuntimeLoader(
                resources,
                log,
                identityProvider: identityProvider);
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
                telemetry,
                hotUpdate);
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
                hotUpdate?.Tick(deltaTime);
            }
        }

        public void LateTick(float deltaTime)
        {
            if (State == BootstrapLifecycleState.Running)
            {
                hotUpdate?.LateTick(deltaTime);
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            return ShutdownAsync(token, null);
        }

        /// <summary>
        /// 按“热更新运行时、依赖热更新的外部运行时、基础服务”的固定顺序关闭。
        /// 外部运行时回调用于释放表现层等后装配对象，且无论其是否失败都会继续释放基础服务。
        /// </summary>
        public async UniTask ShutdownAsync(
            CancellationToken token,
            Func<CancellationToken, UniTask> shutdownDependentRuntime)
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

                if (hotUpdate != null
                    && (hotUpdate.IsInitialized || hotUpdate.Entry != null))
                {
                    try
                    {
                        await hotUpdate.ShutdownAsync(token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancellationObserved = true;
                        try
                        {
                            await hotUpdate.ShutdownAsync(CancellationToken.None);
                        }
                        catch (Exception cleanupException)
                        {
                            firstFailure = cleanupException;
                            Log.Error(cleanupException, "Bootstrap", "Shutdown.HotUpdate");
                        }
                    }
                    catch (Exception exception)
                    {
                        firstFailure = exception;
                        Log.Error(exception, "Bootstrap", "Shutdown.HotUpdate");
                    }
                }

                if (shutdownDependentRuntime != null)
                {
                    try
                    {
                        await shutdownDependentRuntime(token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancellationObserved = true;
                        try
                        {
                            await shutdownDependentRuntime(CancellationToken.None);
                        }
                        catch (Exception cleanupException)
                        {
                            firstFailure = firstFailure ?? cleanupException;
                            Log.Error(
                                cleanupException,
                                "Bootstrap",
                                "Shutdown.DependentRuntime");
                        }
                    }
                    catch (Exception exception)
                    {
                        firstFailure = firstFailure ?? exception;
                        Log.Error(
                            exception,
                            "Bootstrap",
                            "Shutdown.DependentRuntime");
                    }
                }

                for (var index = servicesInStartOrder.Count - 1; index >= 0; index--)
                {
                    var service = servicesInStartOrder[index];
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
            IReadOnlyList<IFrameworkService> services,
            IHotUpdateRuntime hotUpdate)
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

            if (hotUpdate != null)
            {
                steps.Add(new DelegateBootstrapStep(
                    "InitializeHotUpdateRuntime",
                    2f,
                    (context, token) => hotUpdate.InitializeAsync(context.Game, token)));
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
            if (hotUpdate != null
                && (hotUpdate.IsInitialized || hotUpdate.Entry != null))
            {
                try
                {
                    await hotUpdate.ShutdownAsync(token);
                }
                catch (Exception exception)
                {
                    Log.Error(exception, "Bootstrap", "Rollback.HotUpdate");
                }
            }

            for (var index = servicesInStartOrder.Count - 1; index >= 0; index--)
            {
                var service = servicesInStartOrder[index];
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
