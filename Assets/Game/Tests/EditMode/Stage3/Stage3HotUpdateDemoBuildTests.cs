using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Editor.Stage3;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Tests.EditMode.Stage3
{
    /// <summary>
    /// 防止同一 Player 热更新演示的固定 HostPlayMode 身份被后续改动降级。
    /// </summary>
    public sealed class Stage3HotUpdateDemoBuildTests
    {
        [Test]
        public void 演示必须使用HostPlayMode开发身份与WindowsIL2CPP目标()
        {
            var requirements = Stage3HotUpdateDemoBuilder.CreateRequirements();

            Assert.That(
                requirements.ProfileId,
                Is.EqualTo(Stage3HotUpdateDemoBuilder.DemoProfileId));
            Assert.That(requirements.ProfileAssetName, Is.EqualTo("Development-Windows"));
            Assert.That(requirements.Target, Is.EqualTo(BuildTarget.StandaloneWindows64));
            Assert.That(requirements.ResourceMode, Is.EqualTo("HostPlayMode"));
            Assert.That(requirements.ServerEnvironment, Is.EqualTo("Development"));
            Assert.That(requirements.LogLevel, Is.EqualTo("Trace"));
            Assert.That(
                requirements.ScriptingDefines.OrderBy(value => value),
                Is.EqualTo(new[]
                {
                    "TGF_BUILD_DEVELOPMENT",
                    "TGF_LOG_TRACE",
                    "TGF_RESOURCE_HOST",
                    "TGF_SERVER_DEVELOPMENT",
                }));
        }

        [Test]
        public void 远端v2只能替换CodePackage版本()
        {
            foreach (var id in ResourcePackageCatalog.OrderedIds)
            {
                var expectedV1 = Stage3HotUpdateDemoBuilder.GetExpectedRemotePackageVersion(
                    id,
                    false);
                var expectedV2 = Stage3HotUpdateDemoBuilder.GetExpectedRemotePackageVersion(
                    id,
                    true);

                Assert.That(
                    expectedV1,
                    Is.EqualTo(Stage3HotUpdateDemoBuilder.DemoVersionV1));
                Assert.That(
                    expectedV2,
                    Is.EqualTo(id == ResourcePackageId.Code
                        ? Stage3HotUpdateDemoBuilder.DemoVersionV2
                        : Stage3HotUpdateDemoBuilder.DemoVersionV1));
            }
        }

        [TestCase("v1", "hotupdate-code-v1")]
        [TestCase("v2", "hotupdate-code-v2")]
        public void 演示入口必须实现完整表现层绑定与逆序清理(
            string variant,
            string behaviorVersion)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var sourcePath = Path.Combine(
                projectRoot,
                "Tools",
                "HybridCLR",
                "Demo",
                variant,
                "FrameworkHotUpdateEntry.cs");
            Assert.That(File.Exists(sourcePath), Is.True, $"缺少演示入口源码：{sourcePath}。");

            var source = File.ReadAllText(sourcePath);
            Assert.That(source, Does.Contain("IHotUpdatePresentationBinder"));
            Assert.That(source, Does.Contain("BindPresentationAsync"));
            Assert.That(source, Does.Contain("GameConfigCatalog.LoadAsync"));
            Assert.That(source, Does.Contain("InventoryListDataSource"));
            Assert.That(source, Does.Contain("DemoPanelPresenter"));
            Assert.That(source, Does.Contain("presentation.Input.SetGameplayMode"));
            Assert.That(source, Does.Contain("presentation.Camera.SetPriority"));
            Assert.That(source, Does.Contain("presentation.Animation.Acquire"));
            Assert.That(source, Does.Contain("RollbackPresentationBindingAsync"));
            Assert.That(source, Does.Contain("notificationPushHandler?.Dispose"));
            Assert.That(source, Does.Contain(behaviorVersion));
        }
    }
}
