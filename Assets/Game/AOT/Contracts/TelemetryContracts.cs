using System;
using System.Collections.Generic;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 所有结构化日志和遥测共同携带的构建身份。
    /// </summary>
    public sealed class BuildIdentity
    {
        public BuildIdentity(
            string build,
            string resourceVersion,
            string codeVersion,
            string channel)
        {
            Build = build ?? string.Empty;
            AppVersion = build ?? string.Empty;
            BuildNumber = string.Empty;
            UnityVersion = string.Empty;
            ProfileId = string.Empty;
            Target = string.Empty;
            ResourceMode = "OfflinePlayMode";
            PrimaryResourceUrl = string.Empty;
            FallbackResourceUrl = string.Empty;
            ServerEnvironment = "Development";
            ServerEndpoint = string.Empty;
            LogLevel = "Trace";
            SdkSelectionId = "sdk-none";
            SdkGraphSha256 = string.Empty;
            PackagesManifestSha256 = string.Empty;
            PackagesLockSha256 = string.Empty;
            SdkCapabilityIds = Array.Empty<string>();
            SdkProviderIds = Array.Empty<string>();
            ResourceVersion = resourceVersion ?? string.Empty;
            CodeVersion = codeVersion ?? string.Empty;
            ConfigVersion = string.Empty;
            ConfigContentSha256 = string.Empty;
            ProtocolVersion = 0;
            SourceRevision = string.Empty;
            ManifestSha256 = string.Empty;
            Channel = channel ?? string.Empty;
        }

        public BuildIdentity(
            string build,
            string channel,
            BuildManifestDocument manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            Build = build ?? string.Empty;
            AppVersion = manifest.appVersion ?? string.Empty;
            BuildNumber = manifest.buildNumber ?? string.Empty;
            UnityVersion = manifest.unityVersion ?? string.Empty;
            ProfileId = manifest.profileId ?? string.Empty;
            Target = manifest.target ?? string.Empty;
            ResourceMode = manifest.resourceMode ?? string.Empty;
            PrimaryResourceUrl = manifest.primaryResourceUrl ?? string.Empty;
            FallbackResourceUrl = manifest.fallbackResourceUrl ?? string.Empty;
            ServerEnvironment = manifest.serverEnvironment ?? string.Empty;
            ServerEndpoint = manifest.serverEndpoint ?? string.Empty;
            LogLevel = manifest.logLevel ?? string.Empty;
            SdkSelectionId = manifest.sdkSelectionId ?? string.Empty;
            SdkGraphSha256 = manifest.sdkGraphSha256 ?? string.Empty;
            PackagesManifestSha256 = manifest.packagesManifestSha256 ?? string.Empty;
            PackagesLockSha256 = manifest.packagesLockSha256 ?? string.Empty;
            SdkCapabilityIds = CopyArray(manifest.sdkCapabilityIds);
            SdkProviderIds = CopyArray(manifest.sdkProviderIds);
            ResourceVersion = manifest.resourceVersion ?? string.Empty;
            CodeVersion = manifest.codeVersion ?? string.Empty;
            ConfigVersion = manifest.configVersion ?? string.Empty;
            ConfigContentSha256 = manifest.configContentSha256 ?? string.Empty;
            ProtocolVersion = manifest.protocolVersion;
            SourceRevision = manifest.sourceRevision ?? string.Empty;
            ManifestSha256 = manifest.manifestSha256 ?? string.Empty;
            Channel = channel ?? string.Empty;
        }

        private BuildIdentity(
            BuildIdentity source,
            string resourceVersion,
            string codeVersion,
            string configVersion,
            string configContentSha256)
        {
            Build = source.Build;
            AppVersion = source.AppVersion;
            BuildNumber = source.BuildNumber;
            UnityVersion = source.UnityVersion;
            ProfileId = source.ProfileId;
            Target = source.Target;
            ResourceMode = source.ResourceMode;
            PrimaryResourceUrl = source.PrimaryResourceUrl;
            FallbackResourceUrl = source.FallbackResourceUrl;
            ServerEnvironment = source.ServerEnvironment;
            ServerEndpoint = source.ServerEndpoint;
            LogLevel = source.LogLevel;
            SdkSelectionId = source.SdkSelectionId;
            SdkGraphSha256 = source.SdkGraphSha256;
            PackagesManifestSha256 = source.PackagesManifestSha256;
            PackagesLockSha256 = source.PackagesLockSha256;
            SdkCapabilityIds = CopyArray(source.SdkCapabilityIds);
            SdkProviderIds = CopyArray(source.SdkProviderIds);
            ResourceVersion = resourceVersion;
            CodeVersion = codeVersion;
            ConfigVersion = configVersion;
            ConfigContentSha256 = configContentSha256;
            ProtocolVersion = source.ProtocolVersion;
            SourceRevision = source.SourceRevision;
            ManifestSha256 = source.ManifestSha256;
            Channel = source.Channel;
        }

        public string Build { get; }

        public string AppVersion { get; }

        public string BuildNumber { get; }

        public string UnityVersion { get; }

        public string ProfileId { get; }

        public string Target { get; }

        public string ResourceMode { get; }

        public string PrimaryResourceUrl { get; }

        public string FallbackResourceUrl { get; }

        public string ServerEnvironment { get; }

        public string ServerEndpoint { get; }

        public string LogLevel { get; }

        public string SdkSelectionId { get; }

        public string SdkGraphSha256 { get; }

        public string PackagesManifestSha256 { get; }

        public string PackagesLockSha256 { get; }

        public IReadOnlyList<string> SdkCapabilityIds { get; }

        public IReadOnlyList<string> SdkProviderIds { get; }

        public string ResourceVersion { get; }

        public string CodeVersion { get; }

        public string ConfigVersion { get; }

        public string ConfigContentSha256 { get; }

        public int ProtocolVersion { get; }

        public string SourceRevision { get; }

        public string ManifestSha256 { get; }

        public string Channel { get; }

        public BuildIdentity WithVersions(
            string resourceVersion = null,
            string codeVersion = null,
            string configVersion = null,
            string configContentSha256 = null)
        {
            return new BuildIdentity(
                this,
                NormalizeUpdatedVersion(resourceVersion, ResourceVersion, nameof(resourceVersion)),
                NormalizeUpdatedVersion(codeVersion, CodeVersion, nameof(codeVersion)),
                NormalizeUpdatedVersion(configVersion, ConfigVersion, nameof(configVersion)),
                NormalizeUpdatedSha256(
                    configContentSha256,
                    ConfigContentSha256,
                    nameof(configContentSha256)));
        }

        private static string NormalizeUpdatedVersion(
            string value,
            string current,
            string parameterName)
        {
            if (value == null)
            {
                return current;
            }

            value = value.Trim();
            if (value.Length == 0 || value.Length > 128
                || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new ArgumentException("更新后的版本标识不合法。", parameterName);
            }

            return value;
        }

        private static string[] CopyArray(IReadOnlyList<string> values)
        {
            if (values == null || values.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[values.Count];
            for (var index = 0; index < values.Count; index++)
            {
                copy[index] = values[index] ?? string.Empty;
            }

            return copy;
        }

        private static string NormalizeUpdatedSha256(
            string value,
            string current,
            string parameterName)
        {
            if (value == null)
            {
                return current;
            }

            value = value.Trim();
            if (!IsLowerSha256(value))
            {
                throw new ArgumentException(
                    "更新后的配置内容哈希必须是 64 位小写 SHA-256。",
                    parameterName);
            }

            return value;
        }

        /// <summary>
        /// Contracts 层不能依赖 Foundation；在此保留最小、无分配的 SHA-256 格式校验。
        /// </summary>
        private static bool IsLowerSha256(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (!((character >= '0' && character <= '9')
                    || (character >= 'a' && character <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }
    }

    public interface IBuildIdentityProvider
    {
        BuildIdentity Current { get; }

        event Action<BuildIdentity> Changed;

        BuildIdentity UpdateVersions(
            string resourceVersion = null,
            string codeVersion = null,
            string configVersion = null,
            string configContentSha256 = null);
    }

    /// <summary>
    /// 资源、代码和配置切换共用的不可变快照提供器；读者不会观察到半更新状态。
    /// </summary>
    public sealed class AtomicBuildIdentityProvider : IBuildIdentityProvider
    {
        private BuildIdentity current;
        private readonly object sync = new object();
        private readonly Queue<BuildIdentity> pendingNotifications =
            new Queue<BuildIdentity>();
        private bool dispatchingNotifications;

        public AtomicBuildIdentityProvider(BuildIdentity initial)
        {
            current = initial ?? throw new ArgumentNullException(nameof(initial));
        }

        public BuildIdentity Current
        {
            get
            {
                lock (sync)
                {
                    return current;
                }
            }
        }

        public event Action<BuildIdentity> Changed;

        public BuildIdentity UpdateVersions(
            string resourceVersion = null,
            string codeVersion = null,
            string configVersion = null,
            string configContentSha256 = null)
        {
            BuildIdentity updated;
            lock (sync)
            {
                updated = current.WithVersions(
                    resourceVersion,
                    codeVersion,
                    configVersion,
                    configContentSha256);
                current = updated;
                pendingNotifications.Enqueue(updated);
                if (dispatchingNotifications)
                {
                    return updated;
                }

                dispatchingNotifications = true;
            }

            DispatchPendingNotifications();
            return updated;
        }

        private void DispatchPendingNotifications()
        {
            while (true)
            {
                BuildIdentity identity;
                Action<BuildIdentity> handlers;
                lock (sync)
                {
                    if (pendingNotifications.Count == 0)
                    {
                        dispatchingNotifications = false;
                        return;
                    }

                    identity = pendingNotifications.Dequeue();
                    handlers = Changed;
                }

                if (handlers == null)
                {
                    continue;
                }

                foreach (Action<BuildIdentity> handler in handlers.GetInvocationList())
                {
                    try
                    {
                        handler(identity);
                    }
                    catch
                    {
                        // 身份已经原子提交；观察者失败不得回滚或破坏后续通知顺序。
                    }
                }
            }
        }
    }

    public readonly struct TelemetryField
    {
        public TelemetryField(string name, string value, bool sensitive = false)
        {
            Name = name ?? string.Empty;
            Value = value ?? string.Empty;
            Sensitive = sensitive;
        }

        public string Name { get; }

        public string Value { get; }

        public bool Sensitive { get; }
    }

    public sealed class TelemetryEvent
    {
        private readonly TelemetryField[] fields;

        public TelemetryEvent(string category, string operation, string correlationId, TelemetryField[] fields)
        {
            Category = category ?? string.Empty;
            Operation = operation ?? string.Empty;
            CorrelationId = correlationId ?? string.Empty;
            this.fields = fields == null ? Array.Empty<TelemetryField>() : (TelemetryField[])fields.Clone();
        }

        public string Category { get; }

        public string Operation { get; }

        public string CorrelationId { get; }

        public TelemetryField[] CopyFields() => (TelemetryField[])fields.Clone();
    }
}
