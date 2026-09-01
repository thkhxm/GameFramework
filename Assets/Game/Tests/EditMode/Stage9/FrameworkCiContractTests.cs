using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        public void UnityCli基线必须只接受Beta6()
        {
            var entrypoints = new[]
            {
                "Tools/Build/Invoke-FrameworkBuild.ps1",
                "Tools/CI/Invoke-FrameworkCI.ps1",
                "Tools/HybridCLR/Invoke-HotUpdateDemo.ps1",
                "Tools/Stage7/Invoke-Stage7EditorBenchmark.ps1",
                "Tools/Stage7/Invoke-Stage7WindowsPlayerCapture.ps1"
            };

            foreach (var entrypoint in entrypoints)
            {
                var script = ReadProjectFile(entrypoint);
                Assert.That(script, Does.Contain("1.0.0-beta.6"), entrypoint);
                Assert.That(script, Does.Not.Contain("1.0.0-beta.5"), entrypoint);
            }
        }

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
            var editModeTestIndex = ci.IndexOf(
                "-Mode EditMode",
                editorBenchmarkIndex,
                StringComparison.Ordinal);
            var stage4StaticIndex = ci.IndexOf(
                "TGF.Game.Editor.Stage4.Stage4StaticValidator.ValidateForCli",
                editorBenchmarkIndex,
                StringComparison.Ordinal);
            var manifestIndex = ci.IndexOf(
                "FrameworkBuildManifestGenerator.GenerateForCli",
                StringComparison.Ordinal);

            Assert.That(editorBenchmarkIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(stage4StaticIndex, Is.GreaterThan(editorBenchmarkIndex));
            Assert.That(editModeTestIndex, Is.GreaterThan(editorBenchmarkIndex));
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
                Assert.That(contract, Does.Contain("[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_FAILED]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_FULL_READY]"));
                Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_SHUTDOWN_READY]"));
                Assert.That(contract, Does.Contain("severity=(?:Error|Fatal|Critical)"));
                Assert.That(contract, Does.Contain("identityIndex"));
                Assert.That(contract, Does.Contain("messagePackAotIndex"));
                Assert.That(contract, Does.Contain("fullReadyIndex"));
                Assert.That(contract, Does.Contain("shutdownReadyIndex"));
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
                Assert.That(
                    contract.IndexOf("$shutdownReadyIndex -le $fullReadyIndex", StringComparison.Ordinal) >= 0 ||
                    contract.IndexOf("shutdownReadyIndex <= fullReadyIndex", StringComparison.Ordinal) >= 0,
                    Is.True,
                    "冒烟脚本必须拒绝安全关闭早于或等于完整就绪。");
            }

            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");
            var dynamicContract = ReadProjectFile(
                "Tools/Build/Test-PlayerSmokeContracts.ps1");
            Assert.That(ci, Does.Contain("Android 正式设备日志包含明确冒烟失败标记"));
            Assert.That(ci, Does.Contain("$messagePackAotIndex -le $identityIndex"));
            Assert.That(ci, Does.Contain("$fullReadyIndex -le $messagePackAotIndex"));
            Assert.That(ci, Does.Contain("$shutdownReadyIndex -le $fullReadyIndex"));
            Assert.That(ci, Does.Contain("severity=(?:Error|Fatal|Critical)"));
            Assert.That(ci, Does.Contain("Tools\\Build\\Test-PlayerSmokeContracts.ps1"));
            Assert.That(
                dynamicContract,
                Does.Contain("[FRAMEWORK_PLAYER_SMOKE_CONTRACTS_READY]"));
            Assert.That(dynamicContract, Does.Contain("ParseFile"));
            Assert.That(dynamicContract, Does.Contain("Assert-Rejected"));
            Assert.That(dynamicContract, Does.Contain("assertTerminalBrowserState"));
            Assert.That(dynamicContract, Does.Contain("Get-AndroidPackageProcessIds"));
            Assert.That(dynamicContract, Does.Contain("FRAMEWORK_WEBGL_MAIN_DISPATCH_READY"));
            Assert.That(dynamicContract, Does.Contain("Node.js 必须为 20 或更高版本"));
            Assert.That(dynamicContract, Does.Contain("$RequiredNodeMajor"));
            Assert.That(dynamicContract, Does.Contain("$actualNodeMajor -ne $RequiredNodeMajor"));
            Assert.That(ci, Does.Contain("[int]$RequiredNodeMajor = 0"));
            Assert.That(ci, Does.Contain("-RequiredNodeMajor $RequiredNodeMajor"));
            Assert.That(
                ci,
                Does.Contain("[System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName"));
        }

        [Test]
        public void 六个Ci任务应统一锁定官方Node运行时()
        {
            var workflow = ReadProjectFile(".github/workflows/framework-ci.yml");
            AssertCanonicalWorkflowHash(workflow);
            AssertOfficialNodeRuntimeWorkflow(workflow);
        }

        [Test]
        public void 工作流应只通过专用门禁执行框架Ci并动态复核唯一完成标记()
        {
            var workflow = ReadProjectFile(".github/workflows/framework-ci.yml");
            var sharedGate = ReadProjectFile("Tools/CI/FrameworkWorkflowGate.ps1");
            var invokeGate = ReadProjectFile("Tools/CI/Invoke-FrameworkWorkflowGate.ps1");
            var gateContract = ReadProjectFile("Tools/CI/Test-FrameworkWorkflowGate.ps1");
            var ci = ReadProjectFile("Tools/CI/Invoke-FrameworkCI.ps1");

            Assert.That(
                CountOccurrences(workflow, "Tools/CI/Invoke-FrameworkWorkflowGate.ps1"),
                Is.EqualTo(7));
            Assert.That(workflow, Does.Not.Contain("Tools/CI/Invoke-FrameworkCI.ps1"));
            Assert.That(workflow, Does.Not.Contain("-File Tools/CI/Invoke-FrameworkWorkflowGate.ps1"));
            Assert.That(
                workflow,
                Does.Contain("([IO.Path]::Combine($env:GITHUB_WORKSPACE, 'Tools/CI/Invoke-FrameworkWorkflowGate.ps1'))"));
            Assert.That(sharedGate, Does.Contain("Assert-FrameworkWorkflowGateResult"));
            Assert.That(sharedGate, Does.Contain("^\\[FRAMEWORK_CI_READY\\](?:\\s|$)"));
            Assert.That(sharedGate, Does.Contain("^\\[FRAMEWORK_CI_PARTIAL_READY\\](?:\\s|$)"));
            Assert.That(sharedGate, Does.Contain("$completeMarkerCount -ne 1"));
            Assert.That(sharedGate, Does.Contain("$partialMarkerCount -ne 1"));
            Assert.That(sharedGate, Does.Contain("$ciExitCode = $LASTEXITCODE"));
            Assert.That(
                sharedGate,
                Does.Contain("$headRevisionOutput = @(& $gitExecutable -C $projectRoot rev-parse --verify HEAD)"));
            Assert.That(sharedGate, Does.Contain("Get-AuthenticodeSignature -FilePath $candidate"));
            Assert.That(sharedGate, Does.Contain("[Environment+SpecialFolder]::ProgramFiles"));
            Assert.That(sharedGate, Does.Contain("$_.Name -like 'GIT_*'"));
            Assert.That(
                sharedGate,
                Does.Contain("[Collections.Generic.HashSet[string]]::new("));
            Assert.That(sharedGate, Does.Contain("$headRevision -cne $ExpectedSourceRevision"));
            Assert.That(sharedGate, Does.Contain("$env:TGF_SOURCE_REVISION = $ExpectedSourceRevision"));
            Assert.That(workflow, Does.Contain("-ExpectedSourceRevision $env:GITHUB_SHA"));
            Assert.That(
                sharedGate,
                Does.Contain("[System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName"));
            Assert.That(invokeGate, Does.Contain("Invoke-FrameworkWorkflowGate @PSBoundParameters"));
            Assert.That(gateContract, Does.Contain("[FRAMEWORK_WORKFLOW_GATE_CONTRACT_READY]"));
            Assert.That(gateContract, Does.Contain("重复完整标记"));
            Assert.That(gateContract, Does.Contain("重复部分标记"));
            Assert.That(gateContract, Does.Contain("Invoke-CopiedWorkflowGateCli"));
            Assert.That(gateContract, Does.Contain("Assert-CopiedCliAccepted"));
            Assert.That(gateContract, Does.Contain("Assert-CopiedCliRejected"));
            Assert.That(gateContract, Does.Contain("Copy-Item -LiteralPath"));
            Assert.That(gateContract, Does.Not.Contain("WorkflowGateTestCiScriptPath"));
            Assert.That(invokeGate, Does.Not.Contain("WorkflowGateTestCiScriptPath"));
            Assert.That(ci, Does.Contain("Test-FrameworkWorkflowGate.ps1"));
            Assert.That(ci, Does.Contain("FRAMEWORK_WORKFLOW_GATE_CONTRACT_READY"));
            Assert.That(ci, Does.Contain("$workflowGateVerificationNonce"));
            Assert.That(ci, Does.Contain("$expectedWorkflowGateContractOutput"));

            var nonce = Guid.NewGuid().ToString("N");
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty);
            var contractPath = Path.Combine(
                projectRoot!,
                "Tools",
                "CI",
                "Test-FrameworkWorkflowGate.ps1");
            var escapedContractPath = contractPath.Replace("'", "''");
            var command =
                $"& '{escapedContractPath}' -VerificationNonce '{nonce}'; " +
                "if (-not $?) { exit 1 }; exit 0";
            var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            var startInfo = new ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encodedCommand}",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = Process.Start(startInfo);
            Assert.That(process, Is.Not.Null, "无法启动工作流门禁外层动态合同进程。");
            if (!process!.WaitForExit(180000))
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception exception)
                {
                    Assert.Fail($"工作流门禁外层动态合同超时且终止失败：{exception.Message}");
                }

                Assert.Fail("工作流门禁外层动态合同超时，已终止外层进程。");
            }
            var outputLines = Regex.Split(process.StandardOutput.ReadToEnd().Trim(), "\\r?\\n")
                .Where(line => line.Length > 0)
                .ToArray();
            var standardError = process.StandardError.ReadToEnd().Trim();
            var expectedOutputLines = new[]
            {
                $"[FRAMEWORK_WORKFLOW_GATE_ASSERT_CASES_READY] nonce={nonce} cases=16",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=windows-development result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=windows-release result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=android-development result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=android-release-partial result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=android-release-final result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=webgl result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=ios result=accepted",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=nonzero result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=missing result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=duplicate result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=wrong-profile result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=lower-case result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=source-mismatch result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce={nonce} case=git-environment-redirect result=rejected",
                $"[FRAMEWORK_WORKFLOW_GATE_CONTRACT_READY] nonce={nonce}",
            };
            Assert.That(
                process.ExitCode,
                Is.EqualTo(0),
                $"工作流门禁外层动态合同失败：{standardError}");
            Assert.That(
                outputLines,
                Is.EqualTo(expectedOutputLines),
                "工作流门禁必须按顺序完成断言层与真实 CLI 入口的全部动态用例。");
        }

        [Test]
        public void Node运行时合同应拒绝注释伪装禁用失败继续与错误顺序()
        {
            const string checkoutSha =
                "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
            const string setupNodeSha =
                "actions/setup-node@820762786026740c76f36085b0efc47a31fe5020";
            const string pinnedPowerShell =
                "([System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName)";
            var workflow = ReadProjectFile(".github/workflows/framework-ci.yml")
                .Replace("\r\n", "\n");
            var checkoutStep = string.Join("\n", new[]
            {
                "      - name: 检出固定源码",
                $"        uses: {checkoutSha}",
                "        with:",
                "          persist-credentials: false",
                "          fetch-depth: 1",
                "          lfs: true",
                string.Empty,
            });
            var setupStep = string.Join("\n", new[]
            {
                "      - name: 配置锁定 Node.js",
                $"        uses: {setupNodeSha}",
                "        with:",
                "          node-version: '24'",
                "          package-manager-cache: false",
                string.Empty,
            });
            Assert.That(
                CountOccurrences(workflow, checkoutStep),
                Is.EqualTo(6),
                "反例必须基于六个真实 checkout step。");
            Assert.That(
                CountOccurrences(workflow, setupStep),
                Is.EqualTo(6),
                "反例必须基于六个真实 setup-node step。");

            var commentSpoof = ReplaceFirst(
                workflow,
                setupStep,
                string.Join("\n", new[]
                {
                    "      - name: 伪装 Node.js 配置",
                    "        run: |",
                    $"          # uses: {setupNodeSha}",
                    "          # node-version: '24'",
                    "          # package-manager-cache: false",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(commentSpoof, "注释文本不得伪装 setup-node step。");

            var alternateNodeSetup = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + string.Join("\n", new[]
                {
                    "      - uses: Actions/setup-node@0000000000000000000000000000000000000000",
                    "        name: 覆盖 Node.js 运行时",
                    "        with:",
                    "          node-version: '20'",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(
                alternateNodeSetup,
                "锁定 step 之后不得再用其他 setup-node 覆盖运行时。");

            var spacedColonSetup = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + string.Join("\n", new[]
                {
                    "      - uses : actions/setup-node@v6",
                    "        with:",
                    "          node-version: '20'",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(
                spacedColonSetup,
                "非规范 uses : 键不得逃过 setup-node 唯一性门禁。");

            var flowMappingSetup = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + "      - { uses: actions/setup-node@v6, with: { node-version: '20' } }\n");
            AssertNodeRuntimeContractRejected(
                flowMappingSetup,
                "YAML 流映射不得逃过 setup-node 唯一性门禁。");

            var quotedUsesSetup = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + string.Join("\n", new[]
                {
                    "      - name: 引号 uses 反例",
                    $"        uses: '{setupNodeSha}'",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(
                quotedUsesSetup,
                "加引号的 uses 标量不得逃过 action 唯一性门禁。");

            var foldedUsesSetup = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + string.Join("\n", new[]
                {
                    "      - name: 折叠 uses 反例",
                    "        uses: >-",
                    $"          {setupNodeSha}",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(
                foldedUsesSetup,
                "折叠标量 uses 不得逃过 action 唯一性门禁。");

            var untrustedNodeMirror = ReplaceFirst(
                workflow,
                setupStep,
                setupStep + "          mirror: https://untrusted.invalid/node\n");
            AssertNodeRuntimeContractRejected(
                untrustedNodeMirror,
                "setup-node 不得通过额外 mirror 输入改用未批准的 Node 二进制来源。");

            var duplicateSetupUsesOverride = ReplaceFirst(
                workflow,
                $"        uses: {setupNodeSha}",
                $"        uses: {setupNodeSha}\n" +
                "        uses: attacker/setup-node@0000000000000000000000000000000000000000");
            AssertNodeRuntimeContractRejected(
                duplicateSetupUsesOverride,
                "setup-node step 不得通过第二个 uses 键覆盖已锁定的官方动作。");

            var duplicateCheckoutUsesOverride = ReplaceFirst(
                workflow,
                $"        uses: {checkoutSha}",
                $"        uses: {checkoutSha}\n" +
                "        uses: attacker/checkout@0000000000000000000000000000000000000000");
            AssertNodeRuntimeContractRejected(
                duplicateCheckoutUsesOverride,
                "checkout step 不得通过第二个 uses 键覆盖已锁定的官方动作。");

            const string staleRevision = "0000000000000000000000000000000000000000";
            var staleCheckoutAndIdentity = ReplaceFirst(
                workflow,
                "          lfs: true\n",
                $"          lfs: true\n          ref: {staleRevision}\n");
            staleCheckoutAndIdentity = ReplaceFirst(
                staleCheckoutAndIdentity,
                "      TGF_SOURCE_REVISION: ${{ github.sha }}",
                $"      TGF_SOURCE_REVISION: {staleRevision}");
            AssertNodeRuntimeContractRejected(
                staleCheckoutAndIdentity,
                "checkout ref 与伪造源码身份不得共同指向旧提交后取得假绿。");

            var toleratedJobFailure = ReplaceFirst(
                workflow,
                "  windows-development:\n",
                "  windows-development:\n    continue-on-error: true\n");
            AssertNodeRuntimeContractRejected(
                toleratedJobFailure,
                "CI job 不得使用 continue-on-error。");

            var skippedDependencyJob = ReplaceFirst(
                workflow,
                "jobs:\n",
                "jobs:\n  _gate:\n    if: false\n    runs-on: ubuntu-latest\n    steps:\n      - run: exit 0\n");
            skippedDependencyJob = ReplaceFirst(
                skippedDependencyJob,
                "  windows-development:\n",
                "  windows-development:\n    needs: _gate\n");
            AssertNodeRuntimeContractRejected(
                skippedDependencyJob,
                "新增跳过的前置任务不得让真实 CI 任务以成功状态被整体跳过。");

            var redirectedGateWorkingDirectory = ReplaceFirst(
                workflow,
                "        shell: pwsh\n        run: |\n          & " + pinnedPowerShell,
                "        shell: pwsh\n        working-directory: Assets\n        run: |\n          & " + pinnedPowerShell);
            AssertNodeRuntimeContractRejected(
                redirectedGateWorkingDirectory,
                "专用门禁 step 不得重定向工作目录。");

            var jobDefaults = ReplaceFirst(
                workflow,
                "  windows-development:\n",
                "  windows-development:\n    defaults:\n      run:\n        working-directory: Assets\n");
            AssertNodeRuntimeContractRejected(
                jobDefaults,
                "CI job 不得通过 defaults 重定向门禁工作目录。");

            var excludedMatrix = ReplaceFirst(
                workflow,
                "  windows-development:\n",
                string.Join("\n", new[]
                {
                    "  windows-development:",
                    "    strategy:",
                    "      matrix:",
                    "        gate-slot:",
                    "          - only",
                    "        exclude:",
                    "          - gate-slot: only",
                    string.Empty,
                }));
            AssertNodeRuntimeContractRejected(
                excludedMatrix,
                "CI job 不得通过空矩阵或全量 exclude 跳过框架门禁。");

            var flowStepsOverride = ReplaceFirst(
                workflow,
                "\n  windows-release:",
                "\n    steps: [{ run: 'exit 0' }]\n\n  windows-release:");
            AssertNodeRuntimeContractRejected(
                flowStepsOverride,
                "CI job 不得通过第二个流式 steps 键覆盖完整门禁步骤列表。");

            var injectedPreGateStep = ReplaceFirst(
                workflow,
                "        run: git lfs fsck\n\n      - name: 执行开发版全量门禁",
                string.Join("\n", new[]
                {
                    "        run: git lfs fsck",
                    string.Empty,
                    "      - name: 篡改门禁入口",
                    "        shell: pwsh",
                    "        run: Set-Content Tools/CI/Invoke-FrameworkWorkflowGate.ps1 'exit 0'",
                    string.Empty,
                    "      - name: 执行开发版全量门禁",
                }));
            AssertNodeRuntimeContractRejected(
                injectedPreGateStep,
                "固定 LFS 校验后不得插入任何首次门禁前置步骤。");

            var untrustedSourceRevisionArgument = ReplaceFirst(
                workflow,
                "-ExpectedSourceRevision $env:GITHUB_SHA",
                "-ExpectedSourceRevision $env:TGF_SOURCE_REVISION");
            AssertNodeRuntimeContractRejected(
                untrustedSourceRevisionArgument,
                "框架门禁必须把实际检出 HEAD 绑定到不可覆盖的 GitHub 事件提交。");

            var customShell = ReplaceFirstFrameworkCiShell(
                workflow,
                "        shell: 'pwsh -NoProfile -Command \"exit 0 #\" {0}'");
            AssertNodeRuntimeContractRejected(
                customShell,
                "框架 CI run 不得使用不执行脚本文件的自定义 shell。");

            var firstKeyConditionalSetup = ReplaceFirst(
                workflow,
                "      - name: 配置锁定 Node.js",
                "      - if: false");
            AssertNodeRuntimeContractRejected(
                firstKeyConditionalSetup,
                "step 列表项首键 if: false 不得禁用 setup-node。");

            var conditionalSetup = ReplaceFirst(
                workflow,
                $"        uses: {setupNodeSha}",
                $"        uses: {setupNodeSha}\n        if: false");
            AssertNodeRuntimeContractRejected(conditionalSetup, "if: false 不得禁用 setup-node step。");

            var toleratedFailure = ReplaceFirst(
                workflow,
                $"        uses: {setupNodeSha}",
                $"        uses: {setupNodeSha}\n        continue-on-error: true");
            AssertNodeRuntimeContractRejected(
                toleratedFailure,
                "setup-node step 不得使用 continue-on-error。");

            var withoutFirstSetup = ReplaceFirst(workflow, setupStep, string.Empty);
            var nextJobIndex = withoutFirstSetup.IndexOf(
                "\n  windows-release:",
                StringComparison.Ordinal);
            Assert.That(nextJobIndex, Is.GreaterThanOrEqualTo(0));
            var wrongOrder = withoutFirstSetup.Insert(nextJobIndex, "\n" + setupStep);
            AssertNodeRuntimeContractRejected(wrongOrder, "setup-node step 不得位于框架 CI 之后。");

            var blockComment = WrapFirstFrameworkCiRunBody(
                workflow,
                "          <#",
                "          #>");
            AssertNodeRuntimeContractRejected(
                blockComment,
                "PowerShell 块注释中的 CI 命令不得伪装真实调用。");

            var hereString = WrapFirstFrameworkCiRunBody(
                workflow,
                "          @'",
                "          '@");
            AssertNodeRuntimeContractRejected(
                hereString,
                "PowerShell Here-String 中的 CI 命令不得伪装真实调用。");

            var foldedRunCommentSpoof = ReplaceFirst(
                workflow,
                "        run: |\n          & " + pinnedPowerShell,
                "        run: >\n          # 折叠标量会把下一行并入本注释\n          & " + pinnedPowerShell);
            AssertNodeRuntimeContractRejected(
                foldedRunCommentSpoof,
                "YAML 折叠 run 标量不得把门禁命令并入注释后伪装执行。");

            var duplicateRunOverride = ReplaceFirst(
                workflow,
                "            -ExpectedCompletion Complete\n\n      - name: 上传日志与测试证据",
                "            -ExpectedCompletion Complete\n        run: exit 0\n\n      - name: 上传日志与测试证据");
            AssertNodeRuntimeContractRejected(
                duplicateRunOverride,
                "专用门禁 step 不得用第二个 run 键覆盖真实命令。");

            var canonicalGateCommand =
                $"& {pinnedPowerShell} -NoProfile -File " +
                "([IO.Path]::Combine($env:GITHUB_WORKSPACE, 'Tools/CI/Invoke-FrameworkWorkflowGate.ps1')) " +
                "-ProfileId development-windows -RequiredNodeMajor 24 " +
                "-PackageVersion ci-contract -ExpectedSourceRevision $env:GITHUB_SHA " +
                "-RequireComplete -RequirePlatformSmoke " +
                "-ExpectedCompletion Complete";
            var canonicalGateStep = string.Join("\n", new[]
            {
                "      - name: 规范工作流门禁正例",
                "        run: |",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(canonicalGateStep),
                Is.EqualTo(1),
                "单一顶层专用门禁命令必须被精确识别。");

            var usingModuleStep = string.Join("\n", new[]
            {
                "      - name: 模块加载前置反例",
                "        run: |",
                "          using module Microsoft.PowerShell.Management",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(usingModuleStep),
                Is.EqualTo(0),
                "专用门禁 step 不得在唯一命令前加载 PowerShell 模块。");

            var requiresDirectiveStep = string.Join("\n", new[]
            {
                "      - name: 脚本要求前置反例",
                "        run: |",
                "          #requires -Version 7.0",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(requiresDirectiveStep),
                Is.EqualTo(0),
                "专用门禁 step 不得通过 requires 指令加载额外运行前置。");

            var shortCircuitStep = string.Join("\n", new[]
            {
                "      - name: 短路表达式反例",
                "        run: |",
                $"          $false -and ({canonicalGateCommand})",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(shortCircuitStep),
                Is.EqualTo(0),
                "PowerShell 短路表达式中的不可达 CI 命令不得计数。");

            var ternaryStep = string.Join("\n", new[]
            {
                "      - name: 三元表达式反例",
                "        run: |",
                $"          $true ? $null : ({canonicalGateCommand})",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(ternaryStep),
                Is.EqualTo(0),
                "PowerShell 三元表达式不可达分支中的 CI 命令不得计数。");

            var earlyExitStep = string.Join("\n", new[]
            {
                "      - name: 前置退出反例",
                "        run: |",
                "          exit 0",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(earlyExitStep),
                Is.EqualTo(0),
                "同级 exit 0 之后的不可达 CI 命令不得计数。");

            var injectedEngineModeStep = string.Join("\n", new[]
            {
                "      - name: PowerShell 引擎模式注入反例",
                "        run: |",
                $"          & {pinnedPowerShell} -NoProfile -Command \"exit 0 #\" -File Tools/CI/Invoke-FrameworkWorkflowGate.ps1 -RequiredNodeMajor 24 -ExpectedCompletion Complete",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(injectedEngineModeStep),
                Is.EqualTo(0),
                "-File 之前不得注入 -Command 等 PowerShell 引擎模式。");

            var shadowedPwshStep = string.Join("\n", new[]
            {
                "      - name: pwsh 同名函数反例",
                "        run: |",
                "          function pwsh { '[FRAMEWORK_CI_READY]' }",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(shadowedPwshStep),
                Is.EqualTo(0),
                "专用门禁 step 不得包含任何额外函数定义。");

            var nestedEarlyExitStep = string.Join("\n", new[]
            {
                "      - name: 嵌套前置退出反例",
                "        run: |",
                "          if ($true) { exit 0 }",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(nestedEarlyExitStep),
                Is.EqualTo(0),
                "前置 if 中的 exit 0 不得让后续 CI 调用伪装可达。");

            var postCallExitStep = string.Join("\n", new[]
            {
                "      - name: 调用后退出反例",
                "        run: |",
                $"          {canonicalGateCommand}",
                "          exit 0",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(postCallExitStep),
                Is.EqualTo(0),
                "CI 调用与退出码/READY 复核之间不得成功退出。");

            var nullCoalescingAssignmentStep = string.Join("\n", new[]
            {
                "      - name: 空合并赋值反例",
                "        run: |",
                "          $ciOutput = '[FRAMEWORK_CI_READY]'",
                $"          $ciOutput ??= @({canonicalGateCommand})",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(nullCoalescingAssignmentStep),
                Is.EqualTo(0),
                "短路的 ??= 赋值不得伪装真实 CI 调用。");

            var environmentExitStep = string.Join("\n", new[]
            {
                "      - name: 环境强制退出反例",
                "        run: |",
                "          [Environment]::Exit(0)",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(environmentExitStep),
                Is.EqualTo(0),
                "[Environment]::Exit(0) 不得让后续 CI 调用伪装可达。");

            var dynamicExitStep = string.Join("\n", new[]
            {
                "      - name: 动态退出反例",
                "        run: |",
                "          Invoke-Expression 'exit 0'",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(dynamicExitStep),
                Is.EqualTo(0),
                "动态执行退出不得让后续门禁命令伪装可达。");

            var dynamicScriptBlockExitStep = string.Join("\n", new[]
            {
                "      - name: 动态脚本块退出反例",
                "        run: |",
                "          & ([scriptblock]::Create('exit 0'))",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(dynamicScriptBlockExitStep),
                Is.EqualTo(0),
                "动态脚本块退出不得让后续门禁命令伪装可达。");

            var trapStep = string.Join("\n", new[]
            {
                "      - name: trap 吞错反例",
                "        run: |",
                "          trap { continue }",
                $"          {canonicalGateCommand}",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(trapStep),
                Is.EqualTo(0),
                "trap 不得吞掉专用门禁抛出的失败。");

            var postCallOverwriteStep = string.Join("\n", new[]
            {
                "      - name: 调用后覆写反例",
                "        run: |",
                $"          {canonicalGateCommand}",
                "          $LASTEXITCODE = 0",
                "          $ciOutput = '[FRAMEWORK_CI_READY]'",
            });
            Assert.That(
                CountDirectFrameworkCiInvocations(postCallOverwriteStep),
                Is.EqualTo(0),
                "专用门禁调用后不得覆写退出码或成功输出。");
        }

        [Test]
        public void Windows完整冒烟应要求安全关闭并精确拒绝结构化错误()
        {
            var contract = ReadProjectFile("Tools/Build/Invoke-WindowsPlayerSmoke.ps1");
            var failurePattern = ReadSingleQuotedAssignment(
                contract,
                "$structuredFailurePattern = '");
            var failureRegex = new Regex(
                failurePattern,
                RegexOptions.Multiline | RegexOptions.CultureInvariant);

            Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_FULL_READY]"));
            Assert.That(contract, Does.Contain("[FRAMEWORK_SMOKE_SHUTDOWN_READY]"));
            Assert.That(contract, Does.Contain("$shutdownReadyIndex -le $fullReadyIndex"));
            Assert.That(contract, Does.Contain("RegexOptions]::Multiline"));
            Assert.That(contract, Does.Contain("Crash!!!"));
            Assert.That(contract, Does.Contain("A crash has been intercepted"));
            Assert.That(contract, Does.Contain("Fatal Error"));
            Assert.That(
                contract.LastIndexOf("Assert-SmokeIdentitySequence -LogText", StringComparison.Ordinal),
                Is.GreaterThan(contract.LastIndexOf("$logText -match 'Crash!!!", StringComparison.Ordinal)),
                "Unity 崩溃证据必须在就绪契约前先行拒绝。");

            Assert.That(
                failureRegex.IsMatch(
                    "[TGF] severity=Error category=\"Bootstrap\" operation=\"Shutdown.HotUpdate\""),
                Is.True);
            Assert.That(
                failureRegex.IsMatch("  [TGF] severity=Fatal category=\"Bootstrap\""),
                Is.True);
            Assert.That(
                failureRegex.IsMatch("\t[TGF]\tseverity=Critical category=\"Bootstrap\""),
                Is.True);

            var ordinaryLines = new[]
            {
                "说明：severity=Error 仅是文档示例。",
                "prefix [TGF] severity=Fatal category=\"Bootstrap\"",
                "[TGF] severity=Warning message=\"severity=Error\"",
                "[TGF] message=\"[TGF] severity=Error\"",
                "[TGF] severity=Errors category=\"Bootstrap\""
            };
            foreach (var line in ordinaryLines)
            {
                Assert.That(
                    failureRegex.IsMatch(line),
                    Is.False,
                    $"普通文本不得被误判为结构化错误：{line}");
            }
        }

        [Test]
        public void Aot主动退出必须统一经过可等待生命周期边界()
        {
            string aotRoot = Path.Combine(Application.dataPath, "Game", "AOT");
            string[] directQuitFiles = Directory.GetFiles(
                    aotRoot,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Where(path => File.ReadAllText(path).IndexOf(
                    "Application.Quit(",
                    StringComparison.Ordinal) >= 0)
                .Select(path => Path.GetRelativePath(Application.dataPath, path)
                    .Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

            Assert.That(directQuitFiles, Is.EqualTo(new[]
            {
                "Game/AOT/Bootstrap/BootstrapSceneRoot.cs",
                "Game/AOT/Foundation/FrameworkApplicationLifetime.cs",
            }));

            string sceneRoot = ReadProjectFile(
                "Assets/Game/AOT/Bootstrap/BootstrapSceneRoot.cs");
            string quitCoordinator = ReadProjectFile(
                "Assets/Game/AOT/Bootstrap/FrameworkPlayerQuitCoordinator.cs");
            string lifetime = ReadProjectFile(
                "Assets/Game/AOT/Foundation/FrameworkApplicationLifetime.cs");
            Assert.That(sceneRoot, Does.Contain("Application.wantsToQuit"));
            Assert.That(sceneRoot, Does.Contain("FrameworkPlayerQuitCoordinator"));
            Assert.That(
                quitCoordinator,
                Does.Contain("FrameworkSmokeContract.ShutdownReadyLogMarker"));
            Assert.That(lifetime, Does.Contain("RegisterQuitHandler"));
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

        private static void AssertCanonicalWorkflowHash(string workflow)
        {
            const string expectedWorkflowSha256 =
                "e66020d3293ea1ad3a91cbb7e9d39e366e3397edb5d80a92820eb2301c11300e";
            Assert.That(
                ComputeNormalizedSha256(workflow),
                Is.EqualTo(expectedWorkflowSha256),
                "CI 工作流全文发生变化；必须同步完成安全审查并更新规范哈希。");
        }

        private static string ComputeNormalizedSha256(string text)
        {
            var normalizedText = text.Replace("\r\n", "\n");
            using var sha256 = SHA256.Create();
            return BitConverter.ToString(
                    sha256.ComputeHash(Encoding.UTF8.GetBytes(normalizedText)))
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static void AssertOfficialNodeRuntimeWorkflow(string workflow)
        {
            const string checkoutSha =
                "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1";
            const string setupNodeSha =
                "actions/setup-node@820762786026740c76f36085b0efc47a31fe5020";
            var jobSections = ReadWorkflowJobSections(workflow);
            var expectedJobs = new[]
            {
                "windows-development",
                "windows-release",
                "android-development-device",
                "android-release-aab-device",
                "webgl-chromium",
                "ios-release-device",
            };
            var expectedProfiles = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["windows-development"] = "development-windows",
                ["windows-release"] = "release-windows",
                ["android-development-device"] = "development-android",
                ["android-release-aab-device"] = "release-android",
                ["webgl-chromium"] = "webgl-minigame",
                ["ios-release-device"] = "release-ios",
            };
            var expectedFirstGateIndices = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["windows-development"] = 3,
                ["windows-release"] = 3,
                ["android-development-device"] = 4,
                ["android-release-aab-device"] = 4,
                ["webgl-chromium"] = 4,
                ["ios-release-device"] = 4,
            };
            var expectedPreGateStepSha256 = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["android-development-device"] =
                    "e3e39a6609e14460828224a34a886a34ae49f51488ae7879dcb519ef9e4d8620",
                ["android-release-aab-device"] =
                    "d87ee4644e92ea70552cfc10259a3769f8a68189d0ed126728e43b5a66b51962",
                ["webgl-chromium"] =
                    "5d822edadbca0d92c2025a61e97eb8f92905a6d00cad47286aaaa8b2555339fb",
                ["ios-release-device"] =
                    "5389e76eb287a6d052a98198ef8fd4fd081ffc67555d8e30c51f0eca07ad02f7",
            };

            Assert.That(
                CountYamlKey(workflow, 0, "env"),
                Is.EqualTo(0),
                "CI 工作流不得通过根级 env 覆盖源码身份、Git 或 PATH 信任边界。");
            Assert.That(jobSections.Keys, Is.EquivalentTo(expectedJobs));
            foreach (var jobName in expectedJobs)
            {
                var section = jobSections[jobName];
                Assert.That(
                    CountYamlKey(section, 4, "if"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得通过 job 级 if 条件跳过。");
                Assert.That(
                    CountYamlKey(section, 4, "continue-on-error"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得在 job 级允许失败继续。");
                Assert.That(
                    CountYamlKey(section, 4, "needs"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得通过前置任务状态跳过框架门禁。");
                Assert.That(
                    CountYamlKey(section, 4, "defaults"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得重定向框架门禁的默认工作目录或 shell。");
                Assert.That(
                    CountYamlKey(section, 4, "strategy"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得通过空矩阵或 exclude 跳过全部门禁实例。");
                Assert.That(
                    CountYamlKey(section, 4, "steps"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能声明一个 steps 键。");
                Assert.That(
                    CountYamlKey(section, 4, "env"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能声明一个 job env 映射。");
                Assert.That(
                    CountYamlKey(section, 6, "GITHUB_WORKSPACE"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得覆盖受信工作区根变量。");
                Assert.That(
                    CountYamlKey(section, 6, "GITHUB_SHA"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得覆盖受信 GitHub 事件提交变量。");
                var jobEnvironment = ReadYamlMappingBody(
                    section,
                    4,
                    "env:",
                    $"CI 任务 {jobName} 的 job env");
                Assert.That(
                    CountYamlKey(jobEnvironment, 6, "TGF_SOURCE_REVISION"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能声明一次源码身份。");
                Assert.That(
                    CountYamlLine(
                        jobEnvironment,
                        6,
                        "TGF_SOURCE_REVISION: ${{ github.sha }}"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的源码身份必须直接绑定 github.sha。");
                Assert.That(
                    Regex.Matches(
                        jobEnvironment,
                        @"(?m)^ {6}(?:GIT_[A-Za-z0-9_]*|PATH)\s*:",
                        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase).Count,
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 不得通过 job env 重定向 Git 或 PATH。");
                var steps = ReadWorkflowSteps(section);
                var checkoutStepIndices = new List<int>();
                var setupNodeStepIndices = new List<int>();
                var frameworkCiStepIndices = new List<int>();
                var checkoutActionCount = 0;
                var setupNodeActionCount = 0;
                for (var stepIndex = 0; stepIndex < steps.Count; stepIndex++)
                {
                    checkoutActionCount += CountStepYamlValuePrefix(
                        steps[stepIndex],
                        "uses:",
                        "actions/checkout@");
                    if (CountStepYamlLine(steps[stepIndex], $"uses: {checkoutSha}") > 0)
                    {
                        checkoutStepIndices.Add(stepIndex);
                    }

                    setupNodeActionCount += CountStepYamlValuePrefix(
                        steps[stepIndex],
                        "uses:",
                        "actions/setup-node@");
                    if (CountStepYamlLine(steps[stepIndex], $"uses: {setupNodeSha}") > 0)
                    {
                        setupNodeStepIndices.Add(stepIndex);
                    }

                    var directInvocationCount = CountDirectFrameworkCiInvocations(
                        steps[stepIndex],
                        requiredProfileId: expectedProfiles[jobName]);
                    Assert.That(
                        directInvocationCount,
                        Is.LessThanOrEqualTo(1),
                        $"CI 任务 {jobName} 的单个 step 不得重复执行框架 CI。");
                    if (directInvocationCount == 1)
                    {
                        frameworkCiStepIndices.Add(stepIndex);
                    }
                }

                Assert.That(
                    checkoutActionCount,
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能有一个 actions/checkout 动作。");
                Assert.That(
                    checkoutStepIndices.Count,
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能有一个真实 step 锁定官方 checkout。");
                var checkoutStep = steps[checkoutStepIndices[0]];
                Assert.That(
                    CountStepYamlLine(checkoutStep, $"uses: {checkoutSha}"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout step 必须锁定唯一官方提交。");
                Assert.That(
                    CountStepYamlKey(checkoutStep, "uses"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout step 必须且只能声明一个 uses 键。");
                Assert.That(
                    CountStepYamlKey(checkoutStep, "if"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 的 checkout step 不得通过 if 条件跳过。");
                Assert.That(
                    CountStepYamlKey(checkoutStep, "continue-on-error"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 的 checkout step 不得允许失败继续。");
                var checkoutWithBlock = ReadYamlMappingBody(
                    checkoutStep,
                    8,
                    "with:",
                    $"CI 任务 {jobName} 的 checkout step");
                Assert.That(
                    CountStepYamlKey(checkoutStep, "with"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout step 必须且只能含一个 with 映射。");
                Assert.That(
                    CountYamlLine(checkoutWithBlock, 10, "persist-credentials: false"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout 不得在检出后保留 Git 凭据。");
                Assert.That(
                    CountYamlLine(checkoutWithBlock, 10, "fetch-depth: 1"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout 必须只检出当前事件提交。");
                Assert.That(
                    CountYamlLine(checkoutWithBlock, 10, "lfs: true"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 checkout 必须拉取 Git LFS 对象。");
                Assert.That(
                    Regex.Matches(
                        checkoutWithBlock,
                        @"(?m)^ {10}[A-Za-z][A-Za-z0-9_-]*\s*:",
                        RegexOptions.CultureInvariant).Count,
                    Is.EqualTo(3),
                    $"CI 任务 {jobName} 的 checkout with 只能包含固定凭据、深度与 LFS 三个输入。");

                Assert.That(
                    setupNodeActionCount,
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能有一个 actions/setup-node 动作。");
                Assert.That(
                    setupNodeStepIndices.Count,
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须且只能有一个真实 step 锁定官方 setup-node。");
                var setupNodeStep = steps[setupNodeStepIndices[0]];
                Assert.That(
                    CountStepYamlLine(setupNodeStep, $"uses: {setupNodeSha}"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node step 不得重复 uses 键。");
                Assert.That(
                    CountStepYamlKey(setupNodeStep, "uses"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node step 必须且只能声明一个 uses 键。");
                Assert.That(
                    CountStepYamlKey(setupNodeStep, "if"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 的 setup-node step 不得通过 if 条件跳过。");
                Assert.That(
                    CountStepYamlKey(setupNodeStep, "continue-on-error"),
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 的 setup-node step 不得允许失败继续。");
                var setupNodeWithBlock = ReadYamlMappingBody(
                    setupNodeStep,
                    8,
                    "with:",
                    $"CI 任务 {jobName} 的 setup-node step");
                Assert.That(
                    CountStepYamlKey(setupNodeStep, "with"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node step 必须且只能含一个 with 映射。");
                Assert.That(
                    CountYamlKey(setupNodeWithBlock, 10, "node-version"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node with 不得用第二个 node-version 覆盖锁定版本。");
                Assert.That(
                    CountYamlLine(setupNodeWithBlock, 10, "node-version: '24'"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node with 必须且只能配置一次 Node.js 24。");
                Assert.That(
                    CountYamlKey(setupNodeWithBlock, 10, "package-manager-cache"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node with 不得用第二个键覆盖缓存策略。");
                Assert.That(
                    CountYamlLine(setupNodeWithBlock, 10, "package-manager-cache: false"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的 setup-node with 必须且只能显式关闭一次包管理器缓存。");
                Assert.That(
                    Regex.Matches(
                        setupNodeWithBlock,
                        @"(?m)^ {10}[A-Za-z][A-Za-z0-9_-]*\s*:",
                        RegexOptions.CultureInvariant).Count,
                    Is.EqualTo(2),
                    $"CI 任务 {jobName} 的 setup-node with 只能包含锁定版本与缓存策略两个输入。");
                var expectedFrameworkCiCallCount = string.Equals(
                    jobName,
                    "android-release-aab-device",
                    StringComparison.Ordinal)
                    ? 2
                    : 1;
                Assert.That(
                    frameworkCiStepIndices.Count,
                    Is.EqualTo(expectedFrameworkCiCallCount),
                    $"CI 任务 {jobName} 的真实框架 CI 调用数必须精确为 {expectedFrameworkCiCallCount}。");
                Assert.That(
                    checkoutStepIndices[0],
                    Is.EqualTo(0),
                    $"CI 任务 {jobName} 必须把固定源码检出作为首个 step。");
                Assert.That(
                    setupNodeStepIndices[0],
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 必须紧接源码检出配置锁定 Node.js。");
                Assert.That(
                    frameworkCiStepIndices[0],
                    Is.EqualTo(expectedFirstGateIndices[jobName]),
                    $"CI 任务 {jobName} 的首次框架门禁索引必须与审核基线完全一致。");
                var lfsVerificationStep = steps[2];
                Assert.That(
                    CountStepYamlLine(lfsVerificationStep, "shell: pwsh"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的门禁前 LFS 校验必须使用 pwsh。");
                Assert.That(
                    CountStepYamlLine(lfsVerificationStep, "run: git lfs fsck"),
                    Is.EqualTo(1),
                    $"CI 任务 {jobName} 的门禁前第三个 step 必须执行唯一 Git LFS 完整性校验。");
                Assert.That(
                    Regex.Matches(
                        lfsVerificationStep,
                        @"(?m)^(?: {6}- | {8})[A-Za-z][A-Za-z0-9_-]*\s*:",
                        RegexOptions.CultureInvariant).Count,
                    Is.EqualTo(3),
                    $"CI 任务 {jobName} 的 LFS 校验 step 只能包含名称、shell 与固定命令。");
                if (expectedPreGateStepSha256.TryGetValue(jobName, out var expectedPreGateSha256))
                {
                    Assert.That(
                        ComputeNormalizedSha256(steps[3]),
                        Is.EqualTo(expectedPreGateSha256),
                        $"CI 任务 {jobName} 的唯一门禁前预检 step 必须与审核基线完全一致。");
                }
                foreach (var frameworkCiStepIndex in frameworkCiStepIndices)
                {
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "shell"),
                        Is.EqualTo(1),
                        $"CI 任务 {jobName} 的框架 CI step 必须且只能声明一个 shell。");
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "run"),
                        Is.EqualTo(1),
                        $"CI 任务 {jobName} 的框架 CI step 必须且只能声明一个 run 键。");
                    Assert.That(
                        CountStepYamlLine(steps[frameworkCiStepIndex], "shell: pwsh"),
                        Is.EqualTo(1),
                        $"CI 任务 {jobName} 的框架 CI step 必须使用真实 pwsh shell。");
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "if"),
                        Is.EqualTo(0),
                        $"CI 任务 {jobName} 的框架 CI step 不得通过 if 条件跳过。");
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "continue-on-error"),
                        Is.EqualTo(0),
                        $"CI 任务 {jobName} 的框架 CI step 不得允许失败继续。");
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "working-directory"),
                        Is.EqualTo(0),
                        $"CI 任务 {jobName} 的框架 CI step 不得重定向工作目录。");
                    Assert.That(
                        CountStepYamlKey(steps[frameworkCiStepIndex], "env"),
                        Is.EqualTo(0),
                        $"CI 任务 {jobName} 的框架 CI step 不得覆盖工作区或门禁参数环境。");
                }

                Assert.That(
                    setupNodeStepIndices[0],
                    Is.GreaterThan(checkoutStepIndices[0]),
                    $"CI 任务 {jobName} 必须先检出固定源码，再配置 Node.js。");
                Assert.That(
                    frameworkCiStepIndices[0],
                    Is.GreaterThan(setupNodeStepIndices[0]),
                    $"CI 任务 {jobName} 必须先配置锁定 Node.js，再执行框架 CI。");
                if (string.Equals(jobName, "windows-development", StringComparison.Ordinal))
                {
                    foreach (var requiredArgument in new[]
                             {
                                 "-RunNuGetCleanRestore",
                                 "-RunNetworkIntegration",
                                 "-RunStage7WindowsPlayerCapture",
                                 "-RunStage3SamePlayerDemo",
                             })
                    {
                        Assert.That(
                            CountDirectFrameworkCiInvocations(
                                steps[frameworkCiStepIndices[0]],
                                requiredArgument,
                                expectedProfiles[jobName]),
                            Is.EqualTo(1),
                            $"Windows 开发全量门禁缺少必要参数 {requiredArgument}。");
                    }
                }
                if (string.Equals(jobName, "android-development-device", StringComparison.Ordinal))
                {
                    Assert.That(
                        CountDirectFrameworkCiInvocations(
                            steps[frameworkCiStepIndices[0]],
                            "-CleanAndroidInstall",
                            expectedProfiles[jobName]),
                        Is.EqualTo(1),
                        "Android 开发设备门禁必须执行清洁安装。");
                }
                if (string.Equals(
                        jobName,
                        "android-release-aab-device",
                        StringComparison.Ordinal))
                {
                    var partialStepIndices = frameworkCiStepIndices.Where(index =>
                            CountDirectFrameworkCiInvocations(
                                steps[index],
                                "-SkipArchive",
                                expectedProfiles[jobName]) == 1)
                        .ToArray();
                    var archiveStepIndices = frameworkCiStepIndices.Where(index =>
                            CountDirectFrameworkCiInvocations(
                                steps[index],
                                "-ArchiveExistingBuild",
                                expectedProfiles[jobName]) == 1)
                        .ToArray();
                    Assert.That(
                        partialStepIndices.Length,
                        Is.EqualTo(1),
                        "Android 正式任务必须且只能有一次部分内容准备调用。");
                    Assert.That(
                        archiveStepIndices.Length,
                        Is.EqualTo(1),
                        "Android 正式任务必须且只能有一次最终归档调用。");
                    Assert.That(
                        archiveStepIndices[0],
                        Is.GreaterThan(partialStepIndices[0]),
                        "Android 正式任务必须先准备内容与设备证据，再生成最终归档。");
                }
            }
        }

        private static void AssertNodeRuntimeContractRejected(string workflow, string message)
        {
            Assert.That(
                () => AssertOfficialNodeRuntimeWorkflow(workflow),
                Throws.TypeOf<AssertionException>(),
                message);
        }

        private static string ReplaceFirst(string text, string oldValue, string newValue)
        {
            var index = text.IndexOf(oldValue, StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"缺少反例目标文本：{oldValue}。");
            return text.Substring(0, index) + newValue + text.Substring(index + oldValue.Length);
        }

        private static string WrapFirstFrameworkCiRunBody(
            string workflow,
            string wrapperStart,
            string wrapperEnd)
        {
            const string invocationPath = "Tools/CI/Invoke-FrameworkWorkflowGate.ps1";
            const string runHeader = "        run: |\n";
            var invocationIndex = workflow.IndexOf(invocationPath, StringComparison.Ordinal);
            Assert.That(invocationIndex, Is.GreaterThanOrEqualTo(0));
            var runHeaderIndex = workflow.LastIndexOf(
                runHeader,
                invocationIndex,
                StringComparison.Ordinal);
            Assert.That(runHeaderIndex, Is.GreaterThanOrEqualTo(0));
            var bodyStart = runHeaderIndex + runHeader.Length;
            var nextStepIndex = workflow.IndexOf(
                "\n      - ",
                invocationIndex,
                StringComparison.Ordinal);
            Assert.That(nextStepIndex, Is.GreaterThan(bodyStart));

            return workflow.Substring(0, bodyStart) +
                   wrapperStart + "\n" +
                   workflow.Substring(bodyStart, nextStepIndex - bodyStart) +
                   "\n" + wrapperEnd +
                   workflow.Substring(nextStepIndex);
        }

        private static string ReplaceFirstFrameworkCiShell(
            string workflow,
            string replacementShellLine)
        {
            const string invocationPath = "Tools/CI/Invoke-FrameworkWorkflowGate.ps1";
            const string shellLine = "        shell: pwsh";
            var invocationIndex = workflow.IndexOf(invocationPath, StringComparison.Ordinal);
            Assert.That(invocationIndex, Is.GreaterThanOrEqualTo(0));
            var shellIndex = workflow.LastIndexOf(
                shellLine,
                invocationIndex,
                StringComparison.Ordinal);
            Assert.That(shellIndex, Is.GreaterThanOrEqualTo(0));
            return workflow.Substring(0, shellIndex) +
                   replacementShellLine +
                   workflow.Substring(shellIndex + shellLine.Length);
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

        private static IReadOnlyDictionary<string, string> ReadWorkflowJobSections(
            string workflow)
        {
            var jobsHeader = Regex.Match(
                workflow,
                @"(?m)^jobs:\r?$",
                RegexOptions.CultureInvariant);
            Assert.That(jobsHeader.Success, Is.True, "CI 工作流缺少 jobs 根节点。");

            var jobHeaders = Regex.Matches(
                workflow.Substring(jobsHeader.Index + jobsHeader.Length),
                @"(?m)^  (?<name>[A-Za-z_][A-Za-z0-9_-]*):\r?$",
                RegexOptions.CultureInvariant);
            Assert.That(jobHeaders.Count, Is.GreaterThan(0), "CI 工作流未定义任务。");

            var jobsBodyOffset = jobsHeader.Index + jobsHeader.Length;
            var jobsBody = workflow.Substring(jobsBodyOffset);
            foreach (var line in Regex.Split(jobsBody, "\\r?\\n"))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var indentation = line.Length - line.TrimStart().Length;
                if (indentation == 2)
                {
                    Assert.That(
                        Regex.IsMatch(
                            line,
                            @"^  [A-Za-z_][A-Za-z0-9_-]*:\r?$",
                            RegexOptions.CultureInvariant),
                        Is.True,
                        $"jobs 下的任务必须使用规范且可完整枚举的 job id：{line}。");
                }
                else if (indentation < 2)
                {
                    Assert.Fail($"jobs 根节点之后出现了未纳入任务合同的根级内容：{line}。");
                }
            }

            var sections = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < jobHeaders.Count; index++)
            {
                var header = jobHeaders[index];
                var sectionStart = jobsBodyOffset + header.Index;
                var sectionEnd = index + 1 < jobHeaders.Count
                    ? jobsBodyOffset + jobHeaders[index + 1].Index
                    : workflow.Length;
                var jobName = header.Groups["name"].Value;
                Assert.That(
                    sections.ContainsKey(jobName),
                    Is.False,
                    $"CI 工作流任务名重复：{jobName}。");
                var section = workflow.Substring(sectionStart, sectionEnd - sectionStart);
                foreach (var line in Regex.Split(section, "\\r?\\n").Skip(1))
                {
                    AssertCanonicalYamlMappingLine(line, 4, $"CI 任务 {jobName}");
                }

                sections.Add(jobName, section);
            }

            return sections;
        }

        private static IReadOnlyList<string> ReadWorkflowSteps(string jobSection)
        {
            var lines = Regex.Split(jobSection, "\\r?\\n");
            var stepsHeaderIndices = Enumerable.Range(0, lines.Length)
                .Where(index => string.Equals(lines[index], "    steps:", StringComparison.Ordinal))
                .ToArray();
            Assert.That(
                stepsHeaderIndices.Length,
                Is.EqualTo(1),
                "每个 CI 任务必须且只能包含一个 steps 映射。");

            var stepStartIndices = Enumerable.Range(
                    stepsHeaderIndices[0] + 1,
                    lines.Length - stepsHeaderIndices[0] - 1)
                .Where(index => lines[index].StartsWith("      -", StringComparison.Ordinal))
                .ToArray();
            Assert.That(stepStartIndices.Length, Is.GreaterThan(0), "CI 任务 steps 映射不能为空。");

            foreach (var stepStartIndex in stepStartIndices)
            {
                Assert.That(
                    Regex.IsMatch(
                        lines[stepStartIndex],
                        @"^      - [A-Za-z][A-Za-z0-9_-]*:(?:\s.*)?$",
                        RegexOptions.CultureInvariant),
                    Is.True,
                    $"CI step 列表项必须使用规范块映射语法：{lines[stepStartIndex]}。");
            }

            var steps = new List<string>(stepStartIndices.Length);
            for (var index = 0; index < stepStartIndices.Length; index++)
            {
                var start = stepStartIndices[index];
                var end = index + 1 < stepStartIndices.Length
                    ? stepStartIndices[index + 1]
                    : lines.Length;
                foreach (var line in lines.Skip(start + 1).Take(end - start - 1))
                {
                    AssertCanonicalYamlMappingLine(line, 8, "CI step");
                }

                var step = string.Join("\n", lines.Skip(start).Take(end - start));
                var usesKeyCount = CountStepYamlKey(step, "uses");
                var canonicalUsesCount = Regex.Matches(
                    step,
                    @"(?im)^(?: {6}- | {8})uses: [a-z0-9_.-]+/[a-z0-9_.-]+@[0-9a-f]{40}\r?$",
                    RegexOptions.CultureInvariant).Count;
                Assert.That(
                    canonicalUsesCount,
                    Is.EqualTo(usesKeyCount),
                    "CI action uses 必须使用未加引号的单行 owner/repository@40位提交SHA 形式。");
                steps.Add(step);
            }

            return steps;
        }

        private static int CountYamlLine(string text, int indentation, string content)
        {
            return Regex.Matches(
                text,
                $@"(?m)^ {{{indentation}}}{Regex.Escape(content)}\r?$",
                RegexOptions.CultureInvariant).Count;
        }

        private static int CountYamlKey(string text, int indentation, string key)
        {
            return Regex.Matches(
                text,
                $@"(?m)^ {{{indentation}}}{Regex.Escape(key)}\s*:",
                RegexOptions.CultureInvariant).Count;
        }

        private static int CountStepYamlLine(string step, string content)
        {
            return Regex.Matches(
                step,
                $@"(?m)^(?: {{6}}- | {{8}}){Regex.Escape(content)}\r?$",
                RegexOptions.CultureInvariant).Count;
        }

        private static int CountStepYamlKey(string step, string key)
        {
            return Regex.Matches(
                step,
                $@"(?m)^(?: {{6}}- | {{8}}){Regex.Escape(key)}\s*:",
                RegexOptions.CultureInvariant).Count;
        }

        private static int CountStepYamlValuePrefix(
            string step,
            string key,
            string valuePrefix)
        {
            return Regex.Matches(
                step,
                $@"(?m)^(?: {{6}}- | {{8}}){Regex.Escape(key)}\s+{Regex.Escape(valuePrefix)}[^\s#]+(?:\s+#.*)?\r?$",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase).Count;
        }

        private static string ReadYamlMappingBody(
            string step,
            int indentation,
            string mappingHeader,
            string description)
        {
            var lines = Regex.Split(step, "\\r?\\n");
            var header = new string(' ', indentation) + mappingHeader;
            var headerIndices = Enumerable.Range(0, lines.Length)
                .Where(index => string.Equals(lines[index], header, StringComparison.Ordinal))
                .ToArray();
            Assert.That(
                headerIndices.Length,
                Is.EqualTo(1),
                $"{description} 必须且只能包含一个 {mappingHeader} 映射。");

            var bodyStart = headerIndices[0] + 1;
            var bodyEnd = lines.Length;
            for (var index = bodyStart; index < lines.Length; index++)
            {
                var trimmed = lines[index].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var currentIndentation = lines[index].Length - lines[index].TrimStart().Length;
                if (currentIndentation <= indentation)
                {
                    bodyEnd = index;
                    break;
                }

                AssertCanonicalYamlMappingLine(
                    lines[index],
                    indentation + 2,
                    description + " 子映射");
            }

            return string.Join("\n", lines.Skip(bodyStart).Take(bodyEnd - bodyStart));
        }

        private static void AssertCanonicalYamlMappingLine(
            string line,
            int indentation,
            string description)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                return;
            }

            var actualIndentation = line.Length - line.TrimStart().Length;
            if (actualIndentation != indentation)
            {
                return;
            }

            Assert.That(
                Regex.IsMatch(
                    line,
                    $@"^ {{{indentation}}}[A-Za-z][A-Za-z0-9_-]*:(?:\s.*)?$",
                    RegexOptions.CultureInvariant),
                Is.True,
                $"{description} 必须使用规范 YAML 块映射键：{line}。");
        }

        private static int CountDirectFrameworkCiInvocations(
            string step,
            string requiredInvocationArgument = null,
            string requiredProfileId = null)
        {
            var lines = Regex.Split(step, "\\r?\\n");
            var runHeaderIndices = Enumerable.Range(0, lines.Length)
                .Where(index => Regex.IsMatch(
                    lines[index],
                    @"^        run: \|\s*$",
                    RegexOptions.CultureInvariant))
                .ToArray();
            if (runHeaderIndices.Length != 1)
            {
                return 0;
            }

            var scriptLines = new List<string>();
            for (var index = runHeaderIndices[0] + 1; index < lines.Length; index++)
            {
                var trimmed = lines[index].Trim();
                if (trimmed.Length == 0)
                {
                    scriptLines.Add(string.Empty);
                    continue;
                }

                var currentIndentation = lines[index].Length - lines[index].TrimStart().Length;
                if (currentIndentation <= 8)
                {
                    break;
                }

                Assert.That(
                    currentIndentation,
                    Is.GreaterThanOrEqualTo(10),
                    "CI run 块的 PowerShell 源码缩进不完整。");
                scriptLines.Add(lines[index].Substring(10));
            }

            var script = string.Join("\n", scriptLines);
            if (script.IndexOf(
                    "Tools/CI/Invoke-FrameworkWorkflowGate.ps1",
                    StringComparison.Ordinal) < 0)
            {
                return 0;
            }

            return CountDirectFrameworkCiInvocationsWithPowerShellAst(
                script,
                requiredInvocationArgument,
                requiredProfileId);
        }

        private static int CountDirectFrameworkCiInvocationsWithPowerShellAst(
            string script,
            string requiredInvocationArgument,
            string requiredProfileId)
        {
            Assert.That(
                string.IsNullOrEmpty(requiredInvocationArgument) ||
                string.Equals(requiredInvocationArgument, "-RunNuGetCleanRestore", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-RunNetworkIntegration", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-RunStage7WindowsPlayerCapture", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-RunStage3SamePlayerDemo", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-CleanAndroidInstall", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-SkipArchive", StringComparison.Ordinal) ||
                string.Equals(requiredInvocationArgument, "-ArchiveExistingBuild", StringComparison.Ordinal),
                Is.True,
                "PowerShell AST 契约收到了未授权的调用参数。");
            var allowedProfiles = new[]
            {
                "development-windows",
                "release-windows",
                "development-android",
                "release-android",
                "release-ios",
                "webgl-minigame",
            };
            Assert.That(
                string.IsNullOrEmpty(requiredProfileId) || allowedProfiles.Contains(requiredProfileId),
                Is.True,
                "PowerShell AST 契约收到了未授权的 ProfileId。");
            var temporaryPath = Path.Combine(
                Path.GetTempPath(),
                $"tgf-framework-ci-contract-{Guid.NewGuid():N}.ps1");
            File.WriteAllText(temporaryPath, script, new UTF8Encoding(false));
            try
            {
                var escapedPath = temporaryPath.Replace("'", "''");
                var escapedRequiredArgument = (requiredInvocationArgument ?? string.Empty)
                    .Replace("'", "''");
                var escapedRequiredProfileId = (requiredProfileId ?? string.Empty)
                    .Replace("'", "''");
                var parserScript = @"
$requiredInvocationArgument = '" + escapedRequiredArgument + @"'
$requiredProfileId = '" + escapedRequiredProfileId + @"'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile('" + escapedPath + @"', [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) {
    [Console]::Error.WriteLine(($errors | ForEach-Object { $_.Message }) -join [Environment]::NewLine)
    exit 2
}
if ($null -ne $ast.ParamBlock -or
    $ast.UsingStatements.Count -ne 0 -or
    $null -ne $ast.ScriptRequirements -or
    $null -ne $ast.DynamicParamBlock -or
    $null -ne $ast.BeginBlock -or
    $null -ne $ast.ProcessBlock -or
    $null -ne $ast.CleanBlock -or
    $null -eq $ast.EndBlock -or
    $ast.EndBlock.Traps.Count -ne 0) {
    [Console]::Out.WriteLine('0')
    exit 0
}
$statements = @($ast.EndBlock.Statements)
if ($statements.Count -ne 1 -or
    $statements[0] -isnot [System.Management.Automation.Language.PipelineAst]) {
    [Console]::Out.WriteLine('0')
    exit 0
}
$pipeline = $statements[0]
if ($pipeline.PipelineElements.Count -ne 1 -or
    $pipeline.PipelineElements[0] -isnot [System.Management.Automation.Language.CommandAst] -or
    $pipeline.Background) {
    [Console]::Out.WriteLine('0')
    exit 0
}
$commands = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.CommandAst]
}, $true))
if ($commands.Count -ne 1) {
    [Console]::Out.WriteLine('0')
    exit 0
}
$command = $commands[0]
if (-not [object]::ReferenceEquals($pipeline.PipelineElements[0], $command) -or
    $command.InvocationOperator -ne [System.Management.Automation.Language.TokenKind]::Ampersand -or
    $command.Redirections.Count -ne 0) {
    [Console]::Out.WriteLine('0')
    exit 0
}
$elements = @($command.CommandElements | ForEach-Object { $_.Extent.Text })
if ($elements.Count -lt 14 -or
    $elements[0] -cne '([System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName)' -or
    $elements[1] -cne '-NoProfile' -or
    $elements[2] -cne '-File' -or
        $elements[3] -cne '([IO.Path]::Combine($env:GITHUB_WORKSPACE, ''Tools/CI/Invoke-FrameworkWorkflowGate.ps1''))') {
    [Console]::Out.WriteLine('0')
    exit 0
}
$valueParameters = @{
    '-ProfileId' = @(
        'development-windows',
        'release-windows',
        'development-android',
        'release-android',
        'release-ios',
        'webgl-minigame')
    '-RequiredNodeMajor' = @('24')
    '-PackageVersion' = @('$env:TGF_RESOURCE_VERSION', 'ci-contract')
    '-ExpectedSourceRevision' = @('$env:GITHUB_SHA')
    '-ExpectedCompletion' = @('Complete', 'Partial')
}
$switchParameters = @(
    '-RunNuGetCleanRestore',
    '-RunNetworkIntegration',
    '-RunStage7WindowsPlayerCapture',
    '-RunStage3SamePlayerDemo',
    '-CleanAndroidInstall',
    '-SkipArchive',
    '-ArchiveExistingBuild',
    '-RequireComplete',
    '-RequirePlatformSmoke')
$parameterCounts = @{}
$parameterValues = @{}
$valid = $true
for ($index = 4; $index -lt $elements.Count;) {
    $parameter = $elements[$index]
    if ($valueParameters.ContainsKey($parameter)) {
        if ($index + 1 -ge $elements.Count -or
            $valueParameters[$parameter] -cnotcontains $elements[$index + 1]) {
            $valid = $false
            break
        }
        $parameterCounts[$parameter] = 1 + [int]$parameterCounts[$parameter]
        $parameterValues[$parameter] = $elements[$index + 1]
        $index += 2
        continue
    }
    if ($switchParameters -ccontains $parameter) {
        $parameterCounts[$parameter] = 1 + [int]$parameterCounts[$parameter]
        $index++
        continue
    }
    $valid = $false
    break
}
foreach ($mandatoryParameter in @(
        '-ProfileId',
        '-RequiredNodeMajor',
        '-PackageVersion',
        '-ExpectedSourceRevision',
        '-ExpectedCompletion')) {
    if ([int]$parameterCounts[$mandatoryParameter] -ne 1) {
        $valid = $false
    }
}
foreach ($parameterName in $parameterCounts.Keys) {
    if ([int]$parameterCounts[$parameterName] -ne 1) {
        $valid = $false
    }
}
$expectedCompletion = [string]$parameterValues['-ExpectedCompletion']
if ($expectedCompletion -ceq 'Complete') {
    if ([int]$parameterCounts['-SkipArchive'] -ne 0 -or
        [int]$parameterCounts['-RequireComplete'] -ne 1 -or
        [int]$parameterCounts['-RequirePlatformSmoke'] -ne 1) {
        $valid = $false
    }
}
elseif ($expectedCompletion -ceq 'Partial') {
    if ([int]$parameterCounts['-SkipArchive'] -ne 1 -or
        [int]$parameterCounts['-RequireComplete'] -ne 0 -or
        [int]$parameterCounts['-ArchiveExistingBuild'] -ne 0 -or
        [string]$parameterValues['-ProfileId'] -cne 'release-android') {
        $valid = $false
    }
}
else {
    $valid = $false
}
if (-not [string]::IsNullOrEmpty($requiredInvocationArgument) -and
    [int]$parameterCounts[$requiredInvocationArgument] -ne 1) {
    $valid = $false
}
if (-not [string]::IsNullOrEmpty($requiredProfileId) -and
    [string]$parameterValues['-ProfileId'] -cne $requiredProfileId) {
    $valid = $false
}
if (-not [string]::IsNullOrEmpty($requiredProfileId) -and
    [string]$parameterValues['-PackageVersion'] -cne '$env:TGF_RESOURCE_VERSION') {
    $valid = $false
}
[Console]::Out.WriteLine($(if ($valid) { '1' } else { '0' }))
";
                var encodedCommand = Convert.ToBase64String(
                    Encoding.Unicode.GetBytes(parserScript));
                var startInfo = new ProcessStartInfo
                {
                    FileName = "pwsh",
                    Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encodedCommand}",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var process = Process.Start(startInfo);
                Assert.That(process, Is.Not.Null, "无法启动 PowerShell AST 契约进程。");
                Assert.That(
                    process!.WaitForExit(15000),
                    Is.True,
                    "PowerShell AST 契约进程超时。");
                var standardOutput = process.StandardOutput.ReadToEnd().Trim();
                var standardError = process.StandardError.ReadToEnd().Trim();
                Assert.That(
                    process.ExitCode,
                    Is.EqualTo(0),
                    $"PowerShell AST 契约解析失败：{standardError}");
                Assert.That(
                    int.TryParse(standardOutput, out var invocationCount),
                    Is.True,
                    $"PowerShell AST 契约输出无效：{standardOutput}");
                return invocationCount;
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        private static string ReadSingleQuotedAssignment(string text, string prefix)
        {
            var prefixIndex = text.IndexOf(prefix, StringComparison.Ordinal);
            Assert.That(prefixIndex, Is.GreaterThanOrEqualTo(0), $"缺少脚本赋值：{prefix}。");
            var valueStart = prefixIndex + prefix.Length;
            var valueEnd = text.IndexOf('\'', valueStart);
            Assert.That(valueEnd, Is.GreaterThan(valueStart), $"脚本赋值未正确闭合：{prefix}。");
            return text.Substring(valueStart, valueEnd - valueStart);
        }
    }
}
