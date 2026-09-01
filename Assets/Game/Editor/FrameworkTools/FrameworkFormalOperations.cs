using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using TGF.Game.Editor.Build;
using TGF.Game.Editor.Stage0;
using TGF.Game.Editor.Stage3;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TGF.Game.Editor.FrameworkTools
{
    /// <summary>
    /// 框架正式操作的编排层；菜单和自动化应复用既有生成器、构建器与验证器。
    /// </summary>
    public static class FrameworkFormalOperations
    {
        public const string LubanScriptPath = "Tools/Luban/Scripts/Invoke-Luban.ps1";
        public const string TgfProtocolScriptPath = "Tools/TGF/Sync-TGFUnityProtocol.ps1";

        public static IReadOnlyList<string> RequiredScriptPaths { get; } = Array.AsReadOnly(new[]
        {
            LubanScriptPath,
            TgfProtocolScriptPath,
            "Tools/DOTween/Invoke-DOTweenProProvisioning.ps1",
            "Tools/HybridCLR/Invoke-GenerateAll.ps1",
            "Tools/YooAsset/Invoke-BuildPackages.ps1",
            "Tools/Build/Invoke-FrameworkBuild.ps1",
        });

        public static void RunInteractive(string title, Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            RequireEditorReady();
            try
            {
                EditorUtility.DisplayProgressBar("TGF Framework", title, 0.5f);
                action();
                Debug.Log($"[TGF_FRAMEWORK_MENU_READY] {title} 已完成。");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog(title + "失败", exception.Message, "确定");
                throw;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        public static void GenerateAll(string targetName)
        {
            DotweenProProvisioner.ValidateConfigured();
            Stage3HybridClrGate.GenerateAll(Stage3BuildTargetCatalog.Parse(targetName));
        }

        public static void BuildYooAsset(
            string targetName,
            string packageVersion,
            bool useSbp,
            bool includeSymbols)
        {
            packageVersion = FrameworkReleaseCompatibilityValidator
                .RequireSafePackageVersion(packageVersion);
            EnsureActiveBuildTarget(targetName);
            if (useSbp)
            {
                DotweenProProvisioner.ValidateConfigured();
                Stage3YooAssetBuildGate.BuildAllSbp(packageVersion, includeSymbols);
            }
            else
            {
                if (includeSymbols)
                {
                    throw new InvalidOperationException(
                        "EditorSimulate 固定包含开发符号，不接受额外符号选项。");
                }

                Stage3YooAssetBuildGate.BuildAllEditorSimulate(packageVersion);
            }
        }

        public static void BuildPlayer(string profileId, string packageVersion)
        {
            var definition = FrameworkBuildProfileCatalog.GetRequired(profileId);
            packageVersion = FrameworkReleaseCompatibilityValidator
                .RequireSafePackageVersion(packageVersion);
            ValidateBuildEnvironment(definition, packageVersion);
            if (!EditorUtility.DisplayDialog(
                    "执行正式 Player 构建",
                    $"Profile：{definition.DisplayName}\n" +
                    $"版本：{packageVersion}\n" +
                    $"输出：{definition.OutputPath}\n\n" +
                    "构建会重新生成 HybridCLR、BuildManifest 与 YooAsset 六包，并清理该 Profile 的 Builds 目标目录。",
                    "开始构建",
                    "取消"))
            {
                return;
            }

            string gitHead = ResolveGitHead();
            using (var environment = new BuildEnvironmentScope(packageVersion, gitHead))
            {
                var target = FrameworkBuildStaticValidator.GetBuildTarget(definition.Target);
                Stage3HybridClrGate.GenerateAll(target);
                FrameworkBuildManifestGenerator.Generate(definition);
                Stage3YooAssetBuildGate.BuildAllSbp(
                    packageVersion,
                    definition.DevelopmentBuild
                    && (definition.Target == FrameworkBuildTarget.Windows64
                        || definition.Target == FrameworkBuildTarget.Android));
                FrameworkReleaseCompatibilityValidator.ValidatePreparedContent(
                    definition,
                    packageVersion);
                FrameworkBuildCommand.Build(
                    definition.ProfileId,
                    definition.OutputPath,
                    packageVersion,
                    true);
            }
        }

        public static void RunLuban()
        {
            RunPowerShellScript(LubanScriptPath);
        }

        public static void SyncTgfProtocol()
        {
            RunPowerShellScript(TgfProtocolScriptPath);
        }

        private static void ValidateBuildEnvironment(
            FrameworkBuildDefinition definition,
            string packageVersion)
        {
            DotweenProProvisioner.ValidateConfigured();
            RequireMatchingEnvironment("TGF_RESOURCE_VERSION", packageVersion);
            RequireMatchingEnvironment("TGF_CODE_VERSION", packageVersion);
            if (!definition.DevelopmentBuild)
            {
                RequireEnvironment("TGF_RESOURCE_PRIMARY_URL");
                RequireEnvironment("TGF_SERVER_ENDPOINT");
            }

            FrameworkBuildProfileGenerator.GenerateAll();
            FrameworkBuildStaticValidator.Validate();
        }

        private static void EnsureActiveBuildTarget(string targetName)
        {
            var target = Stage3BuildTargetCatalog.Parse(targetName);
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (EditorUserBuildSettings.activeBuildTarget != target
                && !EditorUserBuildSettings.SwitchActiveBuildTarget(group, target))
            {
                throw new InvalidOperationException($"无法切换到目标平台：{targetName}。");
            }
        }

        private static void RunPowerShellScript(string projectRelativePath)
        {
            string projectRoot = ProjectRoot;
            string scriptPath = Path.GetFullPath(Path.Combine(
                projectRoot,
                projectRelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!scriptPath.StartsWith(
                    projectRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)
                || !File.Exists(scriptPath))
            {
                throw new FileNotFoundException("正式脚本不存在或越出项目边界。", scriptPath);
            }

            var output = new StringBuilder();
            var error = new StringBuilder();
            var startInfo = new ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments = $"-NoLogo -NoProfile -File {QuoteArgument(scriptPath)}",
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = new Process { StartInfo = startInfo })
            {
                process.OutputDataReceived += (_, args) =>
                {
                    if (args.Data != null)
                    {
                        output.AppendLine(args.Data);
                    }
                };
                process.ErrorDataReceived += (_, args) =>
                {
                    if (args.Data != null)
                    {
                        error.AppendLine(args.Data);
                    }
                };
                if (!process.Start())
                {
                    throw new InvalidOperationException("无法启动 PowerShell 7。");
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"正式脚本执行失败：{projectRelativePath}\n{output}\n{error}".TrimEnd());
                }
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (output.Length > 0)
            {
                Debug.Log(output.ToString().TrimEnd());
            }
        }

        private static string ResolveGitHead()
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = $"-C {QuoteArgument(ProjectRoot)} rev-parse HEAD",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(startInfo))
            {
                string output = process.StandardOutput.ReadToEnd().Trim();
                string error = process.StandardError.ReadToEnd().Trim();
                process.WaitForExit();
                if (process.ExitCode != 0 || output.Length != 40)
                {
                    throw new InvalidOperationException("无法取得 Git HEAD：" + error);
                }

                return output;
            }
        }

        private static void RequireEditorReady()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                throw new InvalidOperationException("Unity 正在编译或刷新资产，请完成后重试。");
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("正式框架操作不能在 Play Mode 中执行。");
            }
        }

        private static void RequireMatchingEnvironment(string name, string expected)
        {
            string value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value)
                && !string.Equals(value, expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{name} 必须与界面版本一致：{expected}。");
            }
        }

        private static void RequireEnvironment(string name)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)))
            {
                throw new InvalidOperationException($"正式发布 Profile 缺少环境变量：{name}。");
            }
        }

        private static string QuoteArgument(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private sealed class BuildEnvironmentScope : IDisposable
        {
            private readonly Dictionary<string, string> previous = new Dictionary<string, string>();

            public BuildEnvironmentScope(string packageVersion, string gitHead)
            {
                string configuredSourceRevision = Environment.GetEnvironmentVariable(
                    "TGF_SOURCE_REVISION");
                if (!string.IsNullOrWhiteSpace(configuredSourceRevision)
                    && !string.Equals(
                        configuredSourceRevision,
                        gitHead,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"TGF_SOURCE_REVISION 必须等于当前 Git HEAD：{gitHead}。");
                }

                Set("TGF_RESOURCE_VERSION", packageVersion);
                Set("TGF_CODE_VERSION", packageVersion);
                Set("TGF_SOURCE_REVISION", gitHead);
                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TGF_BUILD_NUMBER")))
                {
                    Set(
                        "TGF_BUILD_NUMBER",
                        "local-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                }
            }

            public void Dispose()
            {
                foreach (var pair in previous)
                {
                    Environment.SetEnvironmentVariable(pair.Key, pair.Value);
                }
            }

            private void Set(string name, string value)
            {
                string current = Environment.GetEnvironmentVariable(name);
                previous[name] = current;
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
