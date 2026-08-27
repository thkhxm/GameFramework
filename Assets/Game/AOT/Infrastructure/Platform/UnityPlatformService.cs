using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Platform
{
    /// <summary>
    /// 无渠道 SDK 时的 Unity 本地平台适配器，不伪造支付或第三方认证成功。
    /// </summary>
    public sealed class UnityPlatformService : IPlatformService
    {
        private readonly ILogService log;
        private string localUserId = string.Empty;
        private string sessionId = string.Empty;

        public UnityPlatformService(ILogService log, string channel)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            Channel = string.IsNullOrWhiteSpace(channel) ? "default" : channel;
            Platform = MapPlatform(Application.platform);
        }

        public RuntimePlatformId Platform { get; }

        public string Channel { get; }

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!IsInitialized)
            {
                localUserId = $"local-{Guid.NewGuid():N}";
                sessionId = Guid.NewGuid().ToString("N");
                IsInitialized = true;
                log.Information(
                    "Platform",
                    "Initialize",
                    $"本地平台适配器已初始化，platform={Platform}，channel={Channel}。");
            }

            return UniTask.CompletedTask;
        }

        public UniTask<LoginResult> LoginAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Platform.Login");
            return UniTask.FromResult(new LoginResult(true, localUserId, sessionId, null));
        }

        public UniTask<PaymentResult> PayAsync(PaymentRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Platform.Pay");
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var failure = new FrameworkFailure(
                FrameworkErrorCategory.Platform,
                FrameworkErrorCode.PlatformOperationUnsupported,
                $"渠道 {Channel} 未配置支付适配器。" );
            return UniTask.FromResult(new PaymentResult(false, string.Empty, failure));
        }

        public void ReportEvent(AnalyticsEvent analyticsEvent)
        {
            EnsureInitialized("Platform.ReportEvent");
            if (analyticsEvent == null)
            {
                throw new ArgumentNullException(nameof(analyticsEvent));
            }

            log.Information(
                "PlatformEvent",
                analyticsEvent.Name,
                "事件已由本地平台适配器接收。",
                analyticsEvent.CorrelationId);
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            localUserId = string.Empty;
            sessionId = string.Empty;
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "平台服务尚未初始化。"));
            }
        }

        private static RuntimePlatformId MapPlatform(RuntimePlatform platform)
        {
            switch (platform)
            {
                case RuntimePlatform.WindowsPlayer:
                    return RuntimePlatformId.Windows;
                case RuntimePlatform.OSXPlayer:
                    return RuntimePlatformId.MacOS;
                case RuntimePlatform.LinuxPlayer:
                    return RuntimePlatformId.Linux;
                case RuntimePlatform.Android:
                    return RuntimePlatformId.Android;
                case RuntimePlatform.IPhonePlayer:
                    return RuntimePlatformId.IOS;
                case RuntimePlatform.WebGLPlayer:
                    return RuntimePlatformId.WebGL;
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.LinuxEditor:
                    return RuntimePlatformId.Editor;
                default:
                    return RuntimePlatformId.Unknown;
            }
        }
    }
}
