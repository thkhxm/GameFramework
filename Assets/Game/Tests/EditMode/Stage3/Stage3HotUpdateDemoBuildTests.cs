using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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

        [Test]
        public void Demo表现资产必须隔离在Tools并由构建作用域恢复产品配置()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            Assert.That(
                File.Exists(Path.Combine(
                    projectRoot,
                    "Tools",
                    "HybridCLR",
                    "Demo",
                    "Assets",
                    "Stage4DemoPanel.prefab")),
                Is.True);
            Assert.That(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Game/Content/UI/Presentation/Stage4DemoPanel.prefab"),
                Is.Null);

            string builder = ReadProjectFile(
                "Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs");
            Assert.That(builder, Does.Contain("Capture(PresentationSettingsAssetPath)"));
            Assert.That(builder, Does.Contain("Capture(DemoPanelAssetPath)"));
            Assert.That(builder, Does.Contain("PrepareDemoPresentation()"));
            Assert.That(builder, Does.Contain("Stage3ResourceIdGenerator.Generate()"));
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

            var commonRoot = Path.Combine(
                projectRoot,
                "Tools",
                "HybridCLR",
                "Demo",
                "Common");
            Assert.That(Directory.Exists(commonRoot), Is.True);
            var source = File.ReadAllText(sourcePath)
                + string.Concat(Directory.GetFiles(commonRoot, "*.cs")
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .Select(File.ReadAllText));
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

        [Test]
        public void DataV2续建入口不得重新生成或构建Player()
        {
            var source = ReadProjectFile(
                "Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs");
            var resumeBlock = SliceBetween(
                source,
                "public static void ResumeDataV2Build()",
                "public static Stage3HotUpdateDemoRequirements CreateRequirements()");
            var preflightBlock = SliceBetween(
                source,
                "private static BuildManifestDocument ValidateResumePrerequisites(",
                "private static string GetEmbeddedManifestPath(");

            Assert.That(resumeBlock, Does.Contain("ValidateResumePrerequisites("));
            Assert.That(resumeBlock, Does.Contain("BuildRemoteDataVariant("));
            Assert.That(resumeBlock, Does.Not.Contain("BuildPlayerOnce("));
            Assert.That(resumeBlock, Does.Not.Contain("Stage3HybridClrGate.GenerateAll("));
            Assert.That(resumeBlock, Does.Not.Contain("CompileVariant("));
            Assert.That(resumeBlock, Does.Not.Contain("ResetDirectory(demoRoot"));
            Assert.That(preflightBlock, Does.Contain("TGF_STAGE3_RESUME_DEMO_BUILD_SHA256"));
            Assert.That(preflightBlock, Does.Not.Contain("TGF_STAGE3_RESUME_BUILD_LOG_SHA256"));
        }

        [Test]
        public void DataV2临时资源Id必须在Config与Content构建前刷新并恢复()
        {
            var source = ReadProjectFile(
                "Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs");
            var buildBlock = SliceBetween(
                source,
                "private static RemoteDataVariantEvidence BuildRemoteDataVariant(",
                "private static string WriteDemoBuildEvidence(");
            var scopeBlock = SliceBetween(
                source,
                "private sealed class RemoteDataVariantAssetScope",
                "private sealed class FileSnapshot");

            var applyIndex = buildBlock.IndexOf("scope.Apply();", StringComparison.Ordinal);
            var configIndex = buildBlock.IndexOf(
                "ResourcePackageId.Config,",
                applyIndex,
                StringComparison.Ordinal);
            var contentIndex = buildBlock.IndexOf(
                "ResourcePackageId.Content,",
                configIndex + 1,
                StringComparison.Ordinal);

            Assert.That(applyIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(configIndex, Is.GreaterThan(applyIndex));
            Assert.That(contentIndex, Is.GreaterThan(configIndex));
            Assert.That(
                scopeBlock,
                Does.Contain("Stage3ResourceIdGenerator.OutputFilePath"));
            Assert.That(
                scopeBlock,
                Does.Contain("Stage3ResourceIdGenerator.Generate();"));
            Assert.That(
                scopeBlock,
                Does.Contain("Stage3ResourceIdGenerator.ValidateGeneratedSource();"));
        }

        [Test]
        public void DataV2临时Luban清单必须覆盖运行时所需三张表()
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var demoRoot = Path.Combine(
                projectRoot,
                "Builds",
                "Stage3HotUpdateDemo",
                "ManifestContractTest");
            var scopeType = typeof(Stage3HotUpdateDemoBuilder).GetNestedType(
                "RemoteDataVariantAssetScope",
                BindingFlags.NonPublic);
            Assert.That(scopeType, Is.Not.Null, "缺少 data-v2 临时资源范围。" );

            var constructor = scopeType.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            var apply = scopeType.GetMethod(
                "Apply",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(constructor, Is.Not.Null, "缺少 data-v2 临时资源范围构造入口。" );
            Assert.That(apply, Is.Not.Null, "缺少 data-v2 临时资源应用入口。" );

            IDisposable scope = null;
            try
            {
                scope = (IDisposable)constructor.Invoke(new object[] { projectRoot, demoRoot });
                apply.Invoke(scope, null);

                var dataDirectory = Path.Combine(
                    projectRoot,
                    "Assets",
                    "Game",
                    "Content",
                    "ConfigPackage",
                    "Data");
                var manifestPath = Path.Combine(
                    projectRoot,
                    "Assets",
                    "Game",
                    "Content",
                    "ConfigPackage",
                    "ConfigPackageManifest.json");
                var expectedPaths = new[]
                {
                    "game_tbconfigpackagemetadata.bytes",
                    "game_tbitemconfig.bytes",
                    "game_tbstarterloadout.bytes",
                };
                var actualPaths = Directory
                    .GetFiles(dataDirectory, "*.bytes", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                Assert.That(actualPaths, Is.EqualTo(expectedPaths));

                var manifest = JsonUtility.FromJson<ConfigPackageManifestProbe>(
                    File.ReadAllText(manifestPath, Encoding.UTF8));
                Assert.That(manifest, Is.Not.Null);
                Assert.That(manifest.schemaVersion, Is.EqualTo("1"));
                Assert.That(
                    manifest.dataVersion,
                    Is.EqualTo(Stage3HotUpdateDemoBuilder.DemoConfigDataVersionV2));
                Assert.That(
                    manifest.minimumClientVersion,
                    Is.EqualTo(Stage3HotUpdateDemoBuilder.DemoConfigMinimumClientVersionV2));
                Assert.That(manifest.files, Is.Not.Null);
                Assert.That(
                    manifest.files.Select(file => file.path).OrderBy(path => path, StringComparer.Ordinal),
                    Is.EqualTo(expectedPaths));

                var records = new List<string>();
                foreach (var file in manifest.files.OrderBy(file => file.path, StringComparer.Ordinal))
                {
                    var dataPath = Path.Combine(dataDirectory, file.path);
                    Assert.That(File.Exists(dataPath), Is.True, $"清单引用的数据文件不存在：{file.path}。" );
                    var data = File.ReadAllBytes(dataPath);
                    Assert.That(file.size, Is.EqualTo(data.LongLength));
                    Assert.That(file.sha256, Is.EqualTo(ComputeSha256(data)));
                    records.Add($"{file.path}\0{file.size}\0{file.sha256}\n");
                }

                Assert.That(
                    manifest.contentHash,
                    Is.EqualTo(ComputeSha256(Encoding.UTF8.GetBytes(string.Concat(records)))));
            }
            finally
            {
                scope?.Dispose();
            }
        }

        [Test]
        public void PowerShell续建必须先核对固定交接身份再调用Unity()
        {
            var script = ReadProjectFile("Tools/HybridCLR/Invoke-HotUpdateDemo.ps1");
            var preflightIndex = script.IndexOf(
                "Assert-ResumeBaseline",
                StringComparison.Ordinal);
            var executeIndex = script.IndexOf(
                "TGF.Game.Editor.Stage3.Stage3HotUpdateDemoBuilder.ResumeDataV2Build",
                StringComparison.Ordinal);
            var toolingBlock = SliceBetween(
                script,
                "function Get-ResumeToolingSha256",
                "function Assert-ResumeOwnedChanges");
            var ownedChangesBlock = SliceBetween(
                script,
                "function Assert-ResumeOwnedChanges",
                "function Assert-NoResumeProcessOrPort");
            var dataUpdateBlock = SliceBetween(
                script,
                "function Invoke-RemoteDataUpdatePlayer",
                "$resolvedProject =");

            Assert.That(script, Does.Contain("[switch]$ResumeDataV2Only"));
            Assert.That(script, Does.Contain("8135b5a9339b523418c686802603be3f6e6a0d0e"));
            Assert.That(script, Does.Contain("6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492"));
            Assert.That(script, Does.Contain("bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99"));
            Assert.That(script, Does.Contain("1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117"));
            Assert.That(script, Does.Contain("f00722d89c4e5829065323e0a50cf8ceda63ac1232292ccd39b6d14e9ae4ebae"));
            Assert.That(script, Does.Contain("TGF_STAGE3_RESUME_DEMO_BUILD_SHA256"));
            Assert.That(script, Does.Not.Contain("TGF_STAGE3_RESUME_BUILD_LOG_SHA256"));
            foreach (var relativePath in new[]
                     {
                         "Tools/Luban/Config/luban.conf",
                         "Tools/Luban/Scripts/Invoke-Luban.ps1",
                     })
            {
                Assert.That(toolingBlock, Does.Contain(relativePath));
                Assert.That(ownedChangesBlock, Does.Contain(relativePath));
            }

            Assert.That(
                dataUpdateBlock,
                Does.Contain("('\"' + $demoContentMarkerV2 + '\"')"));
            Assert.That(preflightIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(executeIndex, Is.GreaterThan(preflightIndex));
        }

        [Test]
        public void DataV2续建完成后必须继续进入既有SkipBuild严格验证链()
        {
            var script = ReadProjectFile("Tools/HybridCLR/Invoke-HotUpdateDemo.ps1");
            var resumeReadyIndex = script.LastIndexOf(
                "[STAGE3_DEMO_DATA_V2_RESUME_READY]",
                StringComparison.Ordinal);
            var recordIndex = script.IndexOf(
                "ConvertFrom-KeyValueEvidence -Path (Join-Path $demoRoot 'demo-build.txt')",
                StringComparison.Ordinal);
            var dataLayoutIndex = script.IndexOf(
                "Assert-RemoteLayout -Root $remoteDataV2 -DataV2",
                recordIndex,
                StringComparison.Ordinal);
            var resumeReturnIndex = script.IndexOf(
                "if ($ResumeDataV2Only) {",
                dataLayoutIndex,
                StringComparison.Ordinal);

            Assert.That(script, Does.Contain("if ($ResumeDataV2Only -and $SkipBuild)"));
            Assert.That(recordIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(dataLayoutIndex, Is.GreaterThan(recordIndex));
            Assert.That(resumeReturnIndex, Is.GreaterThan(dataLayoutIndex));
            Assert.That(resumeReadyIndex, Is.GreaterThan(resumeReturnIndex));
            Assert.That(
                script,
                Does.Contain("data-v2 三轮运行清理失败"));
            Assert.That(
                script,
                Does.Contain("$runtimeCache = Join-Path $playerDirectory \"$($playerName)_Data\\yoo\""));
            Assert.That(
                script,
                Does.Not.Contain("Reset-Directory -Path $evidenceRoot -AllowedRoot $logsRoot"));
        }

        private static string ReadProjectFile(string relativePath)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var path = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(path), Is.True, $"缺少合同源文件：{path}。");
            return File.ReadAllText(path);
        }

        private static string SliceBetween(string source, string start, string end)
        {
            var startIndex = source.IndexOf(start, StringComparison.Ordinal);
            Assert.That(startIndex, Is.GreaterThanOrEqualTo(0), $"缺少合同起点：{start}。");
            var endIndex = source.IndexOf(end, startIndex + start.Length, StringComparison.Ordinal);
            Assert.That(endIndex, Is.GreaterThan(startIndex), $"缺少合同终点：{end}。");
            return source.Substring(startIndex, endIndex - startIndex);
        }

        private static string ComputeSha256(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(data).Select(value => value.ToString("x2")));
            }
        }

        [Serializable]
        private sealed class ConfigPackageManifestProbe
        {
            public string schemaVersion;
            public string dataVersion;
            public string minimumClientVersion;
            public ConfigPackageManifestFileProbe[] files;
            public string contentHash;
        }

        [Serializable]
        private sealed class ConfigPackageManifestFileProbe
        {
            public string path;
            public long size;
            public string sha256;
        }
    }
}
