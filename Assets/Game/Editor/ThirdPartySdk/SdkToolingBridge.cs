using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 复用 Tools/SDK 的规范解析器与只读同步计划，不复制较弱的第二套图解析逻辑。
    /// </summary>
    internal static class SdkToolingBridge
    {
        private const int ToolTimeoutMilliseconds = 120000;
        private const int MaximumToolOutputCharacters = 262144;

        public static string VerifyLock(
            string catalogPath,
            string selectionPath,
            string lockPath,
            string expectedSelectionId,
            string expectedGraphSha256)
        {
            var output = RunPowerShell(
                "Tools/SDK/Resolve-SdkSelection.ps1",
                "-CatalogPath", catalogPath,
                "-SelectionPath", selectionPath,
                "-VerifyLockPath", lockPath);
            var root = SdkStrictJson.ParseText(output, "SDK lock 复算结果");
            RequireEqual(
                root.RequireProperty("status", "$").RequireString("$.status"),
                "ok",
                "SDK lock 复算状态");
            RequireEqual(
                root.RequireProperty("mode", "$").RequireString("$.mode"),
                "verified",
                "SDK lock 复算模式");
            RequireEqual(
                root.RequireProperty("selectionId", "$").RequireString("$.selectionId"),
                expectedSelectionId,
                "SDK lock 复算 selectionId");
            RequireEqual(
                root.RequireProperty("sdkGraphSha256", "$").RequireString("$.sdkGraphSha256"),
                expectedGraphSha256,
                "SDK lock 复算 sdkGraphSha256");
            return SdkProjectPaths.RequireSha256(
                root.RequireProperty("lockSha256", "$").RequireString("$.lockSha256"),
                "SDK lock 复算 lockSha256");
        }

        public static SdkManifestPlanModel ReadManifestPlan(
            string catalogPath,
            string lockPath,
            string manifestPath,
            string packagesLockPath)
        {
            var output = RunPowerShell(
                "Tools/SDK/Sync-SdkManifest.ps1",
                "-CatalogPath", catalogPath,
                "-LockPath", lockPath,
                "-ManifestPath", manifestPath,
                "-PackagesLockPath", packagesLockPath);
            var root = SdkStrictJson.ParseText(output, "SDK manifest 只读计划");
            var packagesLock = root.RequireProperty("packagesLock", "$");
            return new SdkManifestPlanModel
            {
                Action = root.RequireProperty("action", "$").RequireString("$.action"),
                CurrentManifestSha256 = SdkProjectPaths.RequireSha256(
                    root.RequireProperty("currentManifestSha256", "$")
                        .RequireString("$.currentManifestSha256"),
                    "manifest 当前摘要"),
                NextManifestSha256 = SdkProjectPaths.RequireSha256(
                    root.RequireProperty("nextManifestSha256", "$")
                        .RequireString("$.nextManifestSha256"),
                    "manifest 计划摘要"),
                LockSha256 = SdkProjectPaths.RequireSha256(
                    root.RequireProperty("lockSha256", "$").RequireString("$.lockSha256"),
                    "manifest 计划 lock 摘要"),
                SelectionId = root.RequireProperty("selectionId", "$")
                    .RequireString("$.selectionId"),
                SdkGraphSha256 = SdkProjectPaths.RequireSha256(
                    root.RequireProperty("sdkGraphSha256", "$")
                        .RequireString("$.sdkGraphSha256"),
                    "manifest 计划图摘要"),
                PackagesLock = new SdkPackagesLockObservationModel
                {
                    State = packagesLock.RequireProperty("state", "$.packagesLock")
                        .RequireString("$.packagesLock.state"),
                    Sha256 = SdkProjectPaths.RequireSha256(
                        packagesLock.RequireProperty("sha256", "$.packagesLock")
                            .RequireString("$.packagesLock.sha256"),
                        "packages-lock 摘要"),
                    CurrentManagedPackageIds = ReadStringArray(
                        packagesLock.RequireProperty(
                            "currentManagedPackageIds",
                            "$.packagesLock"),
                        "$.packagesLock.currentManagedPackageIds"),
                    ExpectedManagedPackageIds = ReadStringArray(
                        packagesLock.RequireProperty(
                            "expectedManagedPackageIds",
                            "$.packagesLock"),
                        "$.packagesLock.expectedManagedPackageIds"),
                },
            };
        }

        private static string RunPowerShell(string scriptAssetPath, params string[] arguments)
        {
            var scriptPath = SdkProjectPaths.GetProjectPath(scriptAssetPath);
            SdkProjectPaths.RequireWithin(
                scriptPath,
                SdkProjectPaths.GetProjectPath("Tools/SDK"),
                "SDK 工具脚本");
            if (!File.Exists(scriptPath))
            {
                throw new FileNotFoundException("SDK 工具脚本不存在。", scriptPath);
            }

            var argumentBuilder = new StringBuilder();
            AppendArgument(argumentBuilder, "-NoLogo");
            AppendArgument(argumentBuilder, "-NoProfile");
            AppendArgument(argumentBuilder, "-NonInteractive");
            AppendArgument(argumentBuilder, "-File");
            AppendArgument(argumentBuilder, scriptPath);
            foreach (var argument in arguments)
            {
                AppendArgument(argumentBuilder, argument);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments = argumentBuilder.ToString(),
                WorkingDirectory = SdkProjectPaths.ProjectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            try
            {
                using (var process = new Process { StartInfo = startInfo })
                {
                    if (!process.Start())
                    {
                        throw new InvalidOperationException("无法启动 SDK PowerShell 工具。");
                    }

                    Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                    Task<string> errorTask = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(ToolTimeoutMilliseconds))
                    {
                        TryTerminate(process);
                        throw new TimeoutException(
                            $"SDK 工具在 {ToolTimeoutMilliseconds / 1000} 秒内未结束：{scriptAssetPath}。");
                    }

                    Task.WaitAll(outputTask, errorTask);
                    var standardOutput = outputTask.Result.Trim();
                    var standardError = errorTask.Result.Trim();
                    if (standardOutput.Length > MaximumToolOutputCharacters
                        || standardError.Length > MaximumToolOutputCharacters)
                    {
                        throw new InvalidDataException("SDK 工具输出超过有界限制。");
                    }

                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException(
                            $"SDK 工具执行失败：{scriptAssetPath}；" +
                            $"exit={process.ExitCode}；{Bound(standardError)}{Bound(standardOutput)}");
                    }

                    if (!string.IsNullOrEmpty(standardError))
                    {
                        throw new InvalidDataException(
                            $"SDK 工具成功退出但写入了错误流：{Bound(standardError)}");
                    }

                    if (string.IsNullOrWhiteSpace(standardOutput))
                    {
                        throw new InvalidDataException("SDK 工具未返回可验证结果。");
                    }

                    return standardOutput;
                }
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                throw new InvalidOperationException(
                    "无法启动 pwsh；SDK 构建门禁要求 PowerShell 7 或更高版本。",
                    exception);
            }
        }

        private static string[] ReadStringArray(SdkJsonValue value, string jsonPath)
        {
            var source = value.RequireArray(jsonPath);
            var result = new string[source.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < source.Count; index++)
            {
                result[index] = source[index].RequireString($"{jsonPath}[{index}]");
                if (!seen.Add(result[index]))
                {
                    throw new InvalidDataException(
                        $"{jsonPath} 包含重复值：{result[index]}。");
                }
            }

            return result;
        }

        private static void AppendArgument(StringBuilder builder, string value)
        {
            if (value == null
                || value.IndexOfAny(new[] { '\0', '\r', '\n', '"' }) >= 0)
            {
                throw new InvalidDataException("SDK 工具参数包含不允许的字符。");
            }

            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append('"').Append(value).Append('"');
        }

        private static void RequireEqual(string actual, string expected, string field)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{field} 不匹配；期望 {expected}，实际 {actual}。");
            }
        }

        private static string Bound(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            const int limit = 4096;
            return value.Length <= limit
                ? value
                : value.Substring(0, limit) + "…";
        }

        private static void TryTerminate(Process process)
        {
            try
            {
                process.Kill();
            }
            catch
            {
                // 终止失败不会改变原始超时结论。
            }
        }
    }
}
