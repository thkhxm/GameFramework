using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Firebase;
using Firebase.Analytics;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;

namespace TGF.Game.SDK.Analytics.Firebase
{
    /// <summary>
    /// Firebase Analytics 的移动端 sink。它只在 activation 门禁允许后检查依赖、取得默认 App 并发送事件。
    /// </summary>
    public sealed class FirebaseAnalyticsSinkAdapter : SdkLifecycleService, IAnalyticsSinkAdapter
    {
        private static readonly SdkProviderId FirebaseProviderId =
            new SdkProviderId("firebase");

        private readonly ISdkActivationPolicy activationPolicy;
        private readonly SemaphoreSlim activationGate = new SemaphoreSlim(1, 1);
        private FirebaseApp firebaseApp;
        private bool collectionEnabled;
        private bool privacyStateUncertain;
        private bool activationSubscriptionActive;
        private long activationGeneration;

        internal FirebaseAnalyticsSinkAdapter(ISdkActivationPolicy activationPolicy)
        {
            this.activationPolicy = activationPolicy
                ?? throw new ArgumentNullException(nameof(activationPolicy));
        }

        public SdkProviderId ProviderId => FirebaseProviderId;

        public override bool IsAvailable => base.IsAvailable
            && !privacyStateUncertain
            && IsActivationAllowed();

