using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 只读确认资源服务已经原子激活目标包版本，配置刷新不得绕过此门禁。
    /// </summary>
    public interface IConfigPackageActivationVerifier
    {
        string GetActivePackageVersion(ResourcePackageId packageId);
    }

    /// <summary>
    /// 远端 ConfigPackage 刷新的外部期望；版本和内容摘要均由调用方的受控发布证据提供。
    /// </summary>
    public sealed class RemoteConfigPackageExpectation
    {
        public RemoteConfigPackageExpectation(
            string packageVersion,
            string dataVersion,
            string contentSha256)
        {
            if (string.IsNullOrWhiteSpace(dataVersion))
            {
                throw new ArgumentException("远端配置数据版本不能为空。", nameof(dataVersion));
            }

            if (!Sha256Utility.IsValidHex(contentSha256))
            {
                throw new ArgumentException(
                    "远端配置内容哈希必须是 64 位小写 SHA-256。",
                    nameof(contentSha256));
            }

            PackageVersion = ResourcePackageVersionContract.RequireSafe(
                packageVersion,
                nameof(packageVersion));
            DataVersion = dataVersion.Trim();
            ContentSha256 = contentSha256.Trim();
        }

        public string PackageVersion { get; }

        public string DataVersion { get; }

        public string ContentSha256 { get; }

    }

    /// <summary>
    /// 已激活远端配置的只读结果；调用方可将其写入验收与身份记录。
    /// </summary>
    public sealed class RemoteConfigPackageRefreshResult
    {
        public RemoteConfigPackageRefreshResult(
            string packageVersion,
            string dataVersion,
            string contentSha256,
            string minimumClientVersion)
        {
            PackageVersion = packageVersion ?? string.Empty;
            DataVersion = dataVersion ?? string.Empty;
            ContentSha256 = contentSha256 ?? string.Empty;
            MinimumClientVersion = minimumClientVersion ?? string.Empty;
        }

        public string PackageVersion { get; }

        public string DataVersion { get; }

        public string ContentSha256 { get; }

        public string MinimumClientVersion { get; }
    }

    /// <summary>
    /// 从 ConfigPackage 完整校验并原子发布 Luban 二进制表。
    /// </summary>
    public sealed class YooAssetConfigService : IConfigService
    {
        public const string ManifestAssetIdValue = "config:ConfigPackageManifest";
        public const string MetadataFileName = "game_tbconfigpackagemetadata.bytes";
        public const string ItemFileName = "game_tbitemconfig.bytes";
        public const string StarterLoadoutFileName = "game_tbstarterloadout.bytes";

        private static readonly IReadOnlyDictionary<string, ConfigId> RequiredFiles =
            new ReadOnlyDictionary<string, ConfigId>(
                new Dictionary<string, ConfigId>(StringComparer.Ordinal)
                {
                    [MetadataFileName] = new ConfigId("game_tbconfigpackagemetadata"),
                    [ItemFileName] = new ConfigId("game_tbitemconfig"),
                    [StarterLoadoutFileName] = new ConfigId("game_tbstarterloadout"),
                });

        private static readonly IReadOnlyDictionary<ConfigId, ConfigSnapshot> EmptySnapshots =
            new ReadOnlyDictionary<ConfigId, ConfigSnapshot>(
                new Dictionary<ConfigId, ConfigSnapshot>());

        private readonly object lifecycleGate = new object();
        private readonly IResourceService resources;
        private readonly string expectedDataVersion;
        private readonly string expectedConfigContentSha256;
        private readonly string clientVersion;
        private readonly IBuildIdentityProvider identityProvider;
        private IReadOnlyDictionary<ConfigId, ConfigSnapshot> snapshots = EmptySnapshots;
        private string dataVersion = string.Empty;
        private string contentSha256 = string.Empty;
        private LifecycleState state;

        public YooAssetConfigService(
            IResourceService resources,
            string expectedDataVersion,
            string expectedConfigContentSha256)
            : this(
                resources,
                expectedDataVersion,
                expectedConfigContentSha256,
                "999.999.999",
                null)
        {
        }

        public YooAssetConfigService(
            IResourceService resources,
            BuildIdentity identity,
            IBuildIdentityProvider identityProvider)
            : this(
                resources,
                RequireIdentity(identity).ConfigVersion,
                identity.ConfigContentSha256,
                identity.AppVersion,
                identityProvider)
        {
        }

        private YooAssetConfigService(
            IResourceService resources,
            string expectedDataVersion,
            string expectedConfigContentSha256,
            string clientVersion,
            IBuildIdentityProvider identityProvider)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            if (string.IsNullOrWhiteSpace(expectedDataVersion))
            {
                throw new ArgumentException("期望配置数据版本不能为空。", nameof(expectedDataVersion));
            }

            if (!Sha256Utility.IsValidHex(expectedConfigContentSha256))
            {
                throw new ArgumentException(
                    "期望配置内容哈希必须是 64 位小写 SHA-256。",
                    nameof(expectedConfigContentSha256));
            }

            this.expectedDataVersion = expectedDataVersion;
            this.expectedConfigContentSha256 = expectedConfigContentSha256;
            if (string.IsNullOrWhiteSpace(clientVersion))
            {
                throw new ArgumentException("客户端版本不能为空。", nameof(clientVersion));
            }

            this.clientVersion = clientVersion.Trim();
            this.identityProvider = identityProvider;
        }

        public string DataVersion
        {
            get
            {
                lock (lifecycleGate)
                {
                    return state == LifecycleState.Initialized ? dataVersion : string.Empty;
                }
            }
        }

        public bool IsInitialized
        {
            get
            {
                lock (lifecycleGate)
                {
                    return state == LifecycleState.Initialized;
                }
            }
        }

        public string ContentSha256
        {
            get
            {
                lock (lifecycleGate)
                {
                    return state == LifecycleState.Initialized ? contentSha256 : string.Empty;
                }
            }
        }

        /// <summary>
        /// 配置与普通资源事务协调器使用的身份提供器；配置服务本身绝不单独发布远端身份。
        /// </summary>
        internal IBuildIdentityProvider IdentityProvider => identityProvider;

        /// <summary>
        /// 事务协调器用于核验配置服务与资源服务确实属于同一运行时组合。
        /// </summary>
        internal IResourceService ResourceService => resources;

        /// <summary>
        /// 事务开始时捕获已经发布的配置快照。该令牌没有公共构造入口，不能被业务代码伪造为降级依据。
        /// </summary>
        internal ConfigTransactionBaseline CaptureTransactionBaseline()
        {
            lock (lifecycleGate)
            {
                if (state != LifecycleState.Initialized)
                {
                    throw LifecycleFailure(
                        "Config.Transaction",
                        FrameworkErrorCode.NotInitialized,
                        "ConfigPackage 尚未完成初始化，不能建立远端更新事务。");
                }

                return new ConfigTransactionBaseline(
                    snapshots,
                    dataVersion,
                    contentSha256);
            }
        }

        /// <summary>
        /// 仅由同程序集协调器在资源组合已恢复到事务起点后调用。
        /// </summary>
        internal void RestoreTransactionBaseline(ConfigTransactionBaseline baseline)
        {
            if (baseline == null)
            {
                throw new ArgumentNullException(nameof(baseline));
            }

            lock (lifecycleGate)
            {
                if (state != LifecycleState.Initialized)
                {
                    throw LifecycleFailure(
                        "Config.Transaction",
                        FrameworkErrorCode.StateTransitionRejected,
                        "配置服务状态变化，拒绝恢复远端更新事务基线。");
                }

                snapshots = baseline.Snapshots;
                dataVersion = baseline.DataVersion;
                contentSha256 = baseline.ContentSha256;
            }
        }

        public async UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (lifecycleGate)
            {
                if (state != LifecycleState.Stopped)
                {
                    throw LifecycleFailure(
                        "Config.Initialize",
                        FrameworkErrorCode.AlreadyInitialized,
                        state == LifecycleState.Initialized
                            ? "YooAsset 配置服务已初始化。"
                            : "YooAsset 配置服务正在执行生命周期操作。");
                }

                state = LifecycleState.Initializing;
            }

            try
            {
                if (!resources.IsInitialized)
                {
                    throw new InvalidOperationException("资源服务必须先于配置服务完成初始化。");
                }

                LoadedConfigPackage package = await LoadAndValidatePackageAsync(
                    expectedDataVersion,
                    expectedConfigContentSha256,
                    null,
                    false,
                    token);
                lock (lifecycleGate)
                {
                    snapshots = package.Snapshots;
                    dataVersion = package.DataVersion;
                    contentSha256 = package.ContentSha256;
                    state = LifecycleState.Initialized;
                }
            }
            catch (OperationCanceledException)
            {
                ResetFailedInitialization();
                throw;
            }
            catch (Exception exception)
            {
                ResetFailedInitialization();
                throw ConfigurationFailure(
                    "Config.Initialize",
                    "ConfigPackage 加载或完整性校验失败。",
                    exception);
            }
        }

        public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!id.IsValid)
            {
                throw ConfigurationFailure(
                    "Config.Get",
                    FrameworkErrorCode.InvalidArgument,
                    "配置标识不能为空。");
            }

            lock (lifecycleGate)
            {
                if (state != LifecycleState.Initialized)
                {
                    throw LifecycleFailure(
                        "Config.Get",
                        FrameworkErrorCode.NotInitialized,
                        "YooAsset 配置服务尚未初始化。");
                }

                if (!snapshots.TryGetValue(id, out ConfigSnapshot snapshot))
                {
                    throw ConfigurationFailure(
                        "Config.Get",
                        FrameworkErrorCode.ConfigNotFound,
                        $"配置不存在：{id}。");
                }

                return UniTask.FromResult(
                    new ConfigSnapshot(snapshot.Id, snapshot.Version, snapshot.CopyData()));
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (lifecycleGate)
            {
                if (state == LifecycleState.Initializing)
                {
                    throw LifecycleFailure(
                        "Config.Shutdown",
                        FrameworkErrorCode.StateTransitionRejected,
                        "配置服务初始化期间不能关闭。");
                }

                snapshots = EmptySnapshots;
                dataVersion = string.Empty;
                contentSha256 = string.Empty;
                state = LifecycleState.Stopped;
            }

            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 仅供同程序集的 ConfigPackage 与 ContentPackage 事务协调器调用。
        /// 正常远端发布始终按语义版本非降级校验，调用方不能请求绕过。
        /// </summary>
        internal async UniTask<RemoteConfigPackageRefreshResult> RefreshForTransactionAsync(
            RemoteConfigPackageExpectation expectation,
            CancellationToken token)
        {
            if (expectation == null)
            {
                throw new ArgumentNullException(nameof(expectation));
            }

            token.ThrowIfCancellationRequested();
            string currentDataVersion;
            lock (lifecycleGate)
            {
                if (state != LifecycleState.Initialized)
                {
                    throw LifecycleFailure(
                        "Config.RefreshRemote",
                        FrameworkErrorCode.NotInitialized,
                        "ConfigPackage 尚未完成基线初始化，不能刷新远端配置。");
                }

                currentDataVersion = dataVersion;
            }

            if (!(resources is IConfigPackageActivationVerifier activationVerifier))
            {
                throw ConfigurationFailure(
                    "Config.RefreshRemote",
                    FrameworkErrorCode.OperationFailed,
                    "资源服务未提供 ConfigPackage 原子激活版本验证能力。");
            }

            string activePackageVersion =
                activationVerifier.GetActivePackageVersion(ResourcePackageId.Config);
            if (!string.Equals(
                    activePackageVersion,
                    expectation.PackageVersion,
                    StringComparison.Ordinal))
            {
                throw ConfigurationFailure(
                    "Config.RefreshRemote",
                    FrameworkErrorCode.OperationFailed,
                    $"ConfigPackage 尚未激活期望远端版本：期望 {expectation.PackageVersion}，实际 {activePackageVersion}。");
            }

            try
            {
                LoadedConfigPackage package = await LoadAndValidatePackageAsync(
                    expectation.DataVersion,
                    expectation.ContentSha256,
                    currentDataVersion,
                    true,
                    token);
                lock (lifecycleGate)
                {
                    if (state != LifecycleState.Initialized)
                    {
                        throw LifecycleFailure(
                            "Config.RefreshRemote",
                            FrameworkErrorCode.StateTransitionRejected,
                            "ConfigPackage 刷新期间服务状态发生变化。");
                    }

                    snapshots = package.Snapshots;
                    dataVersion = package.DataVersion;
                    contentSha256 = package.ContentSha256;
                }

                return new RemoteConfigPackageRefreshResult(
                    expectation.PackageVersion,
                    package.DataVersion,
                    package.ContentSha256,
                    package.MinimumClientVersion);
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw ConfigurationFailure(
                    "Config.RefreshRemote",
                    "远端 ConfigPackage 校验失败，当前已发布配置保持不变。",
                    exception);
            }
        }

        private static BuildIdentity RequireIdentity(BuildIdentity identity)
        {
            return identity ?? throw new ArgumentNullException(nameof(identity));
        }

        internal sealed class ConfigTransactionBaseline
        {
            internal ConfigTransactionBaseline(
                IReadOnlyDictionary<ConfigId, ConfigSnapshot> snapshots,
                string dataVersion,
                string contentSha256)
            {
                Snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
                DataVersion = dataVersion ?? string.Empty;
                ContentSha256 = contentSha256 ?? string.Empty;
            }

            internal IReadOnlyDictionary<ConfigId, ConfigSnapshot> Snapshots { get; }

            internal string DataVersion { get; }

            internal string ContentSha256 { get; }
        }

        private async UniTask<LoadedConfigPackage> LoadAndValidatePackageAsync(
            string requiredDataVersion,
            string requiredContentHash,
            string previousDataVersion,
            bool withinResourceTransaction,
            CancellationToken token)
        {
            byte[] manifestBytes = await LoadTextAssetBytesAsync(
                new AssetId(ManifestAssetIdValue),
                withinResourceTransaction,
                token);
            ConfigPackageManifest manifest = DeserializeManifest(manifestBytes);
            IReadOnlyList<ConfigFileRecord> orderedRecords = ValidateManifest(
                manifest,
                requiredDataVersion,
                previousDataVersion);
            var loadedBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            foreach (ConfigFileRecord record in orderedRecords)
            {
                token.ThrowIfCancellationRequested();
                string address = "config:Data/" + Path.GetFileNameWithoutExtension(record.path);
                byte[] bytes = await LoadTextAssetBytesAsync(
                    new AssetId(address),
                    withinResourceTransaction,
                    token);
                if (bytes.LongLength != record.size)
                {
                    throw new InvalidDataException(
                        $"配置文件大小不匹配：{record.path}，清单 {record.size}，实际 {bytes.LongLength}。");
                }

                string actualSha256 = Sha256Utility.Compute(bytes);
                if (!string.Equals(actualSha256, record.sha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"配置文件 SHA-256 不匹配：{record.path}。");
                }

                loadedBytes.Add(record.path, bytes);
            }

            string actualContentHash = ComputeContentHash(orderedRecords);
            if (!string.Equals(actualContentHash, manifest.contentHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException("ConfigPackage 总内容哈希与清单记录不一致。");
            }

            if (!string.Equals(
                    actualContentHash,
                    requiredContentHash,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("ConfigPackage 总内容哈希与构建清单期望值不一致。");
            }

            var published = new Dictionary<ConfigId, ConfigSnapshot>();
            foreach (ConfigFileRecord record in orderedRecords)
            {
                ConfigId id = new ConfigId(Path.GetFileNameWithoutExtension(record.path));
                published.Add(id, new ConfigSnapshot(id, manifest.dataVersion, loadedBytes[record.path]));
            }

            return new LoadedConfigPackage(
                manifest.dataVersion,
                actualContentHash,
                manifest.minimumClientVersion,
                new ReadOnlyDictionary<ConfigId, ConfigSnapshot>(published));
        }

        private async UniTask<byte[]> LoadTextAssetBytesAsync(
            AssetId id,
            bool withinResourceTransaction,
            CancellationToken token)
        {
            AssetLease<TextAsset> lease = null;
            try
            {
                if (withinResourceTransaction
                    && resources is YooAssetResourceService yooResources)
                {
                    lease = await yooResources
                        .LoadConfigAssetDuringConfigContentTransactionAsync(id, token);
                }
                else
                {
                    lease = await resources.LoadAssetAsync<TextAsset>(id, token);
                }
                if (lease == null || lease.Asset == null)
                {
                    throw new InvalidDataException($"资源服务未返回配置资源：{id}。");
                }

                byte[] bytes = lease.Asset.bytes;
                return bytes == null ? Array.Empty<byte>() : (byte[])bytes.Clone();
            }
            finally
            {
                lease?.Dispose();
            }
        }

        private IReadOnlyList<ConfigFileRecord> ValidateManifest(
            ConfigPackageManifest manifest,
            string requiredDataVersion,
            string previousDataVersion)
        {
            if (manifest == null
                || !string.Equals(manifest.schemaVersion, "1", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(manifest.minimumClientVersion)
                || manifest.generator == null
                || !string.Equals(manifest.generator.name, "Luban", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(manifest.generator.version)
                || string.IsNullOrWhiteSpace(manifest.generator.commit)
                || !Sha256Utility.IsValidHex(manifest.generator.archiveSha256)
                || manifest.files == null
                || manifest.files.Length < RequiredFiles.Count
                || !Sha256Utility.IsValidHex(manifest.contentHash))
            {
                throw new InvalidDataException("ConfigPackage 清单结构无效或清单版本不受支持。");
            }

            if (!string.Equals(manifest.dataVersion, requiredDataVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"ConfigPackage 数据版本不匹配：期望 {requiredDataVersion}，实际 {manifest.dataVersion}。");
            }

            EnsureMinimumClientVersion(manifest.minimumClientVersion);
            if (!string.IsNullOrWhiteSpace(previousDataVersion)
                && CompareSemanticVersions(manifest.dataVersion, previousDataVersion) < 0)
            {
                throw new InvalidDataException(
                    $"远端 ConfigPackage 数据版本不能降级：当前 {previousDataVersion}，实际 {manifest.dataVersion}。");
            }

            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigFileRecord record in manifest.files)
            {
                if (record == null
                    || string.IsNullOrEmpty(record.path)
                    || !System.Text.RegularExpressions.Regex.IsMatch(
                        record.path, @"\A[a-z][a-z0-9_]*\.bytes\z")
                    || !found.Add(record.path)
                    || record.size <= 0
                    || !Sha256Utility.IsValidHex(record.sha256))
                {
                    throw new InvalidDataException("ConfigPackage 文件清单包含缺失、重复或非法记录。");
                }
            }

            // 基础表维持兼容要求，产品表按清单逐一校验后与基础表原子发布。
            if (RequiredFiles.Keys.Any(required => !found.Contains(required)))
            {
                throw new InvalidDataException("ConfigPackage 文件清单未覆盖三张必需 Luban 表。");
            }

            return manifest.files
                .OrderBy(record => record.path, StringComparer.Ordinal)
                .ToArray();
        }

        private void EnsureMinimumClientVersion(string minimumClientVersion)
        {
            if (CompareSemanticVersions(clientVersion, minimumClientVersion) < 0)
            {
                throw new InvalidDataException(
                    $"ConfigPackage 要求最低客户端版本 {minimumClientVersion}，当前构建版本为 {clientVersion}。");
            }
        }

        private static int CompareSemanticVersions(string left, string right)
        {
            int[] leftParts = ParseSemanticVersion(left, nameof(left));
            int[] rightParts = ParseSemanticVersion(right, nameof(right));
            for (var index = 0; index < leftParts.Length; index++)
            {
                var comparison = leftParts[index].CompareTo(rightParts[index]);
                if (comparison != 0)
                {
                    return comparison;
                }
            }

            return 0;
        }

        private static int[] ParseSemanticVersion(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"语义版本不能为空：{parameterName}。");
            }

            string[] parts = value.Trim().Split('.');
            if (parts.Length < 2 || parts.Length > 3)
            {
                throw new InvalidDataException($"语义版本格式无效：{value}。");
            }

            var result = new[] { 0, 0, 0 };
            for (var index = 0; index < parts.Length; index++)
            {
                if (!int.TryParse(parts[index], out var part) || part < 0)
                {
                    throw new InvalidDataException($"语义版本格式无效：{value}。");
                }

                result[index] = part;
            }

            return result;
        }

        private static ConfigPackageManifest DeserializeManifest(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                throw new InvalidDataException("ConfigPackage 清单为空。");
            }

            string json;
            try
            {
                json = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException("ConfigPackage 清单不是有效 UTF-8。", exception);
            }

            try
            {
                return JsonUtility.FromJson<ConfigPackageManifest>(json);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("ConfigPackage 清单不是有效 JSON。", exception);
            }
        }

        private static string ComputeContentHash(IEnumerable<ConfigFileRecord> records)
        {
            var canonical = new StringBuilder(384);
            foreach (ConfigFileRecord record in records.OrderBy(item => item.path, StringComparer.Ordinal))
            {
                canonical.Append(record.path)
                    .Append('\0')
                    .Append(record.size)
                    .Append('\0')
                    .Append(record.sha256)
                    .Append('\n');
            }

            return Sha256Utility.Compute(new UTF8Encoding(false).GetBytes(canonical.ToString()));
        }

        private void ResetFailedInitialization()
        {
            lock (lifecycleGate)
            {
                snapshots = EmptySnapshots;
                dataVersion = string.Empty;
                contentSha256 = string.Empty;
                state = LifecycleState.Stopped;
            }
        }

        private static FrameworkOperationException ConfigurationFailure(
            string operation,
            string message,
            Exception inner)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Configuration,
                    FrameworkErrorCode.OperationFailed,
                    message),
                inner);
        }

        private static FrameworkOperationException ConfigurationFailure(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(FrameworkErrorCategory.Configuration, code, message));
        }

        private static FrameworkOperationException LifecycleFailure(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(FrameworkErrorCategory.Lifecycle, code, message));
        }

        [Serializable]
        private sealed class ConfigPackageManifest
        {
            public string schemaVersion;
            public string dataVersion;
            public string minimumClientVersion;
            public GeneratorRecord generator;
            public ConfigFileRecord[] files;
            public string contentHash;
        }

        [Serializable]
        private sealed class GeneratorRecord
        {
            public string name;
            public string version;
            public string commit;
            public string archiveSha256;
        }

        [Serializable]
        private sealed class ConfigFileRecord
        {
            public string path;
            public long size;
            public string sha256;
        }

        private sealed class LoadedConfigPackage
        {
            public LoadedConfigPackage(
                string dataVersion,
                string contentSha256,
                string minimumClientVersion,
                IReadOnlyDictionary<ConfigId, ConfigSnapshot> snapshots)
            {
                DataVersion = dataVersion;
                ContentSha256 = contentSha256;
                MinimumClientVersion = minimumClientVersion;
                Snapshots = snapshots;
            }

            public string DataVersion { get; }

            public string ContentSha256 { get; }

            public string MinimumClientVersion { get; }

            public IReadOnlyDictionary<ConfigId, ConfigSnapshot> Snapshots { get; }
        }

        private enum LifecycleState
        {
            Stopped = 0,
            Initializing = 1,
            Initialized = 2,
        }
    }
}
