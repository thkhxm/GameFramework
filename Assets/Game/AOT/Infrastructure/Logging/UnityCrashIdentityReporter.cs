using System;
using System.Threading;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;
using UnityEngine.CrashReportHandler;

namespace TGF.Game.Logging
{
    /// <summary>
    /// 将同一 BuildIdentity 写入 Unity 原生崩溃报告元数据，不接触任何凭据。
    /// </summary>
    public static class UnityCrashIdentityReporter
    {
        private static readonly object sync = new object();
        private static IBuildIdentityProvider attachedProvider;
        private static ILogService currentLog;
        private static bool handlersAttached;
        private static SynchronizationContext unitySynchronizationContext;

        public static void Attach(IBuildIdentityProvider provider, ILogService logService)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            if (logService == null)
            {
                throw new ArgumentNullException(nameof(logService));
            }

            lock (sync)
            {
                if (attachedProvider != null)
                {
                    attachedProvider.Changed -= OnIdentityChanged;
                }

                attachedProvider = provider;
                currentLog = logService;
                unitySynchronizationContext = SynchronizationContext.Current
                    ?? unitySynchronizationContext;
                attachedProvider.Changed += OnIdentityChanged;
                Apply(attachedProvider.Current);
                if (!handlersAttached)
                {
                    AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                    Application.logMessageReceived += OnUnityLogMessage;
                    handlersAttached = true;
                }
            }
        }

        public static void Apply(BuildIdentity identity)
        {
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }

            CrashReportHandler.enableCaptureExceptions = true;
            Set("tgf.build", identity.Build);
            Set("tgf.appVersion", identity.AppVersion);
            Set("tgf.buildNumber", identity.BuildNumber);
            Set("tgf.unityVersion", identity.UnityVersion);
            Set("tgf.profileId", identity.ProfileId);
            Set("tgf.target", identity.Target);
            Set("tgf.sdkSelectionId", identity.SdkSelectionId);
            Set("tgf.sdkGraphSha256", identity.SdkGraphSha256);
            Set("tgf.resourceVersion", identity.ResourceVersion);
            Set("tgf.codeVersion", identity.CodeVersion);
            Set("tgf.configVersion", identity.ConfigVersion);
            Set("tgf.configContentSha256", identity.ConfigContentSha256);
            Set("tgf.protocolVersion", identity.ProtocolVersion.ToString());
            Set("tgf.sourceRevision", identity.SourceRevision);
            Set("tgf.manifestSha256", identity.ManifestSha256);
            Set("tgf.channel", identity.Channel);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs arguments)
        {
            var exception = arguments.ExceptionObject as Exception
                ?? new InvalidOperationException("运行时发生无法转换为 Exception 的未处理错误。");
            currentLog?.Error(exception, "Crash", "UnhandledException");
        }

        private static void OnIdentityChanged(BuildIdentity identity)
        {
            var context = unitySynchronizationContext;
            if (context == null || ReferenceEquals(context, SynchronizationContext.Current))
            {
                Apply(identity);
                return;
            }

            context.Post(state => Apply((BuildIdentity)state), identity);
        }

        private static void OnUnityLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception)
            {
                return;
            }

            currentLog?.Error(
                new InvalidOperationException(
                    string.IsNullOrWhiteSpace(condition) ? "Unity 未处理异常。" : condition),
                "Crash",
                "UnityUnhandledException");
        }

        private static void Set(string key, string value)
        {
            CrashReportHandler.SetUserMetadata(key, value ?? string.Empty);
        }
    }
}