        public async UniTask SendAsync(AnalyticsEvent analyticsEvent, CancellationToken token)
        {
            if (analyticsEvent == null)
            {
                throw new ArgumentNullException(nameof(analyticsEvent));
            }

            using (var operation = BeginOperation("FirebaseAnalytics.Send", token))
            {
                operation.Token.ThrowIfCancellationRequested();
                EnsureActivationAllowed("FirebaseAnalytics.Send");
                await EnsureActivatedAsync(operation.Token);

                try
                {
                    var parameters = FirebaseAnalyticsParameterMapper.Map(analyticsEvent);
                    operation.Token.ThrowIfCancellationRequested();
                    EnsureActivationAllowed("FirebaseAnalytics.Send");
                    global::Firebase.Analytics.FirebaseAnalytics.LogEvent(
                        analyticsEvent.Name,
                        parameters);
                    return;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (FrameworkOperationException)
                {
                    throw;
                }
                catch (Exception)
                {
                    throw CreateSdkOperationException(
                        "FirebaseAnalytics.Send",
                        FrameworkErrorCode.SdkProviderFailure,
                        "Firebase Analytics 未接受埋点事件。");
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            activationPolicy.ActivationChanged += OnActivationChanged;
            activationSubscriptionActive = true;
            return UniTask.CompletedTask;
        }

#if UNITY_EDITOR
        private UniTask EnsureActivatedAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            throw new FrameworkOperationException(
                "FirebaseAnalytics.Activate",
                new FrameworkFailure(
                    FrameworkErrorCategory.Platform,
                    FrameworkErrorCode.PlatformOperationUnsupported,
                    "Firebase Analytics 真实采集仅允许在 Android 或 iOS Player 中激活。"));
        }
#else
        private async UniTask EnsureActivatedAsync(CancellationToken token)
        {
            await activationGate.WaitAsync(token);
            try
            {
                var generation = Interlocked.Read(ref activationGeneration);
                if (privacyStateUncertain)
                {
                    throw CreateSdkOperationException(
                        "FirebaseAnalytics.Activate",
                        FrameworkErrorCode.SdkOutcomeUnknown,
                        "Firebase 采集撤回结果未知，必须完成关闭后再重新创建服务。" );
                }

                EnsureActivationCurrent(generation);
                if (firebaseApp == null)
                {
                    var dependencyStatus = await FirebaseApp.CheckAndFixDependenciesAsync();
                    token.ThrowIfCancellationRequested();
                    if (dependencyStatus != DependencyStatus.Available)
                    {
                        throw CreateSdkOperationException(
                            "FirebaseAnalytics.Activate",
                            FrameworkErrorCode.SdkProviderInitializationFailed,
                            "Firebase 依赖检查未通过，拒绝创建默认 App。");
                    }

                    EnsureActivationCurrent(generation);
                    firebaseApp = FirebaseApp.DefaultInstance;
                    if (firebaseApp == null)
                    {
                        throw CreateSdkOperationException(
                            "FirebaseAnalytics.Activate",
                            FrameworkErrorCode.SdkProviderNotConfigured,
                            "Firebase 默认 App 不可用，请检查移动端配置文件。");
                    }

                    // 原生配置已在进程启动前关闭采集；这里再次关闭后才允许按当前许可开启。
                    global::Firebase.Analytics.FirebaseAnalytics
                        .SetAnalyticsCollectionEnabled(false);
                }

                token.ThrowIfCancellationRequested();
                EnsureActivationCurrent(generation);
                if (!collectionEnabled)
                {
                    global::Firebase.Analytics.FirebaseAnalytics
                        .SetAnalyticsCollectionEnabled(true);
                    collectionEnabled = true;
                }

                if (!IsActivationAllowed()
                    || generation != Interlocked.Read(ref activationGeneration))
                {
                    if (!TryDisableCollectionAfterRevocation())
                    {
                        throw CreateSdkOperationException(
                            "FirebaseAnalytics.Activate",
                            FrameworkErrorCode.SdkOutcomeUnknown,
                            "Firebase 采集开启后许可发生竞态且无法确认已关闭。" );
                    }

                    throw CreateSdkOperationException(
                        "FirebaseAnalytics.Activate",
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "Firebase 初始化期间激活许可已撤回。" );
                }
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception)
            {
                throw CreateSdkOperationException(
                    "FirebaseAnalytics.Activate",
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "Firebase 默认 App 创建失败，请检查 Android 或 iOS 的 Firebase 配置。");
            }
            finally
            {
                activationGate.Release();
            }
        }
#endif

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            ReleaseFirebaseResources();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            try
            {
                UnsubscribeActivationPolicy();
                ReleaseFirebaseResources();
            }
            finally
            {
                activationGate.Dispose();
            }

            return UniTask.CompletedTask;
        }

        private bool IsActivationAllowed()
        {
            try
            {
                return activationPolicy.IsAnalyticsActivationAllowed(FirebaseProviderId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void EnsureActivationAllowed(string operation)
        {
            if (!IsActivationAllowed())
            {
                throw CreateSdkOperationException(
                    operation,
                    FrameworkErrorCode.SdkActivationNotAllowed,
                    "Firebase Analytics 尚未获得激活许可，拒绝初始化或发送数据。");
            }
        }

        private void EnsureActivationCurrent(long generation)
        {
            if (!IsActivationAllowed()
                || generation != Interlocked.Read(ref activationGeneration))
            {
                throw CreateSdkOperationException(
                    "FirebaseAnalytics.Activate",
                    FrameworkErrorCode.SdkActivationNotAllowed,
                    "Firebase 初始化期间激活许可已撤回。" );
            }
        }

        private void OnActivationChanged(SdkActivationChange change)
        {
            if (change.Capability != SdkActivationCapability.Analytics
                || change.ProviderId != FirebaseProviderId
                || change.Allowed)
            {
                return;
            }

            Interlocked.Increment(ref activationGeneration);
            TryDisableCollectionAfterRevocation();
        }

        private bool TryDisableCollectionAfterRevocation()
        {
            try
            {
                if (collectionEnabled)
                {
                    global::Firebase.Analytics.FirebaseAnalytics
                        .SetAnalyticsCollectionEnabled(false);
                }

                collectionEnabled = false;
                privacyStateUncertain = false;
                return true;
            }
            catch (Exception)
            {
                var app = firebaseApp;
                try
                {
                    app?.Dispose();
                    firebaseApp = null;
                    collectionEnabled = false;
                    privacyStateUncertain = false;
                    return true;
                }
                catch
                {
                    collectionEnabled = true;
                    privacyStateUncertain = true;
                    return false;
                }
            }
        }

        private void UnsubscribeActivationPolicy()
        {
            if (!activationSubscriptionActive)
            {
                return;
            }

            activationPolicy.ActivationChanged -= OnActivationChanged;
            activationSubscriptionActive = false;
        }

        private void ReleaseFirebaseResources()
        {
            var app = firebaseApp;
            Exception firstFailure = null;
            try
            {
                if (app != null || collectionEnabled || privacyStateUncertain)
                {
                    global::Firebase.Analytics.FirebaseAnalytics
                        .SetAnalyticsCollectionEnabled(false);
                }
            }
            catch (Exception exception)
            {
                firstFailure = exception;
            }

            try
            {
                app?.Dispose();
            }
            catch (Exception exception)
            {
                firstFailure = firstFailure ?? exception;
            }

            if (firstFailure != null)
            {
                privacyStateUncertain = true;
                throw new InvalidOperationException(
                    "Firebase Analytics 无法确认采集与默认 App 已关闭。",
                    firstFailure);
            }

            firebaseApp = null;
            collectionEnabled = false;
            privacyStateUncertain = false;
        }
    }

    /// <summary>
    /// 在厂商边界把 AOT 标量参数映射为 Firebase Parameter，禁止 object 与可变字典越界。
    /// </summary>
    internal static class FirebaseAnalyticsParameterMapper
    {
        private const int MaximumFirebaseNameLength = 40;
        private const int MaximumFirebaseStringValueLength = 100;
        private const int MaximumFirebaseParameterCount = 25;
        private const string CorrelationParameterName = "tgf_correlation_id";

        public static Parameter[] Map(AnalyticsEvent analyticsEvent)
        {
            ValidateFirebaseName(analyticsEvent.Name, "事件名");
            var sourceParameters = analyticsEvent.CopyParameters();
            var includeCorrelationId = !string.IsNullOrEmpty(analyticsEvent.CorrelationId);
            var totalParameterCount = sourceParameters.Length + (includeCorrelationId ? 1 : 0);
            if (totalParameterCount > MaximumFirebaseParameterCount)
            {
                ThrowRejected("Firebase 单个事件最多允许 25 个参数。");
            }

            var mapped = new List<Parameter>(totalParameterCount);
            var parameterNames = new HashSet<string>(StringComparer.Ordinal);
            if (includeCorrelationId)
            {
                if (analyticsEvent.CorrelationId.Length > MaximumFirebaseStringValueLength)
                {
                    ThrowRejected("埋点关联标识超过 Firebase 字符串参数长度限制。");
                }

                parameterNames.Add(CorrelationParameterName);
                mapped.Add(new Parameter(CorrelationParameterName, analyticsEvent.CorrelationId));
            }

            for (var index = 0; index < sourceParameters.Length; index++)
            {
                var parameter = sourceParameters[index];
                if (!parameter.IsValid)
                {
                    ThrowRejected("埋点参数快照无效。");
                }

                ValidateFirebaseName(parameter.Name, "参数名");
                if (!parameterNames.Add(parameter.Name))
                {
                    ThrowRejected("Firebase 事件参数名不能重复。");
                }

                switch (parameter.Kind)
                {
                    case AnalyticsParameterKind.String:
                        if (parameter.StringValue.Length > MaximumFirebaseStringValueLength)
                        {
                            ThrowRejected("埋点字符串参数超过 Firebase 长度限制。");
                        }

                        mapped.Add(new Parameter(parameter.Name, parameter.StringValue));
                        break;
                    case AnalyticsParameterKind.Int64:
                        mapped.Add(new Parameter(parameter.Name, parameter.Int64Value));
                        break;
                    case AnalyticsParameterKind.Double:
                        mapped.Add(new Parameter(parameter.Name, parameter.DoubleValue));
                        break;
                    case AnalyticsParameterKind.Boolean:
                        // Firebase Parameter 只接受字符串、Int64 或 Double，布尔值以 0/1 的 Int64 表达。
                        mapped.Add(new Parameter(parameter.Name, parameter.BooleanValue ? 1L : 0L));
                        break;
                    default:
                        ThrowRejected("埋点参数类型不受 Firebase 支持。");
                        break;
                }
            }

            return mapped.ToArray();
        }

        private static void ValidateFirebaseName(string value, string description)
        {
            if (string.IsNullOrEmpty(value)
                || value.Length > MaximumFirebaseNameLength
                || !IsAsciiLetter(value[0])
                || StartsWithReservedPrefix(value))
            {
                ThrowRejected($"Firebase {description}不符合命名规则。");
            }

            for (var index = 1; index < value.Length; index++)
            {
                var character = value[index];
                if (!IsAsciiLetter(character)
                    && !IsAsciiDigit(character)
                    && character != '_')
                {
                    ThrowRejected($"Firebase {description}只能包含 ASCII 字母、数字或下划线。");
                }
            }
        }

        private static bool StartsWithReservedPrefix(string value)
        {
            return value.StartsWith("firebase_", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("google_", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("ga_", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAsciiLetter(char value)
        {
            return (value >= 'A' && value <= 'Z') || (value >= 'a' && value <= 'z');
        }

        private static bool IsAsciiDigit(char value)
        {
            return value >= '0' && value <= '9';
        }

        private static void ThrowRejected(string message)
        {
            throw new FrameworkOperationException(
                "FirebaseAnalytics.Send",
                new FrameworkFailure(
                    FrameworkErrorCategory.ThirdPartySdk,
                    FrameworkErrorCode.AnalyticsEventRejected,
                    message));
        }
    }
}
