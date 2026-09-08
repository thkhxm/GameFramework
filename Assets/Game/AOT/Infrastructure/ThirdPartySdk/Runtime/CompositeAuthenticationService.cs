using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// 将多个认证 provider 组合为一个业务门面，并在所有 provider 之间执行全局单飞。
    /// </summary>
    public sealed class CompositeAuthenticationService :
        SdkLifecycleService,
        IAuthenticationService
    {
        private readonly IReadOnlyList<IAuthenticationProviderAdapter> adapters;
        private readonly IReadOnlyList<SdkProviderId> providerIds;
        private readonly Dictionary<SdkProviderId, IAuthenticationProviderAdapter> adaptersById;
        private int authenticationInProgress;

        public CompositeAuthenticationService(
            IEnumerable<IAuthenticationProviderAdapter> adapters)
        {
            if (adapters == null)
            {
                throw new ArgumentNullException(nameof(adapters));
            }

            var adapterSnapshot = new List<IAuthenticationProviderAdapter>();
            var providerSnapshot = new List<SdkProviderId>();
            adaptersById = new Dictionary<SdkProviderId, IAuthenticationProviderAdapter>();
            foreach (var adapter in adapters)
            {
                if (adapter == null)
                {
                    throw new ArgumentException("认证 adapter 集合不能包含空项。", nameof(adapters));
                }

                if (!adapter.ProviderId.IsValid)
                {
                    throw new ArgumentException("认证 adapter 必须声明有效 provider 标识。", nameof(adapters));
                }

                if (adaptersById.ContainsKey(adapter.ProviderId))
                {
                    throw new ArgumentException(
                        $"认证 provider 标识不能重复：{adapter.ProviderId}。",
                        nameof(adapters));
                }

                adaptersById.Add(adapter.ProviderId, adapter);
                adapterSnapshot.Add(adapter);
                providerSnapshot.Add(adapter.ProviderId);
            }

            if (adapterSnapshot.Count == 0)
            {
                throw new ArgumentException(
                    "无认证 provider 时必须显式使用 DisabledAuthenticationService。",
                    nameof(adapters));
            }

            providerSnapshot.Sort((left, right) =>
                string.CompareOrdinal(left.Value, right.Value));
            this.adapters = Array.AsReadOnly(adapterSnapshot.ToArray());
            providerIds = Array.AsReadOnly(providerSnapshot.ToArray());
        }

        public IReadOnlyList<SdkProviderId> ProviderIds => providerIds;

        public override bool IsAvailable
        {
            get
            {
                if (!base.IsAvailable)
                {
                    return false;
                }

                for (var index = 0; index < adapters.Count; index++)
                {
                    if (adapters[index].IsAvailable)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public async UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            using (var operation = BeginOperation("Authentication.Authenticate", token))
            {
                if (Interlocked.CompareExchange(ref authenticationInProgress, 1, 0) != 0)
                {
                    throw CreateSdkOperationException(
                        "Authentication.Authenticate",
                        FrameworkErrorCode.SdkOperationInProgress,
                        "已有第三方认证界面正在处理，认证操作必须全局单飞。");
                }

                try
                {
                    if (!adaptersById.TryGetValue(request.ProviderId, out var adapter))
                    {
                        return AuthenticationResult.Failed(
                            request.ProviderId,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkProviderNotConfigured,
                                "当前构建未配置请求的认证 provider。"));
                    }

                    if (!adapter.IsAvailable)
                    {
                        return AuthenticationResult.Failed(
                            request.ProviderId,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkCapabilityUnavailable,
                                "请求的认证 provider 当前不可用。"));
                    }

                    try
                    {
                        var result = await adapter.AuthenticateAsync(request, operation.Token);
                        operation.Token.ThrowIfCancellationRequested();
                        if (result == null || result.ProviderId != request.ProviderId)
                        {
                            return AuthenticationResult.Failed(
                                request.ProviderId,
                                CreateSdkFailure(
                                    FrameworkErrorCode.SdkProviderFailure,
                                    "认证 provider 返回了不符合 SPI 的结果。"));
                        }

                        return result;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (FrameworkOperationException exception)
                    {
                        if (exception.Failure.Category == FrameworkErrorCategory.Lifecycle)
                        {
                            throw new FrameworkOperationException(
                                "Authentication.Authenticate",
                                exception.Failure);
                        }

                        return AuthenticationResult.Failed(
                            request.ProviderId,
                            NormalizeProviderFailure(exception.Failure));
                    }
                    catch (Exception)
                    {
                        return AuthenticationResult.Failed(
                            request.ProviderId,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkProviderFailure,
                                "认证 provider 执行失败。"));
                    }
                }
                finally
                {
                    Volatile.Write(ref authenticationInProgress, 0);
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            for (var index = 0; index < adapters.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var adapter = adapters[index];
                if (!adapter.IsInitialized
                    || adapter.State != SdkCapabilityState.Ready
                    || !adapter.IsAvailable)
                {
                    throw CreateSdkOperationException(
                        "Authentication.Initialize",
                        FrameworkErrorCode.SdkProviderInitializationFailed,
                        $"认证 provider {adapter.ProviderId} 未在 facade 之前就绪。");
                }
            }

            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            return UniTask.CompletedTask;
        }

        private static FrameworkFailure NormalizeProviderFailure(FrameworkFailure failure)
        {
            return failure.Category == FrameworkErrorCategory.ThirdPartySdk
                && failure.Code != FrameworkErrorCode.None
                ? failure
                : CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderFailure,
                    "认证 provider 返回了无效失败分类。");
        }
    }
}
