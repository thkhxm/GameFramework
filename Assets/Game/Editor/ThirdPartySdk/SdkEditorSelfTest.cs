using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 不写共享文件的 SDK Editor 集成定向自验证入口。
    /// </summary>
    public static class SdkEditorSelfTest
    {
        public const string ReadyMarker = "[TGF_SDK_EDITOR_SELF_TEST_READY]";

        public static void RunFromCli()
        {
            VerifyStrictJsonFailures();
            VerifyInventoryFailures();
            VerifyProviderPlans();
            VerifyBuildAuditClosure();
            var snapshot = SdkWorkspaceValidator.ValidateFromEnvironment(
                BuildTarget.StandaloneWindows64);
            if (!string.Equals(snapshot.SelectionId, "sdk-none", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "定向自验证只接受仓库默认 sdk-none 环境。");
            }

            var expectedAsmdef = SdkCompositionGenerator.RenderAssemblyDefinition(
                snapshot.Composition);
            var actualAsmdef = File.ReadAllBytes(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.CompositionAsmdefAssetPath));
            RequireBytesEqual(expectedAsmdef, actualAsmdef, "sdk-none asmdef");
            var expectedSource = SdkCompositionGenerator.RenderSdkNoneSource(
                snapshot.Composition);
            var actualSource = File.ReadAllBytes(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.CompositionSourceAssetPath));
            RequireBytesEqual(expectedSource, actualSource, "sdk-none Composition C#");

            Debug.Log(
                $"{ReadyMarker} selection={snapshot.SelectionId} " +
                $"graph={snapshot.SdkGraphSha256} packages={snapshot.Inventory.ManagedPackageIds.Count} " +
                $"providers={snapshot.Inventory.ProviderAssemblies.Count}。");
        }

        private static void VerifyStrictJsonFailures()
        {
            RequireFailure(
                () => SdkStrictJson.ParseText(
                    "{\"identity\":1,\"identity\":2}",
                    "重复字段夹具"),
                "重复 JSON 字段未失败");
            RequireFailure(
                () => SdkStrictJson.ParseText("{\"identity\":}", "不可读夹具"),
                "不可读 JSON 未失败");
        }

        private static void VerifyInventoryFailures()
        {
            RequireFailure(
                () => SdkInventoryValidator.ValidateExactSet(
                    Array.Empty<string>(),
                    new[] { "known" },
                    new[] { "known" },
                    "未选择残留夹具"),
                "未选择残留未失败");
            RequireFailure(
                () => SdkInventoryValidator.ValidateExactSet(
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    new[] { "unknown" },
                    "未知残留夹具"),
                "未知残留未失败");
        }

        private static void VerifyProviderPlans()
        {
            foreach (var entry in new[]
                     {
                         new
                         {
                             Lock = "ThirdPartySdk/locks/sdk-google-android.sdk-lock.json",
                             Target = "android",
                             Providers = new[]
                             {
                                 "firebase",
                                 "google-mobile-ads",
                                 "play-games",
                             },
                         },
                         new
                         {
                             Lock = "ThirdPartySdk/locks/sdk-apple-google-ios.sdk-lock.json",
                             Target = "ios",
                             Providers = new[]
                             {
                                 "apple",
                                 "firebase",
                                 "google-mobile-ads",
                             },
                         },
                     })
            {
                var plan = SdkCompositionGenerator.CreateVerifiedPlan(entry.Lock);
                if (!string.Equals(plan.Target, entry.Target, StringComparison.Ordinal)
                    || !plan.Providers.Select(value => value.ProviderId)
                        .OrderBy(value => value, StringComparer.Ordinal)
                        .SequenceEqual(entry.Providers, StringComparer.Ordinal)
                    || plan.AssemblyReferences.Count != 5)
                {
                    throw new InvalidDataException(
                        $"非默认 Composition 计划不完整：{entry.Lock}。");
                }

                RequireBytesEqual(
                    SdkCompositionGenerator.RenderAssemblyDefinition(plan),
                    SdkCompositionGenerator.RenderAssemblyDefinition(plan),
                    "非默认 Composition asmdef");
                RequireFailure(
                    () => SdkCompositionGenerator.RenderSdkNoneSource(plan),
                    "非默认选择错误生成了 sdk-none C#");
            }
        }

        private static void VerifyBuildAuditClosure()
        {
            if (new SdkBuildPostprocessor().callbackOrder != int.MaxValue)
            {
                throw new InvalidDataException(
                    "SDK 最终审计必须晚于所有供应商 Xcode 后处理。" );
            }

            var allowedRoot = SdkProjectPaths.GetProjectPath(
                "Library/TGF/SdkAuditSelfTest");
            var fixtureRoot = Path.Combine(
                allowedRoot,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(fixtureRoot, "Game_Data"));
            Directory.CreateDirectory(Path.Combine(
                fixtureRoot,
                "Game_BackUpThisFolder_ButDontShipItWithYourGame"));
            Directory.CreateDirectory(Path.Combine(
                fixtureRoot,
                "BurstDebugInformation_DoNotShip"));
            try
            {
                var playerPath = Path.Combine(fixtureRoot, "Game.exe");
                File.WriteAllBytes(playerPath, new byte[] { 1 });
                File.WriteAllBytes(
                    Path.Combine(fixtureRoot, "GameAssembly.dll"),
                    new byte[] { 2 });
                File.WriteAllBytes(
                    Path.Combine(fixtureRoot, "UnityPlayer.dll"),
                    new byte[] { 3 });
                File.WriteAllBytes(
                    Path.Combine(fixtureRoot, "Game_Data", "boot.config"),
                    new byte[] { 4 });
                File.WriteAllBytes(
                    Path.Combine(
                        fixtureRoot,
                        "Game_BackUpThisFolder_ButDontShipItWithYourGame",
                        "provider-backup.dll"),
                    new byte[] { 5 });
                File.WriteAllBytes(
                    Path.Combine(
                        fixtureRoot,
                        "BurstDebugInformation_DoNotShip",
                        "provider-debug.dll"),
                    new byte[] { 6 });

                var actual = SdkBuildAuditWriter
                    .CollectOutputRelativePathsForValidation(playerPath);
                var expected = new[]
                {
                    "Game.exe",
                    "GameAssembly.dll",
                    "Game_Data/boot.config",
                    "UnityPlayer.dll",
                };
                if (!actual.SequenceEqual(expected, StringComparer.Ordinal))
                {
                    throw new InvalidDataException(
                        "Windows SDK audit 未精确覆盖可分发根文件与 Data 目录。" );
                }
            }
            finally
            {
                var resolvedFixture = Path.GetFullPath(fixtureRoot);
                var prefix = Path.GetFullPath(allowedRoot).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!resolvedFixture.StartsWith(
                        prefix,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "SDK audit 自验证清理路径越界。" );
                }

                if (Directory.Exists(resolvedFixture))
                {
                    Directory.Delete(resolvedFixture, true);
                }
            }
        }

        private static void RequireFailure(Action action, string message)
        {
            try
            {
                action();
            }
            catch (Exception)
            {
                return;
            }

            throw new InvalidOperationException(message + "。");
        }

        private static void RequireBytesEqual(
            byte[] expected,
            byte[] actual,
            string subject)
        {
            if (expected.Length != actual.Length || !expected.SequenceEqual(actual))
            {
                throw new InvalidDataException($"{subject} 字节不确定。");
            }
        }
    }
}
