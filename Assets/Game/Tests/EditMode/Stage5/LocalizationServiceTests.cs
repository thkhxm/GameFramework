using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage5
{
    /// <summary>
    /// 验证语言表通过资源租约切换，并覆盖伪本地化和失败回滚。
    /// </summary>
    public sealed class LocalizationServiceTests
    {
        private readonly List<UnityEngine.Object> createdObjects = new List<UnityEngine.Object>();
        private FakeResourceService resources;
        private TestLogService log;

        [SetUp]
        public void SetUp()
        {
            resources = new FakeResourceService();
            log = new TestLogService();
            resources.Register(new AssetId("localization.zh-CN"), CreateTable(
                "zh-CN",
                new Dictionary<string, string>
                {
                    { "title", "框架" },
                    { "welcome", "你好，{0}" },
                }));
            resources.Register(new AssetId("localization.en"), CreateTable(
                "en",
                new Dictionary<string, string>
                {
                    { "title", "Framework" },
                    { "welcome", "Hello, {0}" },
                }));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var createdObject in createdObjects)
            {
                UnityEngine.Object.DestroyImmediate(createdObject);
            }

            createdObjects.Clear();
        }

        [Test]
        public async System.Threading.Tasks.Task LocaleSwitchReleasesPreviousLeaseAndKeepsMissingKeyStable()
        {
            await resources.InitializeAsync(CancellationToken.None);
            var service = CreateService();
            await service.InitializeAsync(CancellationToken.None);
            Assert.That(service.CurrentLocale, Is.EqualTo("zh-CN"));
            Assert.That(service.GetText("title"), Is.EqualTo("框架"));
            Assert.That(resources.ActiveLeaseCount, Is.EqualTo(1));

            await service.SetLocaleAsync("en", CancellationToken.None);
            Assert.That(service.CurrentLocale, Is.EqualTo("en"));
            Assert.That(service.GetText("welcome", "Codex"), Is.EqualTo("Hello, Codex"));
            Assert.That(resources.ActiveLeaseCount, Is.EqualTo(1));
            Assert.That(service.GetText("missing.key"), Is.EqualTo("missing.key"));
            Assert.That(log.WarningCount, Is.EqualTo(1));

            await service.ShutdownAsync(CancellationToken.None);
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async System.Threading.Tasks.Task FailedLocaleSwitchPreservesCurrentTable()
        {
            await resources.InitializeAsync(CancellationToken.None);
            var service = CreateService();
            await service.InitializeAsync(CancellationToken.None);
            var error = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await service.SetLocaleAsync("fr", CancellationToken.None));
            Assert.That(error.Failure.Code, Is.EqualTo(FrameworkErrorCode.LocaleUnavailable));
            Assert.That(service.CurrentLocale, Is.EqualTo("zh-CN"));
            Assert.That(service.GetText("title"), Is.EqualTo("框架"));
            Assert.That(resources.ActiveLeaseCount, Is.EqualTo(1));
            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async System.Threading.Tasks.Task PseudoLocalesPreserveFormattingAndExposeRtlMode()
        {
            await resources.InitializeAsync(CancellationToken.None);
            var service = CreateService();
            await service.InitializeAsync(CancellationToken.None);
            await service.SetLocaleAsync("qps-ploc", CancellationToken.None);
            var accented = service.GetText("welcome", "Codex");
            Assert.That(accented, Does.StartWith("⟦"));
            Assert.That(accented, Does.EndWith("⟧"));
            Assert.That(accented.Replace("~", string.Empty), Does.Contain("Çóđéẋ"));

            var source = "<b>Hello {0}</b> %s";
            var transformed = PseudoLocalizationFormatter.Transform(
                source,
                PseudoLocalizationMode.AccentedExpanded);
            Assert.That(transformed, Does.Contain("<b>"));
            Assert.That(transformed, Does.Contain("{0}"));
            Assert.That(transformed, Does.Contain("</b>"));
            Assert.That(transformed, Does.Contain("%s"));

            var rtl = PseudoLocalizationFormatter.Transform(source, PseudoLocalizationMode.RightToLeft);
            Assert.That(rtl[0], Is.EqualTo('\u202B'));
            Assert.That(rtl[rtl.Length - 1], Is.EqualTo('\u202C'));
            Assert.That(rtl, Does.Contain("{0}"));
            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        private YooStringTableLocalizationService CreateService()
        {
            var catalog = new LocalizationTableCatalog(new[]
            {
                new LocalizationTableRoute(
                    "zh-CN",
                    "zh-CN",
                    new AssetId("localization.zh-CN")),
                new LocalizationTableRoute(
                    "en",
                    "en",
                    new AssetId("localization.en")),
                new LocalizationTableRoute(
                    "qps-ploc",
                    "en",
                    new AssetId("localization.en"),
                    PseudoLocalizationMode.AccentedExpanded),
            });
            return new YooStringTableLocalizationService(resources, log, catalog, "zh-CN");
        }

        private StringTable CreateTable(string localeCode, IReadOnlyDictionary<string, string> entries)
        {
            var shared = ScriptableObject.CreateInstance<SharedTableData>();
            shared.TableCollectionName = "Framework";
            var table = ScriptableObject.CreateInstance<StringTable>();
            table.SharedData = shared;
            table.LocaleIdentifier = new LocaleIdentifier(localeCode);
            foreach (var entry in entries)
            {
                table.AddEntry(entry.Key, entry.Value);
            }

            createdObjects.Add(table);
            createdObjects.Add(shared);
            return table;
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
                            $"测试资源不存在：{id}。"));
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
                new BuildIdentity("test", "test", "test", "test");

            public int WarningCount { get; private set; }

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
                WarningCount++;
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }
    }
}
