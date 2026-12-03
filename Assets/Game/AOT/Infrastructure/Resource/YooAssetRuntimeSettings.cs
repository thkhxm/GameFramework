using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TGF.Game.Contracts;
using UnityEngine;

namespace TGF.Game.Resource
{
    public enum ResourceRuntimeMode
    {
        EditorSimulate = 0,
        Offline = 1,
        Host = 2,
        Web = 3,
    }

    /// <summary>
    /// Editor 程序集通过此窄桥提供模拟构建目录，运行时程序集不反向引用编辑器 API。
    /// </summary>
    public static class YooAssetEditorRuntimeBridge
    {
        public static Func<ResourcePackageId, string> PackageRootResolver { get; set; }
    }

    public sealed class YooAssetRuntimeSettings
    {
        internal YooAssetRuntimeSettings(
            ResourceRuntimeMode mode,
            PackageVersionLedger versionLedger,
            string primaryRemoteBaseUrl = "",
            string fallbackRemoteBaseUrl = "",
            Func<ResourcePackageId, string> editorPackageRootResolver = null,
            int downloadConcurrency = 8,
            int downloadRetryCount = 2,
            string builtInResourceVersion = "")
        {
            if (downloadConcurrency <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(downloadConcurrency));
            }

            if (downloadRetryCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(downloadRetryCount));
            }

            Mode = mode;
            VersionLedger = versionLedger ?? throw new ArgumentNullException(nameof(versionLedger));
            PrimaryRemoteBaseUrl = NormalizeRemoteUrl(primaryRemoteBaseUrl);
            FallbackRemoteBaseUrl = NormalizeRemoteUrl(fallbackRemoteBaseUrl);
            EditorPackageRootResolver = editorPackageRootResolver;
            DownloadConcurrency = downloadConcurrency;
            DownloadRetryCount = downloadRetryCount;
            BuiltInResourceVersion = ResourcePackageVersionContract.NormalizeOptional(
                builtInResourceVersion,
                nameof(builtInResourceVersion));

            if (mode == ResourceRuntimeMode.EditorSimulate && editorPackageRootResolver == null)
            {
                throw new ArgumentException("EditorSimulate 模式必须提供模拟包目录解析器。");
            }

            if ((mode == ResourceRuntimeMode.Host || mode == ResourceRuntimeMode.Web)
                && string.IsNullOrWhiteSpace(PrimaryRemoteBaseUrl))
            {
                throw new ArgumentException("Host/Web 模式必须配置主远端地址。");
            }

            if (mode != ResourceRuntimeMode.EditorSimulate
                && string.IsNullOrWhiteSpace(BuiltInResourceVersion))
            {
                throw new ArgumentException(
                    "非 EditorSimulate 模式必须绑定 BuildManifest.resourceVersion。",
                    nameof(builtInResourceVersion));
            }
        }

        public ResourceRuntimeMode Mode { get; }

        internal PackageVersionLedger VersionLedger { get; }

        public string PrimaryRemoteBaseUrl { get; }

        public string FallbackRemoteBaseUrl { get; }

        public Func<ResourcePackageId, string> EditorPackageRootResolver { get; }

        public int DownloadConcurrency { get; }

        public int DownloadRetryCount { get; }

        /// <summary>
        /// Player 构建时写入 BuildManifest.resourceVersion 的内置六包清单版本。
        /// </summary>
        public string BuiltInResourceVersion { get; }

        public static YooAssetRuntimeSettings CreateDefault(BuildIdentity identity)
        {
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }

            var stateRoot = GetCommandLineOption("-stage3StateRoot");
            if (string.IsNullOrWhiteSpace(stateRoot))
            {
                stateRoot = Path.Combine(Application.persistentDataPath, "TGF");
            }

            var ledgerPath = Path.Combine(
                stateRoot,
                "ResourceVersions",
                "package-versions.json");
            var ledger = new PackageVersionLedger(ledgerPath);

