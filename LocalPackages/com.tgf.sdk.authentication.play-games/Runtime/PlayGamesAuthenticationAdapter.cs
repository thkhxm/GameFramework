using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using GooglePlayGames;
using GooglePlayGames.BasicApi;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;

namespace TGF.Game.SDK.Authentication.PlayGames
{
    /// <summary>
    /// Google Play Games v2 的 Android 平台身份 adapter。
    /// 成功结果只包含平台主体和供后端交换的一次性授权码，不代表游戏会话。
    /// </summary>
    public sealed class PlayGamesAuthenticationAdapter : SdkLifecycleService,
        IAuthenticationProviderAdapter
    {
        private const string AuthenticationOperation = "PlayGames.Authenticate";

        // Play Games 的登录 UI 是进程级资源；取消后的原生回调返回前不能启动下一次请求。
        private static int nativeAuthenticationInProgress;

        private long nextGeneration;
        private long activeGeneration;

        public PlayGamesAuthenticationAdapter(SdkProviderId providerId)
        {
            if (!providerId.IsValid)
            {
                throw new ArgumentException("Play Games provider 标识无效。", nameof(providerId));
            }

            if (providerId != PlayGamesAuthenticationAdapterFactory.ProviderId)
            {
                throw new ArgumentException("Play Games provider 标识与冻结 catalog 不一致。", nameof(providerId));
            }

            ProviderId = providerId;
        }

        public SdkProviderId ProviderId { get; }

        public async UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token)
        {
            ValidateRequest(request);

            using (var operation = BeginOperation(AuthenticationOperation, token))
            {
                if (Interlocked.CompareExchange(
                        ref nativeAuthenticationInProgress,
                        1,
                        0) != 0)
                {
                    throw CreateSdkOperationException(
                        AuthenticationOperation,
                        FrameworkErrorCode.SdkOperationInProgress,
                        "已有 Play Games 认证操作正在等待原生回调。");
                }

                var generation = Interlocked.Increment(ref nextGeneration);
                Interlocked.Exchange(ref activeGeneration, generation);
                using (CancellationTokenRegistration registration = operation.Token
                       .RegisterWithoutCaptureExecutionContext(
                           () => InvalidateGeneration(generation)))
                {
                    return await RunNativeAuthenticationAsync(generation)
                        .AttachExternalCancellation(operation.Token);
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
#if UNITY_EDITOR
            throw new FrameworkOperationException(
                "PlayGames.Initialize",
                new FrameworkFailure(
                    FrameworkErrorCategory.Platform,
                    FrameworkErrorCode.PlatformOperationUnsupported,
                    "Play Games 真实认证仅允许在 Android Player 中初始化。"));
#else
            try
            {
                PlayGamesPlatform platform = PlayGamesPlatform.Instance;
                if (platform == null)
                {
                    throw CreateSdkOperationException(
                        "PlayGames.Initialize",
                        FrameworkErrorCode.SdkProviderInitializationFailed,
                        "Play Games 平台实例不可用。");
                }

                return UniTask.CompletedTask;
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception)
            {
                throw CreateSdkOperationException(
                    "PlayGames.Initialize",
                    FrameworkErrorCode.SdkProviderInitializationFailed,
                    "Play Games 平台初始化失败。");
            }
#endif
        }

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            Interlocked.Exchange(ref activeGeneration, 0L);
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            // PGS v2 没有受支持的登录取消或注销操作；失效代际即可阻止晚到回调完成业务请求。
            Interlocked.Exchange(ref activeGeneration, 0L);
            return UniTask.CompletedTask;
        }

        private async UniTask<AuthenticationResult> RunNativeAuthenticationAsync(long generation)
        {
            try
            {
                if (!IsGenerationActive(generation))
                {
                    return CreateUnavailableResult();
                }

                SignInStatus signInStatus;
                try
                {
                    signInStatus = await StartSignInAsync(false);
                }
                catch (Exception)
                {
                    return CreateProviderFailureResult("Play Games 自动认证调用失败。");
                }

                if (!IsGenerationActive(generation))
                {
                    return CreateUnavailableResult();
                }

                if (signInStatus != SignInStatus.Success)
                {
                    try
                    {
                        signInStatus = await StartSignInAsync(true);
                    }
                    catch (Exception)
                    {
                        return CreateProviderFailureResult("Play Games 手动认证调用失败。");
                    }
                }

                if (!IsGenerationActive(generation))
                {
                    return CreateUnavailableResult();
                }

                if (signInStatus != SignInStatus.Success)
                {
                    return CreateSignInFailureResult(signInStatus);
                }

                string subjectId;
                try
                {
                    subjectId = PlayGamesPlatform.Instance.GetUserId();
                }
                catch (Exception)
                {
                    return CreateProviderFailureResult("Play Games 平台身份读取失败。");
                }

                if (string.IsNullOrWhiteSpace(subjectId) || subjectId == "0")
                {
                    return CreateFailureResult(
                        FrameworkErrorCode.AuthenticationCredentialUnavailable,
                        "Play Games 未返回可用的平台主体标识。");
                }

                string authorizationCode;
                try
                {
                    authorizationCode = await RequestServerSideAccessAsync();
                }
                catch (InvalidOperationException)
                {
                    return CreateFailureResult(
                        FrameworkErrorCode.SdkProviderNotConfigured,
                        "Play Games 缺少服务端访问所需的客户端配置。");
                }
                catch (Exception)
                {
                    return CreateProviderFailureResult("Play Games 服务端访问请求失败。");
                }

                if (!IsGenerationActive(generation))
                {
                    return CreateUnavailableResult();
                }

                if (string.IsNullOrWhiteSpace(authorizationCode))
                {
                    return CreateFailureResult(
                        FrameworkErrorCode.AuthenticationCredentialUnavailable,
                        "Play Games 未返回服务端授权码。");
                }

                return AuthenticationResult.Success(
                    ProviderId,
                    subjectId,
                    new[]
                    {
                        new AuthenticationCredential(
                            AuthenticationCredentialKind.ServerAuthorizationCode,
                            authorizationCode),
                    });
            }
            catch (Exception)
            {
                return CreateProviderFailureResult("Play Games 认证流程发生未分类失败。");
            }
            finally
            {
                InvalidateGeneration(generation);
                Volatile.Write(ref nativeAuthenticationInProgress, 0);
            }
        }

        private static UniTask<SignInStatus> StartSignInAsync(bool manuallyAuthenticate)
        {
            var completion = new UniTaskCompletionSource<SignInStatus>();
            try
            {
                if (manuallyAuthenticate)
                {
                    PlayGamesPlatform.Instance.ManuallyAuthenticate(status =>
                    {
                        completion.TrySetResult(status);
                    });
                }
                else
                {
                    PlayGamesPlatform.Instance.Authenticate(status =>
                    {
                        completion.TrySetResult(status);
                    });
                }
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }

            return completion.Task;
        }

        private static UniTask<string> RequestServerSideAccessAsync()
        {
            var completion = new UniTaskCompletionSource<string>();
            try
            {
                PlayGamesPlatform.Instance.RequestServerSideAccess(
                    false,
                    authorizationCode =>
                    {
                        completion.TrySetResult(authorizationCode);
                    });
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }

            return completion.Task;
        }

        private AuthenticationResult CreateSignInFailureResult(SignInStatus status)
        {
            return status == SignInStatus.Canceled
                ? CreateFailureResult(
                    FrameworkErrorCode.AuthenticationUserCancelled,
                    "用户取消了 Play Games 认证。")
                : CreateProviderFailureResult("Play Games 未完成认证。");
        }

        private AuthenticationResult CreateUnavailableResult()
        {
            return CreateFailureResult(
                FrameworkErrorCode.SdkCapabilityUnavailable,
                "Play Games 认证操作已取消或服务正在关闭。");
        }

        private AuthenticationResult CreateProviderFailureResult(string message)
        {
            return CreateFailureResult(FrameworkErrorCode.SdkProviderFailure, message);
        }

        private AuthenticationResult CreateFailureResult(
            FrameworkErrorCode code,
            string message)
        {
            return AuthenticationResult.Failed(ProviderId, CreateSdkFailure(code, message));
        }

        private bool IsGenerationActive(long generation)
        {
            return Interlocked.Read(ref activeGeneration) == generation;
        }

        private void InvalidateGeneration(long generation)
        {
            Interlocked.CompareExchange(ref activeGeneration, 0L, generation);
        }

        private void ValidateRequest(AuthenticationRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (request.ProviderId != ProviderId)
            {
                throw new ArgumentException("认证请求的 provider 标识不属于 Play Games。", nameof(request));
            }
        }
    }
}
