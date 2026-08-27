using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage3
{
    public sealed class YooAssetConfigServiceTests
    {
        private const string FormalManifestPath =
            "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json";
        private const string FormalDataRoot = "Assets/Game/Content/ConfigPackage/Data/";

        [Test]
        public async Task 初始化会校验正式清单并通过资源服务原子发布三张表()
        {
            TextAsset manifestAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalManifestPath);
            Assert.That(manifestAsset, Is.Not.Null);
            TestManifest manifest = JsonUtility.FromJson<TestManifest>(manifestAsset.text);
            var resources = new RecordingResourceService();
            resources.Add(YooAssetConfigService.ManifestAssetIdValue, manifestAsset);
            foreach (TestFileRecord file in manifest.files)
            {
                TextAsset table = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalDataRoot + file.path);
                Assert.That(table, Is.Not.Null, file.path);
                resources.Add(ToDataAssetId(file.path), table);
            }

            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                manifest.dataVersion,
                manifest.contentHash);

            await service.InitializeAsync(CancellationToken.None);

            Assert.That(service.IsInitialized, Is.True);
            Assert.That(service.DataVersion, Is.EqualTo(manifest.dataVersion));
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            Assert.That(resources.LoadedAssetIds, Is.EqualTo(new[]
            {
                YooAssetConfigService.ManifestAssetIdValue,
                "config:Data/game_tbconfigpackagemetadata",
                "config:Data/game_tbitemconfig",
                "config:Data/game_tbstarterloadout",
            }));

            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbconfigpackagemetadata",
                YooAssetConfigService.MetadataFileName,
                manifest.dataVersion);
            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbitemconfig",
                YooAssetConfigService.ItemFileName,
                manifest.dataVersion);
            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbstarterloadout",
                YooAssetConfigService.StarterLoadoutFileName,
                manifest.dataVersion);

            ConfigSnapshot first = await service.GetAsync(
                new ConfigId("game_tbitemconfig"),
                CancellationToken.None);
            byte[] callerCopy = first.CopyData();
            byte originalFirstByte = callerCopy[0];
            callerCopy[0] ^= byte.MaxValue;
            ConfigSnapshot second = await service.GetAsync(
                new ConfigId("game_tbitemconfig"),
                CancellationToken.None);
            Assert.That(second.CopyData()[0], Is.EqualTo(originalFirstByte));

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task 清单结构缺少必需表时拒绝初始化且不发布状态()
        {
            SyntheticPackage package = CreateSyntheticPackage();
            package.Manifest.files = package.Manifest.files.Take(2).ToArray();
            package.Manifest.contentHash = ComputeContentHash(package.Manifest.files);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 每个文件的大小和SHA256都会对照实际字节校验(bool damageSize)
        {
            SyntheticPackage package = CreateSyntheticPackage();
            TestFileRecord damaged = package.Manifest.files.Single(
                file => file.path == YooAssetConfigService.ItemFileName);
            if (damageSize)
            {
                damaged.size++;
            }
            else
            {
                damaged.sha256 = new string('b', 64);
            }

            package.Manifest.contentHash = ComputeContentHash(package.Manifest.files);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 总内容哈希必须同时匹配清单和构建期望(bool damageManifestHash)
        {
            SyntheticPackage package = CreateSyntheticPackage();
            string expectedHash = package.Manifest.contentHash;
            if (damageManifestHash)
            {
                package.Manifest.contentHash = new string('c', 64);
            }
            else
            {
                expectedHash = new string('d', 64);
            }

            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                expectedHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [Test]
        public async Task 数据版本必须匹配构建期望且失败后可以修正并重新初始化()
        {
            SyntheticPackage package = CreateSyntheticPackage();
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var rejected = new YooAssetConfigService(
                resources,
                "不匹配版本",
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(rejected, resources);

            var accepted = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);
            await accepted.InitializeAsync(CancellationToken.None);
            Assert.That(accepted.IsInitialized, Is.True);
            Assert.That(accepted.DataVersion, Is.EqualTo(package.Manifest.dataVersion));
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await accepted.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        private static async Task AssertSnapshotMatchesFormalFile(
            IConfigService service,
            string idValue,
            string fileName,
            string version)
        {
            ConfigSnapshot snapshot = await service.GetAsync(
                new ConfigId(idValue),
                CancellationToken.None);
            TextAsset expected = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalDataRoot + fileName);
            Assert.That(snapshot.Id, Is.EqualTo(new ConfigId(idValue)));
            Assert.That(snapshot.Version, Is.EqualTo(version));
            Assert.That(snapshot.CopyData(), Is.EqualTo(expected.bytes));
        }

        private static async Task AssertInitializationFailureLeavesNoPublishedState(
            YooAssetConfigService service,
            RecordingResourceService resources)
        {
            FrameworkOperationException failure = null;
            try
            {
                await service.InitializeAsync(CancellationToken.None);
            }
            catch (FrameworkOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.Operation, Is.EqualTo("Config.Initialize"));
            Assert.That(failure.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Configuration));
            Assert.That(service.IsInitialized, Is.False);
            Assert.That(service.DataVersion, Is.Empty);
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            FrameworkOperationException getFailure = Assert.Throws<FrameworkOperationException>(() =>
                service.GetAsync(new ConfigId("game_tbitemconfig"), CancellationToken.None));
            Assert.That(getFailure.Failure.Code, Is.EqualTo(FrameworkErrorCode.NotInitialized));
        }

        private static SyntheticPackage CreateSyntheticPackage()
        {
            var data = new Dictionary<string, TextAsset>(StringComparer.Ordinal)
            {
                [YooAssetConfigService.MetadataFileName] = new TextAsset("配置元数据"),
                [YooAssetConfigService.ItemFileName] = new TextAsset("道具配置"),
                [YooAssetConfigService.StarterLoadoutFileName] = new TextAsset("初始背包"),
            };
            TestFileRecord[] records = data
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new TestFileRecord
                {
                    path = pair.Key,
                    size = pair.Value.bytes.LongLength,
                    sha256 = Sha256Utility.Compute(pair.Value.bytes),
                })
                .ToArray();
            var manifest = new TestManifest
            {
                schemaVersion = "1",
                dataVersion = "test-data-v1",
                minimumClientVersion = "0.1.0",
                generator = new TestGeneratorRecord
                {
                    name = "Luban",
                    version = "4.11.0",
                    commit = "测试提交",
                    archiveSha256 = new string('a', 64),
                },
                files = records,
                contentHash = ComputeContentHash(records),
            };
            return new SyntheticPackage(manifest, data);
        }

        private static RecordingResourceService CreateSyntheticResources(SyntheticPackage package)
        {
            var resources = new RecordingResourceService();
            resources.Add(
                YooAssetConfigService.ManifestAssetIdValue,
                new TextAsset(JsonUtility.ToJson(package.Manifest)));
            foreach (KeyValuePair<string, TextAsset> pair in package.Data)
            {
                resources.Add(ToDataAssetId(pair.Key), pair.Value);
            }

            return resources;
        }

        private static string ToDataAssetId(string fileName) =>
            "config:Data/" + System.IO.Path.GetFileNameWithoutExtension(fileName);

        private static string ComputeContentHash(IEnumerable<TestFileRecord> records)
        {
            var canonical = new StringBuilder();
            foreach (TestFileRecord record in records.OrderBy(item => item.path, StringComparer.Ordinal))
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

        [Serializable]
        private sealed class TestManifest
        {
            public string schemaVersion;
            public string dataVersion;
            public string minimumClientVersion;
            public TestGeneratorRecord generator;
            public TestFileRecord[] files;
            public string contentHash;
        }

        [Serializable]
        private sealed class TestGeneratorRecord
        {
            public string name;
            public string version;
            public string commit;
            public string archiveSha256;
        }

        [Serializable]
        private sealed class TestFileRecord
        {
            public string path;
            public long size;
            public string sha256;
        }

        private sealed class SyntheticPackage
        {
            public SyntheticPackage(
                TestManifest manifest,
                IReadOnlyDictionary<string, TextAsset> data)
            {
                Manifest = manifest;
                Data = data;
            }

            public TestManifest Manifest { get; }

            public IReadOnlyDictionary<string, TextAsset> Data { get; }
        }

        private sealed class RecordingResourceService : IResourceService
        {
            private readonly Dictionary<string, TextAsset> assets =
                new Dictionary<string, TextAsset>(StringComparer.Ordinal);
            private readonly Dictionary<Guid, IAssetLease> leases =
                new Dictionary<Guid, IAssetLease>();

            public bool IsInitialized { get; private set; }

            public int ActiveLeaseCount => leases.Count;

            public List<string> LoadedAssetIds { get; } = new List<string>();

            public void Add(string id, TextAsset asset) => assets.Add(id, asset);

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                foreach (IAssetLease lease in leases.Values.ToArray())
                {
                    lease.Dispose();
                }

                IsInitialized = false;
                return UniTask.CompletedTask;
            }

            public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
                where T : UnityEngine.Object
            {
                token.ThrowIfCancellationRequested();
                if (!IsInitialized)
                {
                    throw new InvalidOperationException("测试资源服务尚未初始化。");
                }

                LoadedAssetIds.Add(id.Value);
                if (!assets.TryGetValue(id.Value, out TextAsset asset) || !(asset is T typed))
                {
                    throw new InvalidOperationException($"测试资源不存在：{id}。");
                }

                var lease = new AssetLease<T>(Guid.NewGuid(), id, typed, Release);
                leases.Add(lease.LeaseId, lease);
                return UniTask.FromResult(lease);
            }

            public UniTask<SceneLease> LoadSceneAsync(
                SceneId id,
                LoadSceneMode mode,
                CancellationToken token) => throw new NotSupportedException();

            public UniTask DownloadAsync(
                ResourceDownloadPlan plan,
                IProgress<float> progress,
                CancellationToken token) => throw new NotSupportedException();

            public void Release(IAssetLease lease)
            {
                if (lease == null || !leases.ContainsKey(lease.LeaseId))
                {
                    return;
                }

                if (!lease.IsReleased)
                {
                    lease.Dispose();
                    return;
                }

                leases.Remove(lease.LeaseId);
            }

            public void Release(ISceneLease lease)
            {
            }
        }
    }
}