#if UNITY_EDITOR
            var resolver = YooAssetEditorRuntimeBridge.PackageRootResolver;
            if (resolver == null)
            {
                throw new InvalidOperationException("阶段三 Editor 模拟包目录解析器尚未安装。");
            }

            return new YooAssetRuntimeSettings(
                ResourceRuntimeMode.EditorSimulate,
                ledger,
                editorPackageRootResolver: resolver);
#else
            var remoteRoot = GetCommandLineOption("-stage3RemoteRoot");
            if (string.IsNullOrWhiteSpace(remoteRoot))
            {
                remoteRoot = identity.PrimaryResourceUrl;
            }

            var fallbackRoot = GetCommandLineOption("-stage3FallbackRemoteRoot");
            if (string.IsNullOrWhiteSpace(fallbackRoot))
            {
                fallbackRoot = identity.FallbackResourceUrl;
            }

            switch (identity.ResourceMode)
            {
                case "OfflinePlayMode":
                    return new YooAssetRuntimeSettings(
                        ResourceRuntimeMode.Offline,
                        ledger,
                        builtInResourceVersion: identity.ResourceVersion);
                case "HostPlayMode":
                    return new YooAssetRuntimeSettings(
                        ResourceRuntimeMode.Host,
                        ledger,
                        remoteRoot,
                        fallbackRoot,
                        builtInResourceVersion: identity.ResourceVersion);
                case "WebPlayMode":
                    if (string.IsNullOrWhiteSpace(remoteRoot))
                    {
                        remoteRoot = ResolveWebRemoteRoot(Application.absoluteURL);
                    }

                    return new YooAssetRuntimeSettings(
                        ResourceRuntimeMode.Web,
                        ledger,
                        remoteRoot,
                        fallbackRoot,
                        builtInResourceVersion: identity.ResourceVersion);
                default:
                    throw new InvalidOperationException(
                        $"未知 BuildManifest 资源模式：{identity.ResourceMode}。");
            }
