using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using AOT;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;
using UnityEngine.Scripting;

namespace TGF.Game.SDK.Authentication.Apple
{
    /// <summary>
    /// 仅 iOS 使用的 Sign in with Apple adapter。它只产生后端验签凭据，不创建游戏会话。
    /// </summary>
    internal sealed class AppleAuthenticationAdapter :
        SdkLifecycleService,
        IAuthenticationProviderAdapter
    {
        private const string ProviderValue = "apple";
        private const int CancellationGraceMilliseconds = 5000;

        private static readonly object GlobalSyncRoot = new object();
        private static readonly Dictionary<string, AppleAuthorizationTransaction>
            TransactionsByRequestId = new Dictionary<string, AppleAuthorizationTransaction>(
                StringComparer.Ordinal);
        private static readonly AppleNativeBridge.NativeCompletion NativeCompletionDelegate =
            OnNativeCompletion;

        private readonly AppleAuthenticationOptions options;

        public AppleAuthenticationAdapter(AppleAuthenticationOptions options)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public SdkProviderId ProviderId { get; } = new SdkProviderId(ProviderValue);

        public async UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (request.ProviderId != ProviderId)
            {
                throw new ArgumentException("Apple adapter 只能处理 apple provider 请求。", nameof(request));
            }

            if (string.IsNullOrEmpty(request.Nonce) || string.IsNullOrEmpty(request.State))
            {
                throw new ArgumentException(
                    "Apple 认证必须提供由后端签发的一次性 nonce 与 state。",
                    nameof(request));
            }

            using (var operation = BeginOperation("AppleAuthentication.Authenticate", token))
            {
                var transaction = new AppleAuthorizationTransaction(
                    this,
                    Guid.NewGuid().ToString("N"),
                    request.State);
                if (!TryRegisterTransaction(transaction))
                {
                    throw CreateSdkOperationException(
                        "AppleAuthentication.Authenticate",
                        FrameworkErrorCode.SdkOperationInProgress,
                        "已有 Apple 授权流程尚未达到终态，拒绝并发打开系统授权界面。");
                }

                var retainUntilNativeTerminal = false;
                try
                {
                    var requestJson = AppleAuthenticationProtocol.CreateRequestPayload(
                        transaction.RequestId,
                        request.Nonce,
                        request.State,
                        options.RequestEmail,
                        options.RequestFullName);

                    using (operation.Token.Register(
                        () => RequestNativeCancellation(transaction)))
                    {
                        operation.Token.ThrowIfCancellationRequested();
                        retainUntilNativeTerminal = true;
                        var startResult = AppleNativeBridge.Begin(
                            requestJson,
                            NativeCompletionDelegate);
                        if (startResult != AppleNativeBridge.StartResult.Started)
                        {
                            retainUntilNativeTerminal = false;
                            RetireTransaction(transaction, null);
                            return CreateStartFailure(startResult);
                        }

                        if (transaction.Gate.MarkNativeStarted())
                        {
                            RequestNativeCancellation(transaction);
                        }

                        var response = await transaction.Completion.Task
                            .AttachExternalCancellation(operation.Token);
                        operation.Token.ThrowIfCancellationRequested();
                        return MapResponse(transaction, response);
                    }
                }
                catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
                {
                    RequestNativeCancellation(transaction);
                    if (token.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(token);
                    }

                    throw;
                }
                finally
                {
                    if (!retainUntilNativeTerminal)
                    {
                        RetireTransaction(transaction, null);
                    }
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!AppleNativeBridge.IsSupported())
            {
                throw new FrameworkOperationException(
                    "AppleAuthentication.Initialize",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Platform,
                        FrameworkErrorCode.PlatformOperationUnsupported,
                        "当前 iOS 版本不支持 Sign in with Apple。"));
            }

            return UniTask.CompletedTask;
        }

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            var transaction = GetOwnedActiveTransaction(this);
            if (transaction != null)
            {
                RequestNativeCancellation(transaction);
            }

