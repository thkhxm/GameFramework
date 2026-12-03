using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Editor.Stage3;
using TGF.Game.Foundation;
using TGF.Game.HotUpdate.Activities;
using TGF.Game.HotUpdate.Entry;
using TGF.Game.HotUpdate.Gameplay;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset.Editor;

namespace TGF.Game.Tests.EditMode.Stage3
{
    public sealed class Stage3ResourceHotUpdateTests
    {
        [Test]
        public void GameplaySessionRunsRulesInOrderAndStopsInReverseOrder()
        {
            var events = new List<string>();
            var session = new GameplaySession(
                new GameplaySessionDescriptor("session-001", "rules-v1"),
                new IGameplayRule[]
                {
                    new RecordingGameplayRule("movement", events),
                    new RecordingGameplayRule("combat", events),
                });

            session.Start();
            session.Advance(new GameplayFrame(0, 0d, 0d));
            session.Advance(new GameplayFrame(1, 0.5d, 0.5d));
            session.Stop(GameplayStopReason.Completed);

            Assert.That(session.State, Is.EqualTo(GameplaySessionState.Stopped));
            Assert.That(events, Is.EqualTo(new[]
            {
                "enter:movement:session-001",
                "enter:combat:session-001",
                "tick:movement:0",
                "tick:combat:0",
                "tick:movement:1",
                "tick:combat:1",
                "exit:combat:Completed",
                "exit:movement:Completed",
            }));
            Assert.Throws<FrameworkOperationException>(() => session.Start());
        }

        [Test]
        public void GameplaySessionRollsBackEnteredRulesWhenStartupFails()
        {
            var events = new List<string>();
            var session = new GameplaySession(
                new GameplaySessionDescriptor("session-failure", "rules-v1"),
                new IGameplayRule[]
                {
                    new RecordingGameplayRule("ready", events),
                    new RecordingGameplayRule("broken", events, failOnEnter: true),
                });

            var failure = Assert.Throws<FrameworkOperationException>(() => session.Start());

            Assert.That(failure.Operation, Is.EqualTo("Gameplay.Start"));
            Assert.That(session.State, Is.EqualTo(GameplaySessionState.Faulted));
            Assert.That(events, Is.EqualTo(new[]
            {
                "enter:ready:session-failure",
                "enter:broken:session-failure",
                "exit:ready:Faulted",
            }));
        }

