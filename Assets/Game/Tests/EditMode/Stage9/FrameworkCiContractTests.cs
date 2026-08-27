using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace TGF.Game.Tests.EditMode.Stage9
{
    /// <summary>
    /// 对阶段9跨进程 CI 契约执行静态顺序与 fail-closed 复核。
    /// </summary>
    public sealed class FrameworkCiContractTests
    {
        [Test]
        public void 受跟踪文件事务应在生成身份前快照并在归档后恢复()
        {
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            var transaction = ReadProjectFile("Tools/CI/FrameworkTrackedFileTransaction.ps1");
            var snapshotIndex = ci.IndexOf(
                "$script:trackedFileTransaction = New-FrameworkTrackedFileTransaction",
                StringComparison.Ordinal);
            var manifestIndex = ci.IndexOf(
                "FrameworkBuildManifestGenerator.GenerateForCli",
                snapshotIndex,
                StringComparison.Ordinal);
            var archiveIndex = ci.LastIndexOf("New-FrameworkArchive", StringComparison.Ordinal);
            var restoreIndex = ci.LastIndexOf(
                "Restore-FrameworkTrackedFileTransaction",
                StringComparison.Ordinal);

            Assert.That(snapshotIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(manifestIndex, Is.GreaterThan(snapshotIndex));
            Assert.That(archiveIndex, Is.GreaterThan(manifestIndex));
            Assert.That(restoreIndex, Is.GreaterThan(archiveIndex));
            Assert.That(ci, Does.Contain("finally"));
            Assert.That(ci, Does.Contain("Assets/HybridCLRGenerate/"));
            Assert.That(ci, Does.Contain("Assets/Game/Content/CodePackage/"));
            Assert.That(ci, Does.Contain("Assets/Settings/Build Profiles/"));
            Assert.That(ci, Does.Contain("ProjectSettings/"));
            Assert.That(transaction, Does.Contain("Get-FileHash"));
            Assert.That(transaction, Does.Contain("[FRAMEWORK_TRACKED_TRANSACTION_RESTORED]"));
            Assert.That(transaction, Does.Not.Contain("git checkout").IgnoreCase);
            Assert.That(transaction, Does.Not.Contain("git reset").IgnoreCase);
        }

        [Test]
        public void Stage7严格链应先生成绑定Head的Editor基准再生成BuildManifest()
        {
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            var editorBenchmarkIndex = ci.IndexOf(
                "Invoke-Stage7EditorBenchmark.ps1",
                StringComparison.Ordinal);
            var manifestIndex = ci.IndexOf(
                "FrameworkBuildManifestGenerator.GenerateForCli",
                StringComparison.Ordinal);

            Assert.That(editorBenchmarkIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(manifestIndex, Is.GreaterThan(editorBenchmarkIndex));
            Assert.That(ci, Does.Contain("-MaxJobsMedianMilliseconds 250.0"));
            Assert.That(ci, Does.Contain("-MaxJobsToManagedRatio 12.0"));
            Assert.That(ci, Does.Contain("editorBenchmarkReport.sourceRevision"));
            Assert.That(ci, Does.Contain("editorEvidence.benchmark.sourceRevision"));
            Assert.That(ci, Does.Contain("-MaxGcAllocBytesPerFrame 1024"));
            Assert.That(ci, Does.Contain("-MaxNativePeakBytes 1500000000"));
            Assert.That(ci, Does.Contain("-MaxNativeAfterShutdownBytes 1000000000"));
        }

        [Test]
        public void Android最终归档应只使用准备内容与设备证据闭环()
        {
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            var workflow = ReadProjectFile(".github/workflows/framework-ci.yml");
            const string PreparedManifest =
                "Artifacts/PreparedContent/$env:TGF_BUILD_NUMBER/release-android/Manifests/StreamingAssets/BuildManifest.json";

            Assert.That(ci, Does.Contain("Save-PreparedReleaseAndroidContent"));
            Assert.That(ci, Does.Contain("Assert-PreparedReleaseAndroidContent"));
            Assert.That(ci, Does.Contain("prepared-content.json"));
            Assert.That(workflow, Does.Contain(PreparedManifest));
            Assert.That(
                CountOccurrences(workflow, PreparedManifest),
                Is.EqualTo(2),
                "AAB 复核与 APKS 设备冒烟必须使用同一份准备清单。");
            Assert.That(workflow, Does.Contain("-ArchiveExistingBuild"));
            Assert.That(workflow, Does.Contain("[FRAMEWORK_ANDROID_AAB_APKS_DEVICE_READY]"));
            Assert.That(workflow, Does.Contain("-CleanInstall"));
            Assert.That(
                ci,
                Does.Contain("Android 最终归档前重新复核当前 AAB 结构、清单与受信签名"));
            Assert.That(
                ci,
                Does.Contain("当前 AAB 与 APKS/设备证据使用的 AAB 摘要不一致"));
            Assert.That(
                ci,
                Does.Contain("APKS 内 universal.apk 与设备冒烟使用的 APK 摘要不一致"));
            Assert.That(ci, Does.Contain("TGF_APKSIGNER_PATH"));
        }

        [Test]
        public void Windows发布签名应复核外部钩子证书时间戳与不可变布局()
        {
            var signing = ReadProjectFile("Tools/Build/Invoke-WindowsAuthenticodeSigning.ps1");
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");

            Assert.That(signing, Does.Contain("[FRAMEWORK_WINDOWS_AUTHENTICODE_BLOCKED]"));
            Assert.That(signing, Does.Contain("TGF_WINDOWS_SIGN_HOOK_PATH 必须是 Runner 受控的绝对路径"));
            Assert.That(signing, Does.Contain("签名钩子必须位于仓库之外"));
            Assert.That(signing, Does.Contain("Assert-ImmutablePlayerLayout"));
            Assert.That(signing, Does.Contain("immutableLayoutSha256"));
            Assert.That(signing, Does.Contain("Get-AuthenticodeSignature"));
            Assert.That(signing, Does.Contain("TimeStamperCertificate"));
            Assert.That(signing, Does.Contain("TGF_WINDOWS_CERTIFICATE_SHA256"));
            Assert.That(signing, Does.Contain("TGF_WINDOWS_TIMESTAMP_URL"));
            Assert.That(ci, Does.Contain("Get-WindowsImmutableLayoutEvidence"));
            Assert.That(ci, Does.Contain("Get-AuthenticodeSignature"));
            Assert.That(ci, Does.Contain("actualSignerCertificateSha256"));
            Assert.That(ci, Does.Contain("actualTimestampCertificateSha256"));
            Assert.That(ci, Does.Contain("buildReport.manifestSha256"));
        }

        [Test]
        public void 四平台完整冒烟应拒绝失败标记并严格验证Aot顺序()
        {
            var smokeContracts = new[]
            {
                ReadProjectFile("Tools/Build/Invoke-WindowsPlayerSmoke.ps1"),
                ReadProjectFile("Tools/Build/Invoke-AndroidPlayerSmoke.ps1"),
                ReadProjectFile("Tools/Build/Invoke-iOSPlayerSmoke.ps1"),
                ReadProjectFile("Tools/Build/Invoke-WebGLPlayerSmoke.ps1"),
                ReadProjectFile("Tools/Build/Run-WebGLSmoke.cjs")
            };

            foreach (var contract in smokeContracts)
            {
                Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_FAILED]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_FULL_READY]"));
                Assert.That(contract, Does.Contain("identityIndex"));
                Assert.That(contract, Does.Contain("messagePackAotIndex"));
                Assert.That(contract, Does.Contain("fullReadyIndex"));
                Assert.That(
                    contract.IndexOf("$messagePackAotIndex -le $identityIndex", StringComparison.Ordinal) >= 0 ||
                    contract.IndexOf("messagePackAotIndex <= identityIndex", StringComparison.Ordinal) >= 0,
                    Is.True,
                    "冒烟脚本必须拒绝 MessagePack AOT 标记早于或等于 BuildManifest 身份。");
                Assert.That(
                    contract.IndexOf("$fullReadyIndex -le $messagePackAotIndex", StringComparison.Ordinal) >= 0 ||
                    contract.IndexOf("fullReadyIndex <= messagePackAotIndex", StringComparison.Ordinal) >= 0,
                    Is.True,
                    "冒烟脚本必须拒绝完整就绪早于或等于 MessagePack AOT 就绪。");
            }

            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            Assert.That(ci, Does.Contain("Android 正式设备日志包含明确冒烟失败标记"));
            Assert.That(ci, Does.Contain("$messagePackAotIndex -le $identityIndex"));
            Assert.That(ci, Does.Contain("$fullReadyIndex -le $messagePackAotIndex"));
        }

        [Test]
        public void Windows开发版完整Ci应在标准归档后验证同一Player演示()
        {
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            var workflow = ReadProjectFile(".github/workflows/framework-ci.yml");
            var archiveBlockIndex = ci.IndexOf("if (-not $SkipArchive)", StringComparison.Ordinal);
            var archiveCallIndex = ci.IndexOf(
                "New-FrameworkArchive",
                archiveBlockIndex,
                StringComparison.Ordinal);
            var demoCallIndex = ci.IndexOf(
                "Tools\\HybridCLR\\Invoke-HotUpdateDemo.ps1",
                archiveCallIndex,
                StringComparison.Ordinal);
            var demoReadyIndex = ci.IndexOf(
                "$script:stage3SamePlayerDemoCompleted = $true",
                demoCallIndex,
                StringComparison.Ordinal);
            var restoreIndex = ci.IndexOf(
                "Restore-FrameworkTrackedFileTransaction",
                demoReadyIndex,
                StringComparison.Ordinal);

            Assert.That(archiveBlockIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(archiveCallIndex, Is.GreaterThan(archiveBlockIndex));
            Assert.That(demoCallIndex, Is.GreaterThan(archiveCallIndex));
            Assert.That(demoReadyIndex, Is.GreaterThan(demoCallIndex));
            Assert.That(restoreIndex, Is.GreaterThan(demoReadyIndex));
            Assert.That(
                ci.Substring(demoCallIndex, demoReadyIndex - demoCallIndex),
                Does.Not.Contain("-SkipBuild"));
            Assert.That(ci, Does.Contain("-RunStage3SamePlayerDemo 只允许用于 development-windows"));
            Assert.That(ci, Does.Contain("标准 Player 冒烟、Stage7 与标准归档全部完成后"));
            Assert.That(ci, Does.Contain("[STAGE3_SAME_PLAYER_CODE_SWAP_OK]"));
            Assert.That(ci, Does.Contain("[STAGE3_SAME_PLAYER_CONFIG_CONTENT_SWAP_OK]"));
            Assert.That(ci, Does.Contain("playerBuildCount"));
            Assert.That(ci, Does.Contain("rebuildBetweenRuns"));
            Assert.That(ci, Does.Contain("$playerShaValues"));
            Assert.That(ci, Does.Contain("[FRAMEWORK_STAGE3_SAME_PLAYER_DEMO_READY]"));
            Assert.That(ci, Does.Contain("$stage3DemoRequirementSatisfied"));
            Assert.That(workflow, Does.Contain("-RunStage3SamePlayerDemo"));
            Assert.That(workflow, Does.Contain("Logs/Stage3Validation/HotUpdateDemo"));
            Assert.That(workflow, Does.Contain("Builds/Stage3HotUpdateDemo"));
        }

        private static string ReadProjectFile(string relativePath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty);
            var fullPath = Path.Combine(
                projectRoot!,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(fullPath), Is.True, $"缺少阶段9契约文件：{relativePath}。");
            return File.ReadAllText(fullPath);
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var offset = 0;
            while ((offset = text.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += value.Length;
            }

            return count;
        }
    }
}
