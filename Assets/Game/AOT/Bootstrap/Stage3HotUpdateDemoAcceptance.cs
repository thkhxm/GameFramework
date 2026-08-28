using System;
using System.IO;
using System.Reflection;
using System.Text;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 仅在演示命令行参数存在时验收实际热更新代码行为，并让自动化取得确定性退出码。
    /// </summary>
    public static class Stage3HotUpdateDemoAcceptance
    {
        private const string ExpectedArgument = "-stage3DemoExpectedBehavior";
        private const string ResultArgument = "-stage3DemoResult";

        public static void TryComplete(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult)
        {
            var expected = GetArgument(ExpectedArgument);
            if (string.IsNullOrWhiteSpace(expected))
            {
                return;
            }

            var resultPath = GetArgument(ResultArgument);
            try
            {
                if (root == null || bootstrapResult == null || !bootstrapResult.Succeeded
                    || root.HotUpdate?.Entry == null)
                {
                    Complete(
                        resultPath,
                        false,
                        expected,
                        string.Empty,
                        "Bootstrap 或热更新入口未成功启动。");
                    return;
                }

                var method = root.HotUpdate.Entry.GetType().GetMethod(
                    HotUpdateEntryDescriptor.DemoProbeMethodName,
                    BindingFlags.Public | BindingFlags.Static);
                var actual = method?.Invoke(null, null) as string ?? string.Empty;
                if (!string.Equals(expected, actual, StringComparison.Ordinal))
                {
                    Complete(
                        resultPath,
                        false,
                        expected,
                        actual,
                        "实际热更新代码行为与期望不一致。");
                    return;
                }

                root.Log.Information(
                    "HotUpdate.Demo",
                    "Accept",
                    $"[STAGE3_CODE_SWAP_ACCEPTED] 同一 Player 二进制已执行代码行为 {actual}。");
                Complete(resultPath, true, expected, actual, string.Empty);
            }
            catch (Exception exception)
            {
                Complete(resultPath, false, expected, string.Empty, exception.Message);
            }
        }

        private static void Complete(
            string resultPath,
            bool succeeded,
            string expected,
            string actual,
            string error)
        {
            var marker = succeeded
                ? "[STAGE3_CODE_SWAP_ACCEPTED]"
                : "[STAGE3_CODE_SWAP_REJECTED]";
            var message =
                $"{marker}{Environment.NewLine}expected={expected}{Environment.NewLine}"+
                $"actual={actual}{Environment.NewLine}player={Application.buildGUID}{Environment.NewLine}"+
                $"error={error}{Environment.NewLine}";
            if (!string.IsNullOrWhiteSpace(resultPath))
            {
                var absolutePath = Path.GetFullPath(resultPath);
                var directory = Path.GetDirectoryName(absolutePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(absolutePath, message, new UTF8Encoding(false));
            }

            if (!succeeded)
            {
                Debug.LogError(message);
            }

            FrameworkApplicationLifetime.RequestQuit(succeeded ? 0 : 41);
        }

        private static string GetArgument(string name)
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return string.Empty;
        }
    }
}