            return UniTask.CompletedTask;
        }

        protected override async UniTask ShutdownCoreAsync(CancellationToken token)
        {
            var transaction = GetOwnedActiveTransaction(this);
            if (transaction == null)
            {
                return;
            }

            RequestNativeCancellation(transaction);
            try
            {
                await transaction.Completion.Task;
            }
            catch
            {
                // 关闭仍继续；桥接结果只影响已取消或关闭的旧请求，不得转成成功。
            }
        }

        private AuthenticationResult CreateStartFailure(AppleNativeBridge.StartResult startResult)
        {
            switch (startResult)
            {
                case AppleNativeBridge.StartResult.Unsupported:
                    return Failed(
                        FrameworkErrorCode.SdkCapabilityUnavailable,
                        "当前设备不支持 Apple 认证能力。");
                case AppleNativeBridge.StartResult.Busy:
                    return Failed(
                        FrameworkErrorCode.SdkOperationInProgress,
                        "Apple 原生授权界面正在处理另一个请求。");
                case AppleNativeBridge.StartResult.InvalidArgument:
                case AppleNativeBridge.StartResult.InvalidRequest:
                    return Failed(
                        FrameworkErrorCode.SdkProviderFailure,
                        "Apple 原生桥拒绝了认证请求。");
                default:
                    return Failed(
                        FrameworkErrorCode.SdkProviderFailure,
                        "Apple 原生认证桥不可用或启动失败。");
            }
        }

        private AuthenticationResult MapResponse(
            AppleAuthorizationTransaction transaction,
            AppleNativeResponse response)
        {
            if (response == null || !string.Equals(
                    response.RequestId,
                    transaction.RequestId,
                    StringComparison.Ordinal))
            {
                return Failed(
                    FrameworkErrorCode.SdkProviderFailure,
                    "Apple 原生桥返回了不匹配的认证结果。");
            }

            switch (response.Status)
            {
                case AppleNativeResponseStatus.Succeeded:
                    if (!string.Equals(
                            response.State,
                            transaction.ExpectedState,
                            StringComparison.Ordinal))
                    {
                        return Failed(
                            FrameworkErrorCode.SdkProviderFailure,
                            "Apple 认证结果的 state 校验失败。");
                    }

                    try
                    {
                        return AuthenticationResult.Success(
                            ProviderId,
                            response.SubjectId,
                            new[]
                            {
                                new AuthenticationCredential(
                                    AuthenticationCredentialKind.IdentityToken,
                                    response.IdentityToken),
                                new AuthenticationCredential(
                                    AuthenticationCredentialKind.AuthorizationCode,
                                    response.AuthorizationCode),
                            });
                    }
                    catch (ArgumentException)
                    {
                        return Failed(
                            FrameworkErrorCode.AuthenticationCredentialUnavailable,
                            "Apple 认证结果缺少可供后端验签的凭据。");
                    }
                case AppleNativeResponseStatus.Cancelled:
                    return Failed(
                        FrameworkErrorCode.AuthenticationUserCancelled,
                        "用户取消了 Apple 认证。");
                case AppleNativeResponseStatus.Failed:
                    return MapNativeFailure(response.FailureCode);
                default:
                    return Failed(
                        FrameworkErrorCode.SdkProviderFailure,
                        "Apple 原生桥返回了无效认证结果。");
            }
        }

        private AuthenticationResult MapNativeFailure(AppleNativeFailureCode failureCode)
        {
            switch (failureCode)
            {
                case AppleNativeFailureCode.Unsupported:
                case AppleNativeFailureCode.NotInteractive:
                    return Failed(
                        FrameworkErrorCode.SdkCapabilityUnavailable,
                        "Apple 认证当前不可交互或设备不支持。");
                case AppleNativeFailureCode.NotHandled:
                    return Failed(
                        FrameworkErrorCode.AuthenticationDenied,
                        "Apple 认证请求未获允许。");
                case AppleNativeFailureCode.CredentialUnavailable:
                case AppleNativeFailureCode.InvalidResponse:
                    return Failed(
                        FrameworkErrorCode.AuthenticationCredentialUnavailable,
                        "Apple 认证未返回可供后端验签的凭据。");
                case AppleNativeFailureCode.Busy:
                    return Failed(
                        FrameworkErrorCode.SdkOperationInProgress,
                        "Apple 原生授权界面正在处理另一个请求。");
                default:
                    return Failed(
                        FrameworkErrorCode.SdkProviderFailure,
                        "Apple 认证失败。"
                    );
            }
        }

        private AuthenticationResult Failed(FrameworkErrorCode code, string message)
        {
            return AuthenticationResult.Failed(
                ProviderId,
                CreateSdkFailure(code, message));
        }

        private static bool TryRegisterTransaction(AppleAuthorizationTransaction transaction)
        {
            lock (GlobalSyncRoot)
            {
                if (TransactionsByRequestId.Count != 0)
                {
                    return false;
                }

                TransactionsByRequestId.Add(transaction.RequestId, transaction);
                return true;
            }
        }

        private static AppleAuthorizationTransaction GetOwnedActiveTransaction(
            AppleAuthenticationAdapter owner)
        {
            lock (GlobalSyncRoot)
            {
                foreach (var transaction in TransactionsByRequestId.Values)
                {
                    return ReferenceEquals(transaction.Owner, owner) ? transaction : null;
                }

                return null;
            }
        }

        private static void RequestNativeCancellation(AppleAuthorizationTransaction transaction)
        {
            if (transaction == null)
            {
                return;
            }

            var scheduleRetirement = transaction.Gate.RequestCancellation(out var cancelNative);
            if (cancelNative)
            {
                AppleNativeBridge.Cancel(transaction.RequestId);
            }

            if (scheduleRetirement)
            {
                RetireCancelledTransactionAfterGraceAsync(transaction).Forget();
            }
        }

        private static async UniTask RetireCancelledTransactionAfterGraceAsync(
            AppleAuthorizationTransaction transaction)
        {
            await UniTask.Delay(
                TimeSpan.FromMilliseconds(CancellationGraceMilliseconds),
                DelayType.Realtime,
                PlayerLoopTiming.Update,
                CancellationToken.None);
            RetireTransaction(transaction, AppleNativeResponse.Cancelled(transaction.RequestId));
        }

        private static void RetireTransaction(
            AppleAuthorizationTransaction transaction,
            AppleNativeResponse terminalResponse)
        {
            if (transaction == null || !transaction.Gate.TryComplete())
            {
                return;
            }

            lock (GlobalSyncRoot)
            {
                TransactionsByRequestId.Remove(transaction.RequestId);
            }

            if (terminalResponse != null)
            {
                transaction.Completion.TrySetResult(terminalResponse);
            }
        }

        [Preserve]
        [MonoPInvokeCallback(typeof(AppleNativeBridge.NativeCompletion))]
        private static void OnNativeCompletion(IntPtr utf8Json, int utf8Length)
        {
            try
            {
                if (utf8Json == IntPtr.Zero
                    || utf8Length <= 0
                    || utf8Length > AppleAuthenticationProtocol.MaximumResponsePayloadBytes)
                {
                    return;
                }

                var payload = new byte[utf8Length];
                Marshal.Copy(utf8Json, payload, 0, utf8Length);
                if (!AppleAuthenticationProtocol.TryParseNativeResponse(payload, out var response))
                {
                    return;
                }

                AppleAuthorizationTransaction transaction;
                lock (GlobalSyncRoot)
                {
                    if (!TransactionsByRequestId.TryGetValue(response.RequestId, out transaction))
                    {
                        return;
                    }
                }

                // 先退出原生 delegate 栈，再让 managed 业务观察到终态。
                UniTask.Post(() => RetireTransaction(transaction, response));
            }
            finally
            {
                AppleNativeBridge.Free(utf8Json);
            }
        }

        private sealed class AppleAuthorizationTransaction
        {
            public AppleAuthorizationTransaction(
                AppleAuthenticationAdapter owner,
                string requestId,
                string expectedState)
            {
                Owner = owner;
                RequestId = requestId;
                ExpectedState = expectedState;
                Completion = new UniTaskCompletionSource<AppleNativeResponse>();
                Gate = new AppleAuthorizationTransactionGate();
            }

            public AppleAuthenticationAdapter Owner { get; }

            public string RequestId { get; }

            public string ExpectedState { get; }

            public UniTaskCompletionSource<AppleNativeResponse> Completion { get; }

            public AppleAuthorizationTransactionGate Gate { get; }
        }
    }
}