#endif
        }

        public string GetPrimaryPackageUrl(ResourcePackageId id)
        {
            return CombineUrl(PrimaryRemoteBaseUrl, ResourcePackageCatalog.GetPackageName(id));
        }

        public string GetFallbackPackageUrl(ResourcePackageId id)
        {
            var fallback = string.IsNullOrWhiteSpace(FallbackRemoteBaseUrl)
                ? PrimaryRemoteBaseUrl
                : FallbackRemoteBaseUrl;
            return CombineUrl(fallback, ResourcePackageCatalog.GetPackageName(id));
        }

        /// <summary>
        /// 校验离线文件系统请求到的版本确实属于当前 Player 构建，避免误激活其他构建的清单。
        /// </summary>
        public string ValidateRequestedBuiltInVersion(string requestedVersion)
        {
            string normalized;
            try
            {
                normalized = ResourcePackageVersionContract.RequireSafe(
                    requestedVersion,
                    nameof(requestedVersion));
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    "YooAsset 未返回安全有效的内置清单版本。",
                    exception);
            }

            if (!string.Equals(
                    normalized,
                    BuiltInResourceVersion,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"内置清单版本 {normalized} 与 BuildManifest.resourceVersion "
                    + $"{BuiltInResourceVersion} 不一致。");
            }

            return normalized;
        }

        /// <summary>
        /// 依次返回当前、上一稳定和当前 Player 内置版本，且自动去重。
        /// </summary>
        public IReadOnlyList<string> GetFallbackManifestCandidates(ResourcePackageId id)
        {
            var record = VersionLedger.Get(id);
            var candidates = new List<string>(3);
            AddUniqueVersion(candidates, record.currentVersion);
            AddUniqueVersion(candidates, record.previousStableVersion);
            AddUniqueVersion(candidates, BuiltInResourceVersion);
            return candidates;
        }

        /// <summary>
        /// 只有六个包都已确定可用版本时才允许一次性推进账本。
        /// </summary>
        internal void CommitCompletePackageVersions(
            IReadOnlyDictionary<ResourcePackageId, string> versions)
        {
            VersionLedger.CommitAtomic(NormalizeCompletePackageVersions(versions));
        }

        /// <summary>
        /// Offline 只能使用当前内置六包。Host/Web 挂载内置清单时保留上次提交的完整组合。
        /// </summary>
        internal void CommitBuiltInBaselinePackageVersions(
            IReadOnlyDictionary<ResourcePackageId, string> versions)
        {
            var complete = NormalizeCompletePackageVersions(versions);
            if (Mode == ResourceRuntimeMode.Offline)
            {
                VersionLedger.ReplaceAuthoritative(complete);
            }
        }

        internal IEnumerable<IReadOnlyList<PackageUpdateRequest>> GetStartupFallbackGroups()
        {
            var records = VersionLedger.Snapshot();
            var ids = ResourcePackageCatalog.OrderedIds;
            if (records.All(record => !string.IsNullOrEmpty(record.currentVersion)))
            {
                yield return records.Select((record, index) =>
                    new PackageUpdateRequest(ids[index], record.currentVersion)).ToArray();
            }

            if (records.All(record => !string.IsNullOrEmpty(record.previousGroupVersion)))
            {
                yield return records.Select((record, index) =>
                    new PackageUpdateRequest(ids[index], record.previousGroupVersion)).ToArray();
            }
            else
            {
                // 旧账本未保留整组快照，只接受六包历史一致的完整发布。
                var version = records[0].previousStableVersion;
                if (!string.IsNullOrEmpty(version) && records.All(record =>
                        string.IsNullOrEmpty(record.previousGroupVersion) && record.previousStableVersion == version))
                {
                    yield return ids.Select(id => new PackageUpdateRequest(id, version)).ToArray();
                }
            }
        }

        private static Dictionary<ResourcePackageId, string> NormalizeCompletePackageVersions(
            IReadOnlyDictionary<ResourcePackageId, string> versions)
        {
            if (versions == null)
            {
                throw new ArgumentNullException(nameof(versions));
            }

            if (versions.Count != ResourcePackageCatalog.OrderedIds.Count)
            {
                throw new ArgumentException("版本组合必须完整包含六个资源包。", nameof(versions));
            }

            var complete = new Dictionary<ResourcePackageId, string>(versions.Count);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                if (!versions.TryGetValue(id, out var version)
                    || string.IsNullOrWhiteSpace(version))
                {
                    throw new ArgumentException(
                        $"版本组合缺少资源包 {ResourcePackageCatalog.GetPackageName(id)}。",
                        nameof(versions));
                }

                complete.Add(
                    id,
                    ResourcePackageVersionContract.RequireSafe(version, nameof(version)));
            }

            return complete;
        }

        private static string NormalizeRemoteUrl(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().TrimEnd('/');
        }

        private static void AddUniqueVersion(ICollection<string> versions, string version)
        {
            version = ResourcePackageVersionContract.NormalizeOptional(
                version,
                nameof(version));
            if (version.Length == 0)
            {
                return;
            }

            foreach (var existing in versions)
            {
                if (string.Equals(existing, version, StringComparison.Ordinal))
                {
                    return;
                }
            }

            versions.Add(version);
        }

        private static string CombineUrl(string root, string segment)
        {
            return string.IsNullOrWhiteSpace(root) ? string.Empty : $"{root}/{segment}";
        }

        private static string GetCommandLineOption(string name)
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return string.Empty;
        }

        private static string ResolveWebRemoteRoot(string absoluteUrl)
        {
            if (!Uri.TryCreate(absoluteUrl, UriKind.Absolute, out var pageUri)
                || (pageUri.Scheme != Uri.UriSchemeHttp
                    && pageUri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(
                    "WebPlayMode 未配置远端地址，且 Application.absoluteURL 不是有效 http/https 页面地址。");
            }

            return new Uri(pageUri, ".").AbsoluteUri.TrimEnd('/');
        }
    }
}
