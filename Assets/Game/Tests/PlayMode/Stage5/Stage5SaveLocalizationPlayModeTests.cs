using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Localization;
using TGF.Game.Save;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage5
{
    /// <summary>
    /// 在真实 PlayerLoop 中联合运行版本化存档与 YooAsset 租约式语言切换样例。
    /// </summary>
    public sealed class Stage5SaveLocalizationPlayModeTests
    {
        [UnityTest]
        public IEnumerator 存档与语言切换应在同一运行时生命周期内完成并释放资源() =>
            UniTask.ToCoroutine(async () =>
            {
                var temporaryRoot = Path.Combine(
                    Application.temporaryCachePath,
                    "TGF.Game.Stage5.PlayMode",
                    Guid.NewGuid().ToString("N"));
                var log = new TestLogService();
                var resources = new FakeResourceService();
                var createdObjects = new List<UnityEngine.Object>();
                var save = new VersionedFileSaveService(
                    new VersionedFileSaveOptions(temporaryRoot, 1),
                    new SaveMigrationRegistry(),
                    log);
                var localization = CreateLocalizationService(resources, log, createdObjects);

                try
                {
                    await resources.InitializeAsync(CancellationToken.None);
                    await save.InitializeAsync(CancellationToken.None);
                    await localization.InitializeAsync(CancellationToken.None);

                    var slot = new SaveSlotId("runtime.sample");
                    var expected = Encoding.UTF8.GetBytes("stage5-player-loop");
                    await save.WriteAsync(slot, expected, CancellationToken.None);
                    expected[0] = 0;

                    Assert.That(
                        Encoding.UTF8.GetString(await save.ReadAsync(slot, CancellationToken.None)),
                        Is.EqualTo("stage5-player-loop"));
                    Assert.That(localization.GetText("status", "Codex"), Is.EqualTo("运行中：Codex"));

                    await localization.SetLocaleAsync("en", CancellationToken.None);
                    Assert.That(localization.GetText("status", "Codex"), Is.EqualTo("Running: Codex"));
                    Assert.That(resources.ActiveLeaseCount, Is.EqualTo(1));
                    Assert.That(File.Exists(Path.Combine(temporaryRoot, "runtime.sample.sav.tmp")), Is.False);

                    await UniTask.Yield(PlayerLoopTiming.Update);
                    await save.DeleteAsync(slot, CancellationToken.None);
                    Assert.That(await save.ExistsAsync(slot, CancellationToken.None), Is.False);
                }
                finally
                {
                    if (localization.IsInitialized)
                    {
                        await localization.ShutdownAsync(CancellationToken.None);
                    }

                    if (save.IsInitialized)
                    {
                        await save.ShutdownAsync(CancellationToken.None);
                    }

                    if (resources.IsInitialized)
                    {
                        await resources.ShutdownAsync(CancellationToken.None);
                    }

                    foreach (var createdObject in createdObjects)
                    {
                        UnityEngine.Object.DestroyImmediate(createdObject);
                    }

                    DeleteTemporaryRoot(temporaryRoot);
                }

                Assert.That(resources.ActiveLeaseCount, Is.Zero);
            });

        private static YooStringTableLocalizationService CreateLocalizationService(
            FakeResourceService resources,
            ILogService log,
            ICollection<UnityEngine.Object> createdObjects)
        {
            var chineseId = new AssetId("localization.runtime.zh-CN");
            var englishId = new AssetId("localization.runtime.en");
            resources.Register(chineseId, CreateTable(
                "zh-CN",
                "运行中：{0}",
                createdObjects));
            resources.Register(englishId, CreateTable(
                "en",
                "Running: {0}",
                createdObjects));

            var catalog = new LocalizationTableCatalog(new[]
            {
                new LocalizationTableRoute("zh-CN", "zh-CN", chineseId),
                new LocalizationTableRoute("en", "en", englishId),
            });
            return new YooStringTableLocalizationService(resources, log, catalog, "zh-CN");
        }

        private static StringTable CreateTable(
            string localeCode,
            string statusText,
            ICollection<UnityEngine.Object> createdObjects)
        {
            var shared = ScriptableObject.CreateInstance<SharedTableData>();
            shared.TableCollectionName = "FrameworkRuntimeSample";
            var table = ScriptableObject.CreateInstance<StringTable>();
            table.SharedData = shared;
            table.LocaleIdentifier = new LocaleIdentifier(localeCode);
            table.AddEntry("status", statusText);
            createdObjects.Add(table);
            createdObjects.Add(shared);
            return table;
        }

        private static void DeleteTemporaryRoot(string temporaryRoot)
        {
            var safeBase = Path.GetFullPath(Path.Combine(
                Application.temporaryCachePath,
                "TGF.Game.Stage5.PlayMode"));
            var resolved = Path.GetFullPath(temporaryRoot);
            if (resolved.StartsWith(safeBase, StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(resolved))
            {
                Directory.Delete(resolved, true);
            }
        }

        private sealed class FakeResourceService : IResourceService
        {
            private readonly Dictionary<AssetId, UnityEngine.Object> assets =
                new Dictionary<AssetId, UnityEngine.Object>();
            private readonly Dictionary<Guid, IAssetLease> leases =
                new Dictionary<Guid, IAssetLease>();

            public bool IsInitialized { get; private set; }

            public int ActiveLeaseCount => leases.Count;

            public void Register(AssetId id, UnityEngine.Object asset)
            {
                assets.Add(id, asset);
            }

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
                where T : UnityEngine.Object
            {
                token.ThrowIfCancellationRequested();
                if (!assets.TryGetValue(id, out var asset) || !(asset is T typed))
                {
                    throw new FrameworkOperationException(
                        "Resource.LoadAsset",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Resource,
                            FrameworkErrorCode.AssetNotFound,
                            $"运行时样例资源不存在：{id}。"));
                }

                var lease = new AssetLease<T>(Guid.NewGuid(), id, typed, Release);
                leases.Add(lease.LeaseId, lease);
                return UniTask.FromResult(lease);
            }

            public UniTask<SceneLease> LoadSceneAsync(
                SceneId id,
                LoadSceneMode mode,
                CancellationToken token)
            {
                throw new NotSupportedException();
            }

            public UniTask DownloadAsync(
                ResourceDownloadPlan plan,
                IProgress<float> progress,
                CancellationToken token)
            {
                throw new NotSupportedException();
            }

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

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                foreach (var lease in new List<IAssetLease>(leases.Values))
                {
                    lease.Dispose();
                }

                IsInitialized = false;
                return UniTask.CompletedTask;
            }
        }

        private sealed class TestLogService : ILogService
        {
            public BuildIdentity Identity { get; } =
                new BuildIdentity("stage5-playmode", "stage5", "stage5", "test");

            public void Write(StructuredLogEvent logEvent)
            {
            }

            public void Trace(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Information(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Warning(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }
    }
}