        [Test]
        public void ActivityTimelineEvaluatesAndOrchestratesWindowsDeterministically()
        {
            var origin = new DateTimeOffset(2026, 8, 27, 0, 0, 0, TimeSpan.Zero);
            var activityA = new ActivityDefinition(
                "activity-a",
                new ActivityWindow(origin.AddMinutes(10), origin.AddMinutes(20)),
                10,
                new GameplaySessionDescriptor("activity-a-session", "rules-v1"));
            var activityB = new ActivityDefinition(
                "activity-b",
                new ActivityWindow(origin.AddMinutes(15), origin.AddMinutes(25)),
                20,
                new GameplaySessionDescriptor("activity-b-session", "rules-v2"));
            var timeline = new ActivityTimeline(new[] { activityB, activityA });

            Assert.That(timeline.Initialize(origin.AddMinutes(5)), Is.Empty);
            Assert.That(
                timeline.GetActive(origin.AddMinutes(16)).Select(activity => activity.ActivityId),
                Is.EqualTo(new[] { "activity-b", "activity-a" }));
            Assert.That(
                timeline.Evaluate("activity-a", origin.AddMinutes(10)),
                Is.EqualTo(ActivityWindowState.Active));
            Assert.That(
                timeline.Evaluate("activity-a", origin.AddMinutes(20)),
                Is.EqualTo(ActivityWindowState.Ended));

            var transitions = timeline.AdvanceTo(origin.AddMinutes(20));
            Assert.That(
                transitions.Select(transition => transition.Activity.ActivityId),
                Is.EqualTo(new[] { "activity-a", "activity-b", "activity-a" }));
            Assert.That(
                transitions.Select(transition => transition.Kind),
                Is.EqualTo(new[]
                {
                    ActivityTransitionKind.Opened,
                    ActivityTransitionKind.Opened,
                    ActivityTransitionKind.Closed,
                }));
            Assert.That(
                transitions.Select(transition => transition.EffectiveAt),
                Is.EqualTo(new[]
                {
                    origin.AddMinutes(10),
                    origin.AddMinutes(15),
                    origin.AddMinutes(20),
                }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                timeline.AdvanceTo(origin.AddMinutes(19)));
            Assert.Throws<ArgumentException>(() => new ActivityTimeline(new[]
            {
                activityA,
                activityA,
            }));
        }

        [Test]
        public void FullSmokeFailureDoesNotEmitMarkerOrRequestExit()
        {
            var markers = new List<string>();
            var exitCodes = new List<int>();

            var completed = FrameworkFullSmokeAcceptance.TryComplete(
                null,
                BootstrapRunResult.Success(),
                new[] { FrameworkSmokeContract.CommandLineSwitch },
                markers.Add,
                exitCodes.Add);

            Assert.That(completed, Is.False);
            Assert.That(markers, Is.Empty);
            Assert.That(exitCodes, Is.Empty);
        }

        [Test]
        public async Task Player退出协调器只在有序关闭成功后发布关闭完成标记()
        {
            var events = new List<string>();
            var coordinator = new FrameworkPlayerQuitCoordinator(
                async () =>
                {
                    events.Add("shutdown:start");
                    await UniTask.Yield();
                    events.Add("shutdown:complete");
                },
                marker => events.Add("marker:" + marker),
                exception => events.Add("failure:" + exception.GetType().Name),
                exitCode => events.Add("quit:" + exitCode));

            Assert.That(coordinator.TryRequestQuit(0, true), Is.True);
            Assert.That(coordinator.TryRequestQuit(0, true), Is.False);
            await AwaitWithTestTimeoutAsync(
                coordinator.Completion,
                "成功关闭协调器完成");

            Assert.That(coordinator.HasStarted, Is.True);
            Assert.That(coordinator.IsCompleted, Is.True);
            Assert.That(events, Is.EqualTo(new[]
            {
                "shutdown:start",
                "shutdown:complete",
                "marker:" + FrameworkSmokeContract.ShutdownReadyLogMarker,
                "quit:0",
            }));
        }

        [Test]
        public async Task Player退出协调器关闭失败时发布失败标记并升级退出码()
        {
            var markers = new List<string>();
            var failures = new List<Exception>();
            var exitCodes = new List<int>();
            var coordinator = new FrameworkPlayerQuitCoordinator(
                () => throw new InvalidOperationException("模拟有序关闭失败。"),
                markers.Add,
                failures.Add,
                exitCodes.Add);

            Assert.That(coordinator.TryRequestQuit(0, true), Is.True);
            await AwaitWithTestTimeoutAsync(
                coordinator.Completion,
                "失败关闭协调器完成");

            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0], Is.TypeOf<InvalidOperationException>());
            Assert.That(markers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.FailedLogMarker
                + " component=Shutdown errorType=InvalidOperationException",
            }));
            Assert.That(markers, Does.Not.Contain(FrameworkSmokeContract.ShutdownReadyLogMarker));
            Assert.That(exitCodes, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task Player退出协调器在关闭期间保留首个非零失败码且不重复执行()
        {
            var shutdownCount = 0;
            var exitCodes = new List<int>();
            var releaseShutdown = new UniTaskCompletionSource();
            var coordinator = new FrameworkPlayerQuitCoordinator(
                async () =>
                {
                    shutdownCount++;
                    await releaseShutdown.Task;
                },
                _ => { },
                _ => { },
                exitCodes.Add);

            Assert.That(coordinator.TryRequestQuit(0, false), Is.True);
            Assert.That(coordinator.TryRequestQuit(42, false), Is.False);
            Assert.That(coordinator.TryRequestQuit(41, false), Is.False);
            releaseShutdown.TrySetResult();
            await AwaitWithTestTimeoutAsync(
                coordinator.Completion,
                "非零退出码协调器完成");

            Assert.That(shutdownCount, Is.EqualTo(1));
            Assert.That(exitCodes, Is.EqualTo(new[] { 42 }));
        }

        [Test]
        public async Task Player退出协调器即使同步关闭也应跨出当前回调栈再调用平台退出()
        {
            var requestReturned = false;
            var quitObservedAfterReturn = false;
            var coordinator = new FrameworkPlayerQuitCoordinator(
                () => UniTask.CompletedTask,
                _ => { },
                _ => { },
                _ => quitObservedAfterReturn = requestReturned);

            Assert.That(coordinator.TryRequestQuit(0, false), Is.True);
            Assert.That(quitObservedAfterReturn, Is.False);
            requestReturned = true;
            await AwaitWithTestTimeoutAsync(
                coordinator.Completion,
                "跨回调栈协调器完成");

            Assert.That(quitObservedAfterReturn, Is.True);
        }

        [Test]
        public async Task Player退出协调器冻结退出决策后应拒绝迟到的失败码升级()
        {
            var acceptedLateUpgrade = true;
            var exitCodes = new List<int>();
            FrameworkPlayerQuitCoordinator coordinator = null;
            coordinator = new FrameworkPlayerQuitCoordinator(
                () => UniTask.CompletedTask,
                _ => acceptedLateUpgrade = coordinator.TryRequestQuit(42, false),
                _ => { },
                exitCodes.Add);

            Assert.That(coordinator.TryRequestQuit(0, true), Is.True);
            await AwaitWithTestTimeoutAsync(
                coordinator.Completion,
                "退出决策冻结协调器完成");

            Assert.That(acceptedLateUpgrade, Is.False);
            Assert.That(exitCodes, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public async Task Player退出协调器平台退出失败时应上报并发布失败标记()
        {
            var markers = new List<string>();
            var failures = new List<Exception>();
            var coordinator = new FrameworkPlayerQuitCoordinator(
                () => UniTask.CompletedTask,
                markers.Add,
                failures.Add,
                _ => throw new InvalidOperationException("模拟平台退出失败。"));

            Assert.That(coordinator.TryRequestQuit(0, true), Is.True);
            InvalidOperationException failure = null;
            try
            {
                await AwaitWithTestTimeoutAsync(
                    coordinator.Completion,
                    "平台退出失败协调器完成");
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.Message, Is.EqualTo("模拟平台退出失败。"));
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(markers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.ShutdownReadyLogMarker,
                FrameworkSmokeContract.FailedLogMarker
                + " component=PlatformQuit errorType=InvalidOperationException",
            }));
            Assert.That(coordinator.IsCompleted, Is.True);
        }

        [TestCase("Windows", BuildTarget.StandaloneWindows64)]
        [TestCase("Android", BuildTarget.Android)]
        [TestCase("iOS", BuildTarget.iOS)]
        [TestCase("WebGL", BuildTarget.WebGL)]
        public void Stage3BuildTargetMappingIsDeterministic(
            string name,
            BuildTarget expected)
        {
            Assert.That(Stage3BuildTargetCatalog.Parse(name), Is.EqualTo(expected));
            Assert.That(Stage3BuildTargetCatalog.OrderedNames, Does.Contain(name));
        }

        [Test]
        public void SixPackageCatalogAndStrongRoutesAreDeterministic()
        {
            Assert.That(ResourcePackageCatalog.OrderedIds.Count, Is.EqualTo(6));
            Assert.That(
                ResourcePackageCatalog.OrderedIds
                    .Select(ResourcePackageCatalog.GetPackageName),
                Is.EqualTo(new[]
                {
                    "BootstrapPackage",
                    "CodePackage",
                    "ConfigPackage",
                    "LocalizationPackage",
                    "ContentPackage",
                    "PlatformPackage",
                }));

            var location = ResourcePackageCatalog.Route(
                new AssetId("localization:Tables/zh-CN/Framework"));
            Assert.That(location.PackageId, Is.EqualTo(ResourcePackageId.Localization));
            Assert.That(location.Address, Is.EqualTo("Tables/zh-CN/Framework"));
            Assert.Throws<ArgumentException>(() =>
                ResourcePackageCatalog.Route(new AssetId("裸地址")));
            Assert.Throws<ArgumentException>(() =>
                ResourcePackageCatalog.Route(new SceneId("unknown:Scene")));
        }

        [Test]
        public void DownloadPlanKeepsOldConstructorAndNormalizesOptionalTags()
        {
            var legacy = new ResourceDownloadPlan("ContentPackage", "v1", 1, 100);
            Assert.That(legacy.Tags, Is.Empty);

            var tagged = new ResourceDownloadPlan(
                "LocalizationPackage",
                "v2",
                2,
                200,
                new[] { "locale.zh-CN", "locale.shared", "locale.zh-CN" });
            Assert.That(tagged.Tags, Is.EqualTo(new[] { "locale.shared", "locale.zh-CN" }));
            var factoryPlan = ResourceDownloadPlan.ForTags(
                "LocalizationPackage",
                new[] { "locale.shared", "locale.en" });
            Assert.That(factoryPlan.PackageName, Is.EqualTo("LocalizationPackage"));
            Assert.That(factoryPlan.Version, Is.Empty);
            Assert.That(factoryPlan.Tags, Is.EqualTo(new[] { "locale.en", "locale.shared" }));
            Assert.Throws<ArgumentException>(() => new ResourceDownloadPlan(
                "LocalizationPackage",
                "v2",
                0,
                0,
                new[] { "locale.zh-CN;locale.en" }));
        }

        [TestCase(".")]
        [TestCase("..")]
        [TestCase("../escape")]
        [TestCase("..\\escape")]
        [TestCase("version/child")]
        [TestCase(" version ")]
        [TestCase("version-")]
        [TestCase("CON")]
        [TestCase("con.txt")]
        [TestCase("版本-v1")]
        public void 运行时资源包版本契约应在调用YooAsset前拒绝路径和非可移植值(
            string version)
        {
            Assert.Throws<ArgumentException>(() =>
                ResourcePackageVersionContract.RequireSafe(version));
            Assert.Throws<ArgumentException>(() =>
                new PackageUpdateRequest(ResourcePackageId.Content, version));
            Assert.Throws<ArgumentException>(() =>
                new ResourceDownloadPlan("ContentPackage", version, 0, 0));
            Assert.Throws<ArgumentException>(() =>
                new YooAssetRuntimeSettings(
                    ResourceRuntimeMode.Offline,
                    new PackageVersionLedger(),
                    builtInResourceVersion: version));
        }

        [Test]
        public void 非编辑器资源设置必须绑定构建清单内置版本()
        {
            Assert.Throws<ArgumentException>(() => new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                new PackageVersionLedger()));

            Assert.Throws<ArgumentException>(() => new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                new PackageVersionLedger(),
                builtInResourceVersion: " framework-v1 "));

            var settings = new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                new PackageVersionLedger(),
                builtInResourceVersion: "framework-v1");
            Assert.That(settings.BuiltInResourceVersion, Is.EqualTo("framework-v1"));
        }

        [Test]
        public void 离线请求版本必须与构建清单资源版本完全一致()
        {
            var settings = new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                new PackageVersionLedger(),
                builtInResourceVersion: "framework-v1");

            Assert.That(
                settings.ValidateRequestedBuiltInVersion("framework-v1"),
                Is.EqualTo("framework-v1"));
            Assert.Throws<InvalidDataException>(() =>
                settings.ValidateRequestedBuiltInVersion(" framework-v1 "));
            Assert.Throws<InvalidDataException>(() =>
                settings.ValidateRequestedBuiltInVersion("framework-v2"));
            Assert.Throws<InvalidDataException>(() =>
                settings.ValidateRequestedBuiltInVersion(string.Empty));
        }

        [Test]
        public void Offline代码加载失败即使账本存在历史版本也不得进入回滚()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "remote-v1");
            ledger.CommitStable(ResourcePackageId.Code, "remote-v2");
            var before = CaptureLedgerSnapshot(ledger);
            var settings = new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                ledger,
                builtInResourceVersion: "builtin-v3");
            var resources = new YooAssetResourceService(settings, new RecordingLogService());
            var loader = new HotUpdateRuntimeLoader(
                resources,
                new RecordingLogService(),
                new RecordingHybridClrRuntime());

            var failure = Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                await loader.InitializeAsync(
                    new MinimalGameContext(new RecordingLogService(), resources),
                    CancellationToken.None));

            Assert.That(resources.SupportsVersionSwitching, Is.False);
            Assert.That(failure.Operation, Is.EqualTo("Resource.LoadAsset"));
            Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
        }

        [Test]
        public void 清单回退候选依次包含当前上一稳定和构建内置版本()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "remote-v1");
            ledger.CommitStable(ResourcePackageId.Code, "remote-v2");
            var settings = new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                ledger,
                builtInResourceVersion: "builtin-v1");

            Assert.That(
                settings.GetFallbackManifestCandidates(ResourcePackageId.Code),
                Is.EqualTo(new[] { "remote-v2", "remote-v1", "builtin-v1" }));
            Assert.That(
                settings.GetFallbackManifestCandidates(ResourcePackageId.Config),
                Is.EqualTo(new[] { "builtin-v1" }));
        }

        [Test]
        public void 六包版本组合不完整时账本拒绝任何部分提交()
        {
            var ledger = new PackageVersionLedger();
            var initial = ResourcePackageCatalog.OrderedIds.ToDictionary(
                id => id,
                _ => "v1");
            ledger.CommitAtomic(initial);
            var before = CaptureLedgerSnapshot(ledger);
            var settings = new YooAssetRuntimeSettings(
                ResourceRuntimeMode.Offline,
                ledger,
                builtInResourceVersion: "builtin-v1");
            var incomplete = ResourcePackageCatalog.OrderedIds
                .Take(ResourcePackageCatalog.OrderedIds.Count - 1)
                .ToDictionary(id => id, _ => "v2");

            Assert.Throws<ArgumentException>(() =>
                settings.CommitCompletePackageVersions(incomplete));
            Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));

            var complete = ResourcePackageCatalog.OrderedIds.ToDictionary(
                id => id,
                _ => "v2");
            settings.CommitCompletePackageVersions(complete);
            Assert.That(
                ledger.Snapshot().Select(record => record.currentVersion),
                Is.All.EqualTo("v2"));
            Assert.That(
                ledger.Snapshot().Select(record => record.previousStableVersion),
                Is.All.EqualTo("v1"));
        }

        [TestCase(ResourceRuntimeMode.Offline, "builtin-v3", "")]
        [TestCase(ResourceRuntimeMode.Host, "remote-v2", "remote-v1")]
        [TestCase(ResourceRuntimeMode.Web, "remote-v2", "remote-v1")]
        public void 挂载内置包时只有离线模式覆盖已提交账本(
            ResourceRuntimeMode mode,
            string expectedCurrentVersion,
            string expectedPreviousVersion)
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var ledgerPath = Path.Combine(root, "versions.json");
                var ledger = new PackageVersionLedger(ledgerPath);
                ledger.CommitAtomic(ResourcePackageCatalog.OrderedIds.ToDictionary(
                    id => id,
                    _ => "remote-v1"));
                ledger.CommitAtomic(ResourcePackageCatalog.OrderedIds.ToDictionary(
                    id => id,
                    _ => "remote-v2"));
                var settings = new YooAssetRuntimeSettings(
                    mode,
                    ledger,
                    mode != ResourceRuntimeMode.Offline
                        ? "https://resource.example.invalid"
                        : string.Empty,
                    builtInResourceVersion: "builtin-v3");

                settings.CommitBuiltInBaselinePackageVersions(
                    ResourcePackageCatalog.OrderedIds.ToDictionary(
                        id => id,
                        _ => "builtin-v3"));

                var reloaded = new PackageVersionLedger(ledgerPath).Snapshot();
                Assert.That(
                    reloaded.Select(record => record.currentVersion),
                    Is.All.EqualTo(expectedCurrentVersion));
                Assert.That(
                    reloaded.Select(record => record.previousStableVersion),
                    Is.All.EqualTo(expectedPreviousVersion));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void 旧账本整组恢复当前版本并在下次变更时精确保存混合历史(bool uniformHistory)
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "versions.json");
                var ids = ResourcePackageCatalog.OrderedIds;
                var records = ids.Select(id =>
                    "{\"packageName\":\"" + ResourcePackageCatalog.GetPackageName(id)
                    + "\",\"currentVersion\":\"" + (id == ResourcePackageId.Code ? "v2" : "v1")
                    + "\",\"previousStableVersion\":\"" + (uniformHistory || id == ResourcePackageId.Code ? "v1" : "older") + "\"}");
                File.WriteAllText(path, "{\"schemaVersion\":1,\"packages\":[" + string.Join(",", records) + "]}");
                var original = File.ReadAllBytes(path);
                var ledger = new PackageVersionLedger(path);
                var settings = new YooAssetRuntimeSettings(
                    ResourceRuntimeMode.Host, ledger, "https://resource.example.invalid", builtInResourceVersion: "v1");
                var oldGroups = settings.GetStartupFallbackGroups().ToArray();
                Assert.That(oldGroups.Length, Is.EqualTo(uniformHistory ? 2 : 1));
                if (uniformHistory)
                {
                    Assert.That(oldGroups[1].Select(r => r.Version), Is.All.EqualTo("v1"));
                }

                var saved = oldGroups[0];
                Assert.That(saved.Select(r => r.Version),
                    Is.EqualTo(ids.Select(id => id == ResourcePackageId.Code ? "v2" : "v1")));
                ledger.CommitAtomic(saved.ToDictionary(r => r.PackageId, r => r.Version));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));

                ledger.CommitStable(ResourcePackageId.Content, "v3");
                var reloaded = new YooAssetRuntimeSettings(
                    ResourceRuntimeMode.Host, new PackageVersionLedger(path), "https://resource.example.invalid",
                    builtInResourceVersion: "v1");
                var groups = reloaded.GetStartupFallbackGroups().ToArray();
                Assert.That(groups.Length, Is.EqualTo(2));
                Assert.That(groups[0].Single(r => r.PackageId == ResourcePackageId.Content).Version, Is.EqualTo("v3"));
                Assert.That(groups[1].Select(r => r.Version), Is.EqualTo(saved.Select(r => r.Version)));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestCase("appVersion")]
        [TestCase("sha256")]
        [TestCase("cancel")]
        [TestCase("download")]
        public async Task 启动候选失败或取消时六包活动状态和稳定账本均可恢复(string failure)
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "versions.json");
                var ledger = new PackageVersionLedger(path);
                var backend = new RecordingUpdateBackend();
                var ids = ResourcePackageCatalog.OrderedIds;
                foreach (var id in ids)
                {
                    backend.SetActive(id, "v1");
                }

                var coordinator = new PackageUpdateCoordinator(backend, ledger);
                var settings = new YooAssetRuntimeSettings(
                    ResourceRuntimeMode.Host, ledger, "https://resource.example.invalid", builtInResourceVersion: "v1");
                var requests = ids.Select(id => new PackageUpdateRequest(id, "v2")).ToArray();
                var dll = new TextAsset("测试程序集");
                var metadata = new TextAsset("测试元数据");
                using var cancellation = new CancellationTokenSource();
                var verified = new List<string>();
                async UniTask VerifyCode(CancellationToken token)
                {
                    var version = backend.GetActiveVersion(ResourcePackageId.Code);
                    var candidate = CreateDescriptor(dll.bytes, metadata.bytes);
                    candidate.codeVersion = version;
                    if (version == "v3" && failure == "appVersion")
                    {
                        candidate.appVersion = Application.version + ".1";
                    }
                    if (version == "v3" && failure == "sha256")
                    {
                        candidate.files[0].sha256 = new string('0', 64);
                    }
                    var resources = new MemoryTextAssetResourceService();
                    resources.Add(HotUpdateEntryDescriptor.CodePackageDescriptorAddress,
                        new TextAsset(CodePackageDescriptorSerializer.Serialize(candidate)));
                    resources.Add("code:" + candidate.files[0].address, dll);
                    resources.Add("code:" + candidate.files[1].address, metadata);
                    try
                    {
                        var code = await VerifiedCodePackage.ReadAsync(resources.LoadAssetAsync<TextAsset>, version, token);
                        verified.Add(code.Descriptor.codeVersion);
                    }
                    finally
                    {
                        Assert.That(resources.ActiveLeaseCount, Is.Zero);
                    }
                    if (version == "v3" && failure == "cancel")
                    {
                        cancellation.Cancel();
                    }
                }

                Assert.That((await coordinator.UpdateAtomicAsync(requests, null, cancellation.Token, VerifyCode)).Succeeded,
                    Is.True);
                var before = File.ReadAllBytes(path);
                var candidateRequests = ids.Select(id => new PackageUpdateRequest(id, "v3")).ToArray();
                backend.FailedDownloadPackage = failure == "download" ? ResourcePackageId.Content : (ResourcePackageId?)null;
                if (failure == "cancel")
                {
                    try
                    {
                        await coordinator.UpdateAtomicAsync(candidateRequests, null, cancellation.Token, VerifyCode);
                        Assert.Fail("代码校验后收到取消时应终止启动事务。");
                    }
                    catch (OperationCanceledException exception)
                    {
                        Assert.That(exception.CancellationToken, Is.EqualTo(cancellation.Token));
                    }
                }
                else
                {
                    var result = await coordinator.UpdateAtomicAsync(candidateRequests, null, cancellation.Token, VerifyCode);
                    Assert.That(result.Succeeded, Is.False);
                    Assert.That(result.RolledBack, Is.True);
                    if (failure != "download")
                    {
                        Assert.That(result.FailedPackage, Is.EqualTo(ResourcePackageId.Code));
                        Assert.That(result.Failure, Is.TypeOf<FrameworkOperationException>());
                        Assert.That(((FrameworkOperationException)result.Failure).Operation, Is.EqualTo("HotUpdate.Load"));
                    }
                }

                Assert.That(ids.Select(backend.GetActiveVersion), Is.All.EqualTo("v2"));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                foreach (var id in ids)
                {
                    backend.SetActive(id, "v1");
                }
                backend.FailedDownloadPackage = null;
                var fallback = settings.GetStartupFallbackGroups().First();
                Assert.That((await coordinator.UpdateAtomicAsync(fallback, null, CancellationToken.None, VerifyCode)).Succeeded,
                    Is.True);
                Assert.That(verified.Last(), Is.EqualTo("v2"));
                Assert.That(ids.Select(backend.GetActiveVersion), Is.All.EqualTo("v2"));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void VersionLedgerPersistsCurrentAndPreviousStablePointers()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitStable(ResourcePackageId.Code, "code-v1");
                ledger.CommitStable(ResourcePackageId.Code, "code-v2");

                var reloaded = new PackageVersionLedger(path).Get(ResourcePackageId.Code);
                Assert.That(reloaded.currentVersion, Is.EqualTo("code-v2"));
                Assert.That(reloaded.previousStableVersion, Is.EqualTo("code-v1"));
                Assert.That(
                    new PackageVersionLedger(path).IsProtected(ResourcePackageId.Code, "code-v1"),
                    Is.True);
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void 版本账本原子提交落盘失败后内存快照保持不变()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "ledger", "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitAtomic(new Dictionary<ResourcePackageId, string>
                {
                    { ResourcePackageId.Code, "code-v1" },
                    { ResourcePackageId.Config, "config-v1" },
                });
                var before = CaptureLedgerSnapshot(ledger);
                BlockLedgerParentDirectory(path);

                Assert.Throws<IOException>(() => ledger.CommitAtomic(
                    new Dictionary<ResourcePackageId, string>
                    {
                        { ResourcePackageId.Code, "code-v2" },
                        { ResourcePackageId.Config, "config-v2" },
                    }));

                Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void Offline权威替换落盘失败后内存快照保持不变()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "ledger", "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitAtomic(ResourcePackageCatalog.OrderedIds.ToDictionary(
                    id => id,
                    _ => "remote-v1"));
                var before = CaptureLedgerSnapshot(ledger);
                BlockLedgerParentDirectory(path);

                Assert.Throws<IOException>(() => ledger.ReplaceAuthoritative(
                    ResourcePackageCatalog.OrderedIds.ToDictionary(
                        id => id,
                        _ => "builtin-v2")));
                Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void 版本账本加载应拒绝不安全清单版本且不创建部分状态()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitAtomic(ResourcePackageCatalog.OrderedIds.ToDictionary(
                    id => id,
                    _ => "safe-v1"));
                File.WriteAllText(
                    path,
                    File.ReadAllText(path, Encoding.UTF8)
                        .Replace("safe-v1", "../escape"),
                    new UTF8Encoding(false));

                Assert.Throws<InvalidDataException>(() => new PackageVersionLedger(path));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void 版本账本标记回滚落盘失败后内存快照保持不变()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "ledger", "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitStable(ResourcePackageId.Code, "code-v1");
                ledger.CommitStable(ResourcePackageId.Code, "code-v2");
                var before = CaptureLedgerSnapshot(ledger);
                BlockLedgerParentDirectory(path);

                Assert.Throws<IOException>(() => ledger.MarkRollback(ResourcePackageId.Code));

                Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void CachePruningNeverDeletesCurrentOrPreviousStableVersion()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var ledger = new PackageVersionLedger();
                ledger.CommitStable(ResourcePackageId.Content, "v1");
                ledger.CommitStable(ResourcePackageId.Content, "v2");
                foreach (var version in new[] { "v1", "v2", "v3" })
                {
                    Directory.CreateDirectory(Path.Combine(root, version));
                }

                var deleted = new PackageCacheRetentionPolicy(ledger)
                    .PruneVersionDirectories(ResourcePackageId.Content, root);
                Assert.That(deleted, Is.EqualTo(new[] { "v3" }));
                Assert.That(Directory.Exists(Path.Combine(root, "v1")), Is.True);
                Assert.That(Directory.Exists(Path.Combine(root, "v2")), Is.True);
                Assert.That(Directory.Exists(Path.Combine(root, "v3")), Is.False);
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public async Task AtomicUpdateCommitsOnlyAfterEveryPackageWasVerified()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitAtomic(new Dictionary<ResourcePackageId, string>
            {
                { ResourcePackageId.Code, "v1" },
                { ResourcePackageId.Config, "v1" },
            });
            var backend = new RecordingUpdateBackend();
            backend.SetActive(ResourcePackageId.Code, "v1");
            backend.SetActive(ResourcePackageId.Config, "v1");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);
            var result = await coordinator.UpdateAtomicAsync(
                new[]
                {
                    new PackageUpdateRequest(ResourcePackageId.Code, "v2"),
                    new PackageUpdateRequest(ResourcePackageId.Config, "v2"),
                },
                null,
                CancellationToken.None);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.EqualTo("v2"));
            Assert.That(ledger.Get(ResourcePackageId.Code).previousStableVersion, Is.EqualTo("v1"));
            Assert.That(ledger.Get(ResourcePackageId.Config).currentVersion, Is.EqualTo("v2"));
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:v2",
                "verify:Code",
                "activate:Config:v2",
                "verify:Config",
            }));
        }

        [Test]
        public void 网页端内置清单精确映射到流式资源且普通文件仍使用内容分发网络()
        {
            const string packageName = "CodePackage";
            const string builtInVersion = "builtin-v1";
            const string builtInRoot =
                "https://localhost/StreamingAssets/yoo/CodePackage";
            var remoteServices = (YooAsset.IRemoteServices)new YooAssetRemoteServices(
                "https://primary.example.invalid/content",
                "https://fallback.example.invalid/content",
                packageName,
                builtInVersion,
                builtInRoot);
            var hashFileName = YooAsset.YooAssetSettingsData.GetPackageHashFileName(
                packageName,
                builtInVersion);
            var manifestFileName = YooAsset.YooAssetSettingsData.GetManifestBinaryFileName(
                packageName,
                builtInVersion);

            Assert.That(
                remoteServices.GetRemoteMainURL(hashFileName),
                Is.EqualTo($"{builtInRoot}/{hashFileName}"));
            Assert.That(
                remoteServices.GetRemoteFallbackURL(hashFileName),
                Is.EqualTo($"{builtInRoot}/{hashFileName}"));
            Assert.That(
                remoteServices.GetRemoteMainURL(manifestFileName),
                Is.EqualTo($"{builtInRoot}/{manifestFileName}"));
            Assert.That(
                remoteServices.GetRemoteFallbackURL('/' + manifestFileName),
                Is.EqualTo($"{builtInRoot}/{manifestFileName}"));
            Assert.That(
                remoteServices.GetRemoteMainURL("bundles/code.bundle"),
                Is.EqualTo("https://primary.example.invalid/content/bundles/code.bundle"));
            Assert.That(
                remoteServices.GetRemoteFallbackURL(hashFileName + ".backup"),
                Is.EqualTo(
                    "https://fallback.example.invalid/content/"
                    + hashFileName
                    + ".backup"));
        }

        [Test]
        public async Task AtomicUpdateFailureRestoresEverySwitchedManifestAndKeepsLedger()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitAtomic(new Dictionary<ResourcePackageId, string>
            {
                { ResourcePackageId.Code, "v1" },
                { ResourcePackageId.Config, "v1" },
            });
            var backend = new RecordingUpdateBackend
            {
                FailedDownloadPackage = ResourcePackageId.Config,
            };
            backend.SetActive(ResourcePackageId.Code, "v1");
            backend.SetActive(ResourcePackageId.Config, "v1");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);
            var result = await coordinator.UpdateAtomicAsync(
                new[]
                {
                    new PackageUpdateRequest(ResourcePackageId.Code, "v2"),
                    new PackageUpdateRequest(ResourcePackageId.Config, "v2"),
                },
                null,
                CancellationToken.None);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.RolledBack, Is.True);
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.EqualTo("v1"));
            Assert.That(ledger.Get(ResourcePackageId.Config).currentVersion, Is.EqualTo("v1"));
            Assert.That(backend.Events, Does.Contain("activate:Config:v1"));
            Assert.That(backend.Events, Does.Contain("activate:Code:v1"));
        }

        [Test]
        public void 原子更新取消时等待补偿完成后再传播取消()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "v1");
            var backend = new RecordingUpdateBackend
            {
                CancelDownloadPackage = ResourcePackageId.Code,
            };
            backend.SetActive(ResourcePackageId.Code, "v1");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await coordinator.UpdateAtomicAsync(
                    new[] { new PackageUpdateRequest(ResourcePackageId.Code, "v2") },
                    null,
                    CancellationToken.None));

            Assert.That(backend.GetActiveVersion(ResourcePackageId.Code), Is.EqualTo("v1"));
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.EqualTo("v1"));
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:v2",
                "verify:Code",
                "activate:Code:v1",
            }));
        }

        [Test]
        public async Task 原子更新取消且补偿失败时不得伪报可用状态()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "v1");
            var backend = new RecordingUpdateBackend
            {
                CancelDownloadPackage = ResourcePackageId.Code,
                FailedActivationPackage = ResourcePackageId.Code,
                FailedActivationVersion = "v1",
            };
            backend.SetActive(ResourcePackageId.Code, "v1");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            var result = await coordinator.UpdateAtomicAsync(
                new[] { new PackageUpdateRequest(ResourcePackageId.Code, "v2") },
                null,
                CancellationToken.None);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.RolledBack, Is.False);
            Assert.That(result.Failure, Is.TypeOf<OperationCanceledException>());
            Assert.That(backend.GetActiveVersion(ResourcePackageId.Code), Is.EqualTo("v2"));
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.EqualTo("v1"));
        }

        [Test]
        public async Task 未激活基线为空时远端失败不得伪报已经回滚()
        {
            var ledger = new PackageVersionLedger();
            var backend = new RecordingUpdateBackend
            {
                FailedDownloadPackage = ResourcePackageId.Config,
            };
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            var result = await coordinator.UpdateAtomicAsync(
                new[]
                {
                    new PackageUpdateRequest(ResourcePackageId.Code, "remote-v2"),
                    new PackageUpdateRequest(ResourcePackageId.Config, "remote-v2"),
                },
                null,
                CancellationToken.None);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.RolledBack, Is.False);
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.Empty);
            Assert.That(ledger.Get(ResourcePackageId.Config).currentVersion, Is.Empty);
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:remote-v2",
                "verify:Code",
                "activate:Config:remote-v2",
                "verify:Config",
            }));
        }

        [Test]
        public async Task ExplicitRollbackActivatesPreviousVersionBeforeSwappingPointers()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "v1");
            ledger.CommitStable(ResourcePackageId.Code, "v2");
            var backend = new RecordingUpdateBackend();
            backend.SetActive(ResourcePackageId.Code, "v2");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            await coordinator.RollbackAsync(ResourcePackageId.Code, CancellationToken.None);

            Assert.That(backend.GetActiveVersion(ResourcePackageId.Code), Is.EqualTo("v1"));
            Assert.That(ledger.Get(ResourcePackageId.Code).currentVersion, Is.EqualTo("v1"));
            Assert.That(ledger.Get(ResourcePackageId.Code).previousStableVersion, Is.EqualTo("v2"));
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:v1",
                "verify:Code",
            }));
        }

        [Test]
        public void 显式回滚下载失败时恢复原活动清单且账本不变()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "v1");
            ledger.CommitStable(ResourcePackageId.Code, "v2");
            var before = CaptureLedgerSnapshot(ledger);
            var backend = new RecordingUpdateBackend
            {
                FailedDownloadPackage = ResourcePackageId.Code,
            };
            backend.SetActive(ResourcePackageId.Code, "v2");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await coordinator.RollbackAsync(
                    ResourcePackageId.Code,
                    CancellationToken.None));

            Assert.That(backend.GetActiveVersion(ResourcePackageId.Code), Is.EqualTo("v2"));
            Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:v1",
                "verify:Code",
                "activate:Code:v2",
            }));
        }

        [Test]
        public void 账本回滚写入失败时恢复原活动清单且账本不变()
        {
            var root = CreateTemporaryDirectory();
            try
            {
                var path = Path.Combine(root, "ledger", "versions.json");
                var ledger = new PackageVersionLedger(path);
                ledger.CommitStable(ResourcePackageId.Code, "v1");
                ledger.CommitStable(ResourcePackageId.Code, "v2");
                var before = CaptureLedgerSnapshot(ledger);
                BlockLedgerParentDirectory(path);
                var backend = new RecordingUpdateBackend();
                backend.SetActive(ResourcePackageId.Code, "v2");
                var coordinator = new PackageUpdateCoordinator(backend, ledger);

                Assert.ThrowsAsync<IOException>(async () =>
                    await coordinator.RollbackAsync(
                        ResourcePackageId.Code,
                        CancellationToken.None));

                Assert.That(
                    backend.GetActiveVersion(ResourcePackageId.Code),
                    Is.EqualTo("v2"));
                Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
                Assert.That(backend.Events, Is.EqualTo(new[]
                {
                    "activate:Code:v1",
                    "verify:Code",
                    "activate:Code:v2",
                }));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [Test]
        public void 显式回滚失败且原清单恢复失败时抛出聚合异常()
        {
            var ledger = new PackageVersionLedger();
            ledger.CommitStable(ResourcePackageId.Code, "v1");
            ledger.CommitStable(ResourcePackageId.Code, "v2");
            var before = CaptureLedgerSnapshot(ledger);
            var backend = new RecordingUpdateBackend
            {
                FailedDownloadPackage = ResourcePackageId.Code,
                FailedActivationPackage = ResourcePackageId.Code,
                FailedActivationVersion = "v2",
            };
            backend.SetActive(ResourcePackageId.Code, "v2");
            var coordinator = new PackageUpdateCoordinator(backend, ledger);

            var failure = Assert.ThrowsAsync<AggregateException>(async () =>
                await coordinator.RollbackAsync(
                    ResourcePackageId.Code,
                    CancellationToken.None));

            Assert.That(failure.InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(failure.InnerExceptions[0], Is.TypeOf<InvalidDataException>());
            Assert.That(failure.InnerExceptions[1], Is.TypeOf<InvalidOperationException>());
            Assert.That(backend.GetActiveVersion(ResourcePackageId.Code), Is.EqualTo("v1"));
            Assert.That(CaptureLedgerSnapshot(ledger), Is.EqualTo(before));
            Assert.That(backend.Events, Is.EqualTo(new[]
            {
                "activate:Code:v1",
                "verify:Code",
                "activate:Code:v2",
            }));
        }

        [Test]
        public void BadHashIsRejectedBeforeAnyAssemblyCanBeLoaded()
        {
            var dll = new byte[] { 1, 2, 3, 4 };
            var descriptor = CreateDescriptor(dll, new byte[] { 5, 6 });
            dll[0] = 9;
            var files = new Dictionary<string, byte[]>
            {
                { descriptor.files[0].address, dll },
                { descriptor.files[1].address, new byte[] { 5, 6 } },
            };

            Assert.Throws<InvalidDataException>(() =>
                CodePackageValidator.ValidateContent(descriptor, files));
        }

        [Test]
        public void WrongFileKindAndTraversalPathAreRejected()
        {
            var descriptor = CreateDescriptor(new byte[] { 1 }, new byte[] { 2 });
            descriptor.files[0].kind = CodePackageFileKind.AotMetadata;
            Assert.Throws<InvalidDataException>(() =>
                CodePackageValidator.ValidateShape(descriptor));

            descriptor = CreateDescriptor(new byte[] { 1 }, new byte[] { 2 });
            descriptor.files[0].relativePath = "../outside.dll.bytes";
            Assert.Throws<InvalidDataException>(() =>
                CodePackageValidator.ValidateShape(descriptor));
        }

        [Test]
        public void 本机授权与表现实现元数据不得进入CodePackage()
        {
            foreach (string assemblyName in new[]
                     {
                         "DOTween",
                         "DOTweenPro",
                         "DOTween.Modules",
                         "DemiLib",
                         "Assembly-CSharp-firstpass",
                         "UniTask.DOTween",
                         "TGF.Game.Presentation.AOT",
                     })
            {
                var descriptor = CreateDescriptor(new byte[] { 1 }, new byte[] { 2 });
                string address = $"metadata/{assemblyName}.dll";
                descriptor.files[1].address = address;
                descriptor.files[1].relativePath = address + ".bytes";
                descriptor.metadataAddresses[0] = address;
                descriptor.aotMetadataFingerprintSha256 =
                    CodePackageValidator.ComputeAotMetadataFingerprint(descriptor.files);

                InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                    CodePackageValidator.ValidateShape(descriptor));
                Assert.That(exception.Message, Does.Contain(assemblyName));
                Assert.That(
                    CodePackageValidator.IsLocalOnlyAotMetadataAssembly(assemblyName),
                    Is.True);
            }
        }

        [Test]
        public void BadTopologyAndUnknownDependencyAreRejected()
        {
            var cycle = new[]
            {
                AssemblyDescriptor("A", "B"),
                AssemblyDescriptor("B", "A"),
            };
            Assert.Throws<InvalidDataException>(() =>
                CodePackageValidator.TopologicalSort(cycle));

            var missing = new[] { AssemblyDescriptor("A", "Missing") };
            Assert.Throws<InvalidDataException>(() =>
                CodePackageValidator.TopologicalSort(missing));
        }

        [Test]
        public void TopologySortIsStableAndLoadsDependenciesFirst()
        {
            var sorted = CodePackageValidator.TopologicalSort(new[]
            {
                AssemblyDescriptor("Entry", "Gameplay", "UI"),
                AssemblyDescriptor("UI", "Common"),
                AssemblyDescriptor("Gameplay", "Common"),
                AssemblyDescriptor("Common"),
            });
            Assert.That(
                sorted.Select(assembly => assembly.assemblyName),
                Is.EqualTo(new[] { "Common", "Gameplay", "UI", "Entry" }));
        }

        [Test]
        public async Task RuntimeLoaderValidatesAllFilesAndLoadsMetadataBeforeAssemblies()
        {
            var fakeDll = new TextAsset("真实程序集字节由测试适配器替代");
            var fakeMetadata = new TextAsset("AOT 元数据");
            var descriptor = CreateDescriptor(fakeDll.bytes, fakeMetadata.bytes);
            var resources = new MemoryTextAssetResourceService();
            resources.Add(
                HotUpdateEntryDescriptor.CodePackageDescriptorAddress,
                new TextAsset(CodePackageDescriptorSerializer.Serialize(descriptor)));
            resources.Add("code:" + descriptor.files[0].address, fakeDll);
            resources.Add("code:" + descriptor.files[1].address, fakeMetadata);
            await resources.InitializeAsync(CancellationToken.None);

            var runtime = new RecordingHybridClrRuntime();
            var log = new RecordingLogService();
            var loader = new HotUpdateRuntimeLoader(resources, log, runtime);
            await loader.InitializeAsync(new MinimalGameContext(log, resources), CancellationToken.None);

            Assert.That(runtime.Events, Is.EqualTo(new[] { "metadata", "assembly" }));
            Assert.That(loader.Entry, Is.TypeOf<FrameworkHotUpdateEntry>());
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await loader.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task RuntimeLoader入口关闭失败后仍应清空全部运行状态()
        {
            var resources = new MemoryTextAssetResourceService();
            var loader = new HotUpdateRuntimeLoader(
                resources,
                new RecordingLogService(),
                new RecordingHybridClrRuntime());
            SetPrivateProperty(loader, nameof(loader.Entry), new FailingShutdownHotUpdateEntry());
            SetPrivateProperty(loader, nameof(loader.LoadedCodeVersion), "test-v1");
            SetPrivateProperty(loader, nameof(loader.IsInitialized), true);

            InvalidOperationException failure = null;
            try
            {
                await loader.ShutdownAsync(CancellationToken.None);
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(loader.Entry, Is.Null);
            Assert.That(loader.LoadedCodeVersion, Is.Empty);
            Assert.That(loader.IsInitialized, Is.False);
        }

        [Test]
        public async Task RuntimeLoader入口初始化与回滚同时失败时应保留双重原因并清空状态()
        {
            var fakeDll = new TextAsset("测试程序集字节");
            var fakeMetadata = new TextAsset("测试元数据字节");
            CodePackageDescriptor descriptor = CreateDescriptor(
                fakeDll.bytes,
                fakeMetadata.bytes);

            var resources = new MemoryTextAssetResourceService();
            resources.Add(
                HotUpdateEntryDescriptor.CodePackageDescriptorAddress,
                new TextAsset(CodePackageDescriptorSerializer.Serialize(descriptor)));
            resources.Add("code:" + descriptor.files[0].address, fakeDll);
            resources.Add("code:" + descriptor.files[1].address, fakeMetadata);
            await resources.InitializeAsync(CancellationToken.None);
            var loader = new HotUpdateRuntimeLoader(
                resources,
                new RecordingLogService(),
                new RecordingHybridClrRuntime(),
                entryFactory: _ => new InitializeAndShutdownFailingEntry());

            FrameworkOperationException failure = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await loader.InitializeAsync(
                    new MinimalGameContext(new RecordingLogService(), resources),
                    CancellationToken.None));

            Assert.That(failure.InnerException, Is.TypeOf<AggregateException>());
            var aggregate = (AggregateException)failure.InnerException;
            Assert.That(aggregate.InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(
                aggregate.InnerExceptions[0].Message,
                Is.EqualTo("模拟热更新入口初始化失败。"));
            Assert.That(
                aggregate.InnerExceptions[1].Message,
                Is.EqualTo("模拟热更新入口回滚失败。"));
            Assert.That(loader.Entry, Is.Null);
            Assert.That(loader.LoadedCodeVersion, Is.Empty);
            Assert.That(loader.IsInitialized, Is.False);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task RuntimeLoader关闭取消后应使用无取消令牌完成入口清理并清空状态()
        {
            var resources = new MemoryTextAssetResourceService();
            var loader = new HotUpdateRuntimeLoader(
                resources,
                new RecordingLogService(),
                new RecordingHybridClrRuntime());
            var entry = new CancellationThenSuccessHotUpdateEntry();
            SetPrivateProperty(loader, nameof(loader.Entry), entry);
            SetPrivateProperty(loader, nameof(loader.LoadedCodeVersion), "test-v1");
            SetPrivateProperty(loader, nameof(loader.IsInitialized), true);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            OperationCanceledException failure = null;
            try
            {
                await loader.ShutdownAsync(cancellation.Token);
            }
            catch (OperationCanceledException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(entry.CancelledShutdownCount, Is.EqualTo(1));
            Assert.That(entry.CompletedShutdownCount, Is.EqualTo(1));
            Assert.That(loader.Entry, Is.Null);
            Assert.That(loader.LoadedCodeVersion, Is.Empty);
            Assert.That(loader.IsInitialized, Is.False);
        }

        [Test]
        public async Task RuntimeLoaderRejectsDifferentPlayerVersionBeforeLoadingMetadata()
        {
            var fakeDll = new TextAsset("程序集字节");
            var fakeMetadata = new TextAsset("元数据字节");
            var descriptor = CreateDescriptor(fakeDll.bytes, fakeMetadata.bytes);
            descriptor.appVersion = Application.version + "-不兼容";
            var resources = new MemoryTextAssetResourceService();
            resources.Add(
                HotUpdateEntryDescriptor.CodePackageDescriptorAddress,
                new TextAsset(CodePackageDescriptorSerializer.Serialize(descriptor)));
            await resources.InitializeAsync(CancellationToken.None);
            var runtime = new RecordingHybridClrRuntime();
            var log = new RecordingLogService();
            var loader = new HotUpdateRuntimeLoader(resources, log, runtime);

            FrameworkOperationException failure = null;
            try
            {
                await loader.InitializeAsync(
                    new MinimalGameContext(log, resources),
                    CancellationToken.None);
            }
            catch (FrameworkOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(runtime.Events, Is.Empty);
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public void GeneratedYooAssetSettingContainsSixPackagesAndLocaleGroups()
        {
            Stage3YooAssetProjectGenerator.ValidateGeneratedSetting();
            var runtimeSettingGuids = AssetDatabase.FindAssets("t:YooAssetSettings");
            Assert.That(runtimeSettingGuids, Has.Length.EqualTo(1));
            Assert.That(
                AssetDatabase.GUIDToAssetPath(runtimeSettingGuids[0]),
                Is.EqualTo(Stage3YooAssetProjectGenerator.RuntimeSettingAssetPath));
            var localization = AssetBundleCollectorSettingData.Setting.Packages.Single(
                package => package.PackageName == ResourcePackageCatalog.LocalizationPackageName);
            Assert.That(
                localization.Groups.Select(group => group.GroupName),
                Does.Contain("Locale.Shared"));
            Assert.That(
                localization.Groups.SelectMany(group => group.Collectors)
                    .Single(collector => collector.CollectPath.EndsWith("/zh-CN", StringComparison.Ordinal))
                    .AssetTags,
                Does.Contain("locale.zh-CN"));
            Assert.That(
                Stage3YooAssetBuildGate.GetBuildinCopyTags(ResourcePackageId.Localization),
                Is.EqualTo("locale.shared;locale.zh-CN"));
            Assert.That(
                Stage3YooAssetBuildGate.GetBuildinCopyOption(ResourcePackageId.Localization),
                Is.EqualTo(EBuildinFileCopyOption.ClearAndCopyByTags));
            Assert.That(
                Stage3YooAssetBuildGate.GetBuildinCopyOption(ResourcePackageId.Code),
                Is.EqualTo(EBuildinFileCopyOption.ClearAndCopyAll));
            Assert.That(
                ResourcePackageCatalog.OrderedIds
                    .Where(id => id != ResourcePackageId.Localization)
                    .Select(Stage3YooAssetBuildGate.GetBuildinCopyOption),
                Is.All.EqualTo(EBuildinFileCopyOption.ClearAndCopyAll));
        }

        [Test]
        public void 已生成代码包清单与磁盘有效载荷严格闭合()
        {
            var descriptorPath = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                Stage3CodePackageBuilder.CodePackageRoot,
                "manifest",
                "code-package.json"));
            var descriptor = CodePackageDescriptorSerializer.Deserialize(
                File.ReadAllText(descriptorPath));

            Assert.DoesNotThrow(() =>
                Stage3CodePackageBuilder.ValidateGeneratedClosure(descriptor));
        }

        [Test]
        public void HybridClr安装门必须要求DOTweenAOT本机激活()
        {
            string generatedAdapter = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "TGFLocalLicensed",
                "DOTween",
                "DotweenPresentationTweenService.Generated.cs"));
            if (File.Exists(generatedAdapter))
            {
                Assert.DoesNotThrow(Stage3HybridClrGate.ValidateInstallation);
                return;
            }

            UnityEditor.Build.BuildFailedException exception =
                Assert.Throws<UnityEditor.Build.BuildFailedException>(
                    Stage3HybridClrGate.ValidateInstallation);
            Assert.That(exception.Message, Does.Contain("DOTween AOT"));
        }

        [Test]
        public void HybridClr生成门必须要求三个非空DOTweenAOT程序集()
        {
            string root = CreateTemporaryDirectory();
            try
            {
                UnityEditor.Build.BuildFailedException missing =
                    Assert.Throws<UnityEditor.Build.BuildFailedException>(() =>
                        Stage3HybridClrGate.ValidateDotweenAotOutput(root));
                Assert.That(missing.Message, Does.Contain("DOTween.dll"));
                Assert.That(missing.Message, Does.Contain("DOTweenPro.dll"));
                Assert.That(missing.Message, Does.Contain("TGF.Game.Presentation.AOT.dll"));

                foreach (string fileName in new[]
                         {
                             "DOTween.dll",
                             "DOTweenPro.dll",
                             "TGF.Game.Presentation.AOT.dll",
                         })
                {
                    File.WriteAllBytes(Path.Combine(root, fileName), Array.Empty<byte>());
                }

                UnityEditor.Build.BuildFailedException empty =
                    Assert.Throws<UnityEditor.Build.BuildFailedException>(() =>
                        Stage3HybridClrGate.ValidateDotweenAotOutput(root));
                Assert.That(empty.Message, Does.Contain("DOTween.dll"));

                foreach (string fileName in new[]
                         {
                             "DOTween.dll",
                             "DOTweenPro.dll",
                             "TGF.Game.Presentation.AOT.dll",
                         })
                {
                    File.WriteAllBytes(Path.Combine(root, fileName), new byte[] { 1 });
                }

                Assert.DoesNotThrow(() => Stage3HybridClrGate.ValidateDotweenAotOutput(root));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        private static async UniTask AwaitWithTestTimeoutAsync(
            UniTask operation,
            string operationName)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                try
                {
                    await operation.AttachExternalCancellation(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    throw new AssertionException($"测试异步操作超时：{operationName}。");
                }
            }
        }

        private static CodePackageDescriptor CreateDescriptor(byte[] dll, byte[] metadata)
        {
            var dllAddress = "assemblies/TGF.Game.HotUpdate.Entry.dll";
            var metadataAddress = "metadata/System.dll";
            var descriptor = new CodePackageDescriptor
            {
                appVersion = Application.version,
                codeVersion = "test-v1",
                target = UnityEditor.BuildTarget.StandaloneWindows64.ToString(),
                unityVersion = Application.unityVersion,
                hybridClrVersion = "8.14.1",
                files = new[]
                {
                    new CodePackageFileDescriptor
                    {
                        address = dllAddress,
                        relativePath = dllAddress + ".bytes",
                        sha256 = Sha256Utility.Compute(dll),
                        size = dll.LongLength,
                        kind = CodePackageFileKind.HotUpdateAssembly,
                    },
                    new CodePackageFileDescriptor
                    {
                        address = metadataAddress,
                        relativePath = metadataAddress + ".bytes",
                        sha256 = Sha256Utility.Compute(metadata),
                        size = metadata.LongLength,
                        kind = CodePackageFileKind.AotMetadata,
                    },
                },
                assemblies = new[]
                {
                    new HotUpdateAssemblyDescriptor
                    {
                        assemblyName = HotUpdateEntryDescriptor.AssemblyName,
                        dllAddress = dllAddress,
                        dependencies = Array.Empty<string>(),
                    },
                },
                metadataAddresses = new[] { metadataAddress },
            };
            descriptor.aotMetadataFingerprintSha256 =
                CodePackageValidator.ComputeAotMetadataFingerprint(descriptor.files);
            return descriptor;
        }

        private static HotUpdateAssemblyDescriptor AssemblyDescriptor(
            string name,
            params string[] dependencies)
        {
            return new HotUpdateAssemblyDescriptor
            {
                assemblyName = name,
                dllAddress = "unused/" + name,
                dependencies = dependencies,
            };
        }

        private static void SetPrivateProperty<T>(object target, string propertyName, T value)
        {
            PropertyInfo property = target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, $"缺少待设置属性：{propertyName}。");
            property.SetValue(target, value);
        }

        private static string CreateTemporaryDirectory()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "TGF-Stage3-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static string[] CaptureLedgerSnapshot(PackageVersionLedger ledger)
        {
            return ledger.Snapshot()
                .Select(record => string.Join(
                    "|",
                    record.packageName,
                    record.currentVersion,
                    record.previousStableVersion))
                .ToArray();
        }

        private static void BlockLedgerParentDirectory(string ledgerPath)
        {
            var directory = Path.GetDirectoryName(ledgerPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("账本测试路径缺少父目录。");
            }

            Directory.Delete(directory, true);
            File.WriteAllText(directory, "阻断父目录创建", new UTF8Encoding(false));
        }

        private static void DeleteTemporaryDirectory(string path)
        {
            var resolved = Path.GetFullPath(path);
            var temporaryRoot = Path.GetFullPath(Path.GetTempPath());
            if (!resolved.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("拒绝清理系统临时目录之外的测试路径。");
            }

            if (Directory.Exists(resolved))
            {
                Directory.Delete(resolved, true);
            }
        }

        private sealed class RecordingUpdateBackend : IPackageUpdateBackend
        {
            public readonly List<string> Events = new List<string>();
            private readonly Dictionary<ResourcePackageId, string> activeVersions =
                new Dictionary<ResourcePackageId, string>();

            public ResourcePackageId? FailedDownloadPackage { get; set; }

            public ResourcePackageId? CancelDownloadPackage { get; set; }

            public ResourcePackageId? FailedActivationPackage { get; set; }

            public string FailedActivationVersion { get; set; }

            public void SetActive(ResourcePackageId packageId, string version)
            {
                activeVersions[packageId] = version;
            }

            public string GetActiveVersion(ResourcePackageId packageId)
            {
                return activeVersions.TryGetValue(packageId, out var version)
                    ? version
                    : string.Empty;
            }

            public UniTask ActivateManifestAsync(
                ResourcePackageId packageId,
                string version,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                Events.Add($"activate:{packageId}:{version}");
                if (FailedActivationPackage == packageId
                    && string.Equals(
                        FailedActivationVersion,
                        version,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("模拟清单激活失败。");
                }

                activeVersions[packageId] = version;
                return UniTask.CompletedTask;
            }

            public UniTask DownloadAndVerifyAsync(
                ResourcePackageId packageId,
                IProgress<float> progress,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                Events.Add($"verify:{packageId}");
                if (CancelDownloadPackage == packageId)
                {
                    throw new OperationCanceledException(
                        "模拟下载期间收到取消。",
                        new CancellationToken(true));
                }

                if (FailedDownloadPackage == packageId)
                {
                    throw new InvalidDataException("模拟下载校验失败。");
                }

                progress?.Report(1f);
                return UniTask.CompletedTask;
            }
        }

        private sealed class RecordingGameplayRule : IGameplayRule
        {
            private readonly List<string> events;
            private readonly bool failOnEnter;

            public RecordingGameplayRule(
                string ruleId,
                List<string> events,
                bool failOnEnter = false)
            {
                RuleId = ruleId;
                this.events = events;
                this.failOnEnter = failOnEnter;
            }

            public string RuleId { get; }

            public void Enter(GameplaySessionDescriptor session)
            {
                events.Add($"enter:{RuleId}:{session.SessionId}");
                if (failOnEnter)
                {
                    throw new InvalidOperationException("模拟规则启动失败。");
                }
            }

            public void Tick(GameplayFrame frame)
            {
                events.Add($"tick:{RuleId}:{frame.Sequence}");
            }

            public void Exit(GameplayStopReason reason)
            {
                events.Add($"exit:{RuleId}:{reason}");
            }
        }

        private sealed class RecordingHybridClrRuntime : IHybridClrRuntimeAdapter
        {
            public readonly List<string> Events = new List<string>();

            public void LoadAotMetadata(string address, byte[] bytes)
            {
                Events.Add("metadata");
            }

            public Assembly LoadAssembly(string assemblyName, byte[] dllBytes, byte[] pdbBytes)
            {
                Events.Add("assembly");
                return typeof(FrameworkHotUpdateEntry).Assembly;
            }
        }

        public sealed class InitializeAndShutdownFailingEntry : IHotUpdateEntry
        {
            public UniTask InitializeAsync(IGameContext context, CancellationToken token)
            {
                throw new InvalidOperationException("模拟热更新入口初始化失败。");
            }

            public UniTask EnterGameAsync(CancellationToken token) => UniTask.CompletedTask;

            public void Tick(float deltaTime)
            {
            }

            public void LateTick(float deltaTime)
            {
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                throw new InvalidOperationException("模拟热更新入口回滚失败。");
            }
        }

        private sealed class CancellationThenSuccessHotUpdateEntry : IHotUpdateEntry
        {
            public int CancelledShutdownCount { get; private set; }

            public int CompletedShutdownCount { get; private set; }

            public UniTask InitializeAsync(IGameContext context, CancellationToken token) =>
                UniTask.CompletedTask;

            public UniTask EnterGameAsync(CancellationToken token) => UniTask.CompletedTask;

            public void Tick(float deltaTime)
            {
            }

            public void LateTick(float deltaTime)
            {
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                if (token.IsCancellationRequested)
                {
                    CancelledShutdownCount++;
                    token.ThrowIfCancellationRequested();
                }

                CompletedShutdownCount++;
                return UniTask.CompletedTask;
            }
        }

        private sealed class FailingShutdownHotUpdateEntry : IHotUpdateEntry
        {
            public UniTask InitializeAsync(IGameContext context, CancellationToken token) =>
                UniTask.CompletedTask;

            public UniTask EnterGameAsync(CancellationToken token) => UniTask.CompletedTask;

            public void Tick(float deltaTime)
            {
            }

            public void LateTick(float deltaTime)
            {
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                throw new InvalidOperationException("模拟热更新入口关闭失败。");
            }
        }

        private sealed class MemoryTextAssetResourceService : IResourceService
        {
            private readonly Dictionary<string, TextAsset> assets =
                new Dictionary<string, TextAsset>(StringComparer.Ordinal);
            private readonly Dictionary<Guid, IAssetLease> leases =
                new Dictionary<Guid, IAssetLease>();

            public bool IsInitialized { get; private set; }

            public int ActiveLeaseCount => leases.Count;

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
                foreach (var lease in leases.Values.ToArray())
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
                var asset = assets[id.Value] as T;
                var lease = new AssetLease<T>(Guid.NewGuid(), id, asset, Release);
                leases.Add(lease.LeaseId, lease);
                return UniTask.FromResult(lease);
            }

            public UniTask<SceneLease> LoadSceneAsync(
                SceneId id,
                LoadSceneMode mode,
                CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask DownloadAsync(
                ResourceDownloadPlan plan,
                IProgress<float> progress,
                CancellationToken token) =>
                UniTask.CompletedTask;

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

        private sealed class MinimalGameContext : IGameContext
        {
            public MinimalGameContext(ILogService log, IResourceService resources)
            {
                Log = log;
                Resources = resources;
                Config = new MinimalConfigService();
                Time = new MinimalTimeService();
            }

            public ILogService Log { get; }
            public ITimeService Time { get; }
            public IResourceService Resources { get; }
            public IConfigService Config { get; }
            public INetworkService Network => null;
            public ISaveService Save => null;
            public IPlatformService Platform => null;
            public IAuthenticationService Authentication => null;
            public IAdvertisementService Advertisements => null;
            public IAnalyticsService Analytics => null;
            public ILocalizationService Localization => null;
            public IAudioService Audio => null;
            public IPerformanceService Performance => null;
        }

        private sealed class MinimalConfigService : IConfigService
        {
            private readonly Dictionary<ConfigId, ConfigSnapshot> data;

            public MinimalConfigService()
            {
                DataVersion = "1.0.0";
                data = new Dictionary<ConfigId, ConfigSnapshot>
                {
                    [new ConfigId("game_tbconfigpackagemetadata")] = CreateSnapshot(
                        "game_tbconfigpackagemetadata"),
                    [new ConfigId("game_tbitemconfig")] = CreateSnapshot("game_tbitemconfig"),
                    [new ConfigId("game_tbstarterloadout")] = CreateSnapshot("game_tbstarterloadout"),
                };
            }

            public bool IsInitialized => true;

            public string DataVersion { get; }

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(data[id]);
            }

            private ConfigSnapshot CreateSnapshot(string fileName)
            {
                string path = Path.Combine(
                    Application.dataPath,
                    "Game",
                    "Content",
                    "ConfigPackage",
                    "Data",
                    fileName + ".bytes");
                var id = new ConfigId(fileName);
                return new ConfigSnapshot(id, DataVersion, File.ReadAllBytes(path));
            }
        }

        private sealed class MinimalTimeService : ITimeService
        {
            public DateTimeOffset UtcNow => new DateTimeOffset(
                2026,
                8,
                27,
                0,
                0,
                0,
                TimeSpan.Zero);

            public double RealtimeSinceStartup => 0d;

            public float DeltaTime => 0f;

            public float UnscaledDeltaTime => 0f;
        }

        private sealed class RecordingLogService : ILogService
        {
            public BuildIdentity Identity => new BuildIdentity("test", "test", "test", "test");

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
