using System.Linq;
using NUnit.Framework;
using TGF.Game.Editor.Stage3;
using TGF.Game.Resource;
using UnityEditor;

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
    }
}
