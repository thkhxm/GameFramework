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
        private IReadOnlyDictionary<ConfigId, ConfigSnapshot> snapshots = EmptySnapshots;
        private string dataVersion = string.Empty;
        private LifecycleState state;

        public YooAssetConfigService(
            IResourceService resources,
            string expectedDataVersion,
            string expectedConfigContentSha256)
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

                LoadedConfigPackage package = await LoadAndValidatePackageAsync(token);
                lock (lifecycleGate)
                {
                    snapshots = package.Snapshots;
                    dataVersion = package.DataVersion;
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
                state = LifecycleState.Stopped;
            }

            return UniTask.CompletedTask;
        }

        private async UniTask<LoadedConfigPackage> LoadAndValidatePackageAsync(
            CancellationToken token)
        {
            byte[] manifestBytes = await LoadTextAssetBytesAsync(
                new AssetId(ManifestAssetIdValue),
                token);
            ConfigPackageManifest manifest = DeserializeManifest(manifestBytes);
            IReadOnlyList<ConfigFileRecord> orderedRecords = ValidateManifest(manifest);
            var loadedBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            foreach (ConfigFileRecord record in orderedRecords)
            {
                token.ThrowIfCancellationRequested();
                string address = "config:Data/" + Path.GetFileNameWithoutExtension(record.path);
                byte[] bytes = await LoadTextAssetBytesAsync(new AssetId(address), token);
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
                    expectedConfigContentSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("ConfigPackage 总内容哈希与构建清单期望值不一致。");
            }

            var published = new Dictionary<ConfigId, ConfigSnapshot>();
            foreach (ConfigFileRecord record in orderedRecords)
            {
                ConfigId id = RequiredFiles[record.path];
                published.Add(id, new ConfigSnapshot(id, manifest.dataVersion, loadedBytes[record.path]));
            }

            return new LoadedConfigPackage(
                manifest.dataVersion,
                new ReadOnlyDictionary<ConfigId, ConfigSnapshot>(published));
        }

        private async UniTask<byte[]> LoadTextAssetBytesAsync(
            AssetId id,
            CancellationToken token)
        {
            AssetLease<TextAsset> lease = null;
            try
            {
                lease = await resources.LoadAssetAsync<TextAsset>(id, token);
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

        private IReadOnlyList<ConfigFileRecord> ValidateManifest(ConfigPackageManifest manifest)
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
                || manifest.files.Length != RequiredFiles.Count
                || !Sha256Utility.IsValidHex(manifest.contentHash))
            {
                throw new InvalidDataException("ConfigPackage 清单结构无效或清单版本不受支持。");
            }

            if (!string.Equals(manifest.dataVersion, expectedDataVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"ConfigPackage 数据版本不匹配：期望 {expectedDataVersion}，实际 {manifest.dataVersion}。");
            }

            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigFileRecord record in manifest.files)
            {
                if (record == null
                    || !RequiredFiles.ContainsKey(record.path)
                    || !found.Add(record.path)
                    || record.size <= 0
                    || !Sha256Utility.IsValidHex(record.sha256))
                {
                    throw new InvalidDataException("ConfigPackage 文件清单包含缺失、重复或非法记录。");
                }
            }

            if (found.Count != RequiredFiles.Count)
            {
                throw new InvalidDataException("ConfigPackage 文件清单未覆盖三张必需 Luban 表。");
            }

            return manifest.files
                .OrderBy(record => record.path, StringComparer.Ordinal)
                .ToArray();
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
                IReadOnlyDictionary<ConfigId, ConfigSnapshot> snapshots)
            {
                DataVersion = dataVersion;
                Snapshots = snapshots;
            }

            public string DataVersion { get; }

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
