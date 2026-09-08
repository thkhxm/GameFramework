using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 把构建证明环境、规范 lock、UPM 状态、Composition 和 Unity 库存闭合成一个快照。
    /// </summary>
    public static class SdkWorkspaceValidator
    {
        public const string LockPathEnvironmentVariable = "TGF_SDK_LOCK_PATH";
        public const string SelectionIdEnvironmentVariable = "TGF_SDK_SELECTION_ID";
        public const string GraphSha256EnvironmentVariable = "TGF_SDK_GRAPH_SHA256";
        public const string DefaultSelectionId = "sdk-none";
        public const string DefaultLockPath =
            "ThirdPartySdk/locks/sdk-none.sdk-lock.json";
        public const string DefaultGraphSha256 =
            "c7b9fdd3b9ec365b78476a3aa87a90dc79ad43e9e91171b638609766e79ad38c";

        public static SdkWorkspaceSnapshot ValidateFromEnvironment(BuildTarget buildTarget)
        {
            var configuredLockPath = Environment.GetEnvironmentVariable(
                LockPathEnvironmentVariable);
            var expectedSelectionId = Environment.GetEnvironmentVariable(
                SelectionIdEnvironmentVariable);
            var expectedGraphSha256 = Environment.GetEnvironmentVariable(
                GraphSha256EnvironmentVariable);
            var suppliedCount = (string.IsNullOrWhiteSpace(configuredLockPath) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(expectedSelectionId) ? 0 : 1)
                + (string.IsNullOrWhiteSpace(expectedGraphSha256) ? 0 : 1);
            if (suppliedCount == 0)
            {
                configuredLockPath = DefaultLockPath;
                expectedSelectionId = DefaultSelectionId;
                expectedGraphSha256 = DefaultGraphSha256;
            }
            else if (suppliedCount != 3)
            {
                throw new InvalidDataException(
                    "SDK 构建证明环境变量必须全部提供或全部省略；全部省略只允许验证 sdk-none 默认闭包。");
            }
            else
            {
                configuredLockPath = ValidateEnvironmentValue(
                    configuredLockPath,
                    LockPathEnvironmentVariable);
                expectedSelectionId = ValidateEnvironmentValue(
                    expectedSelectionId,
                    SelectionIdEnvironmentVariable);
                expectedGraphSha256 = ValidateEnvironmentValue(
                    expectedGraphSha256,
                    GraphSha256EnvironmentVariable);
            }
            SdkProjectPaths.RequireStableId(
                expectedSelectionId,
                SelectionIdEnvironmentVariable);
            SdkProjectPaths.RequireSha256(
                expectedGraphSha256,
                GraphSha256EnvironmentVariable);
            return Validate(
                configuredLockPath,
                expectedSelectionId,
                expectedGraphSha256,
                buildTarget,
                true);
        }

        internal static SdkWorkspaceSnapshot Validate(
            string configuredLockPath,
            string expectedSelectionId,
            string expectedGraphSha256,
            BuildTarget buildTarget,
            bool requireRestartGate)
        {
            var lockPath = SdkProjectPaths.ResolveLockPath(configuredLockPath);
            var lockModel = SdkMetadataReader.ReadLock(lockPath);
            RequireEqual(
                lockModel.SelectionId,
                expectedSelectionId,
                "SDK lock selectionId");
            RequireEqual(
                lockModel.SdkGraphSha256,
                expectedGraphSha256,
                "SDK lock sdkGraphSha256");
            ValidateTarget(lockModel, buildTarget);

            var catalogPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.CatalogAssetPath);
            var catalogSha256 = SdkProjectPaths.ComputeFileSha256(catalogPath);
            RequireEqual(
                catalogSha256,
                lockModel.CatalogSha256,
                "SDK catalog 摘要");
            var catalog = SdkMetadataReader.ReadCatalog(catalogPath);
            RequireEqual(catalog.CatalogId, lockModel.CatalogId, "SDK catalogId");
            RequireEqual(
                catalog.ResolverVersion,
                lockModel.ResolverVersion,
                "SDK resolverVersion");

            var selectionPath = SdkProjectPaths.GetSelectionPath(lockModel.SelectionId);
            RequireEqual(
                SdkProjectPaths.ComputeFileSha256(selectionPath),
                lockModel.SelectionSha256,
                "SDK selection 摘要");
            var selection = SdkMetadataReader.ReadSelection(selectionPath);
            RequireEqual(
                selection.SelectionId,
                lockModel.SelectionId,
                "SDK selectionId");
            RequireEqual(selection.Target, lockModel.Target, "SDK selection target");

            var verifiedLockSha256 = SdkToolingBridge.VerifyLock(
                catalogPath,
                selectionPath,
                lockPath,
                lockModel.SelectionId,
                lockModel.SdkGraphSha256);
            RequireEqual(
                verifiedLockSha256,
                SdkProjectPaths.ComputeFileSha256(lockPath),
                "SDK lock 文件摘要");

            var manifestPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.ManifestAssetPath);
            var packagesLockPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.PackagesLockAssetPath);
            var manifestPlan = SdkToolingBridge.ReadManifestPlan(
                catalogPath,
                lockPath,
                manifestPath,
                packagesLockPath);
            RequireEqual(
                manifestPlan.SelectionId,
                lockModel.SelectionId,
                "SDK manifest 计划 selectionId");
            RequireEqual(
                manifestPlan.SdkGraphSha256,
                lockModel.SdkGraphSha256,
                "SDK manifest 计划 sdkGraphSha256");
            RequireEqual(
                manifestPlan.LockSha256,
                verifiedLockSha256,
                "SDK manifest 计划 lockSha256");

            var composition = SdkCompositionGenerator.CreatePlan(
                lockModel,
                selection);
            SdkCompositionGenerator.ValidateCurrentFiles(composition);
            var inventory = SdkInventoryValidator.Validate(
                lockModel,
                catalog,
                manifestPlan);
            if (requireRestartGate)
            {
                SdkRestartGate.RequireCleared();
            }

            return new SdkWorkspaceSnapshot(
                lockPath,
                verifiedLockSha256,
                catalogSha256,
                lockModel.SelectionId,
                lockModel.SdkGraphSha256,
                lockModel.Target,
                manifestPlan.CurrentManifestSha256,
                manifestPlan.PackagesLock.Sha256,
                composition,
                inventory);
        }

        private static string ValidateEnvironmentValue(string value, string name)
        {
            if (!string.Equals(value, value.Trim(), StringComparison.Ordinal)
                || value.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
            {
                throw new InvalidDataException($"构建环境变量 {name} 格式不合法。");
            }

            return value;
        }

        private static void ValidateTarget(
            SdkLockModel lockModel,
            BuildTarget buildTarget)
        {
            var expectedTarget = GetTargetId(buildTarget);
            if (string.Equals(lockModel.Target, "any", StringComparison.Ordinal))
            {
                if (lockModel.Composition.Length != 0
                    || lockModel.Nodes.Length != 0
                    || !string.Equals(
                        lockModel.SelectionId,
                        "sdk-none",
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "target=any 只允许 sdk-none 空图。");
                }

                return;
            }

            if (!string.Equals(lockModel.Target, expectedTarget, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"SDK lock target 与 Player 平台不一致；" +
                    $"lock={lockModel.Target}，build={expectedTarget}。");
            }
        }

        private static string GetTargetId(BuildTarget buildTarget)
        {
            switch (buildTarget)
            {
                case BuildTarget.Android:
                    return "android";
                case BuildTarget.iOS:
                    return "ios";
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return "windows";
                case BuildTarget.StandaloneOSX:
                    return "macos";
                case BuildTarget.StandaloneLinux64:
                    return "linux";
                case BuildTarget.WebGL:
                    return "webgl";
                default:
                    throw new InvalidOperationException(
                        $"SDK 构建门禁不支持 Player 平台：{buildTarget}。");
            }
        }

        private static void RequireEqual(string actual, string expected, string field)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{field} 不匹配；期望 {expected}，实际 {actual}。");
            }
        }
    }

    /// <summary>
    /// 原生插件集合变化后的显式 Editor 重启门禁。
    /// </summary>
    public static class SdkRestartGate
    {
        public static void MarkRequired(
            string selectionId,
            string sdkGraphSha256,
            string previousInventorySha256,
            string currentInventorySha256)
        {
            SdkProjectPaths.RequireStableId(selectionId, "restart.selectionId");
            SdkProjectPaths.RequireSha256(sdkGraphSha256, "restart.sdkGraphSha256");
            SdkProjectPaths.RequireSha256(
                previousInventorySha256,
                "restart.previousInventorySha256");
            SdkProjectPaths.RequireSha256(
                currentInventorySha256,
                "restart.currentInventorySha256");
            if (string.Equals(
                    previousInventorySha256,
                    currentInventorySha256,
                    StringComparison.Ordinal))
            {
                return;
            }

            var text =
                "{" +
                $"\"currentInventorySha256\":\"{currentInventorySha256}\"," +
                $"\"editorProcessId\":{System.Diagnostics.Process.GetCurrentProcess().Id}," +
                $"\"previousInventorySha256\":\"{previousInventorySha256}\"," +
                "\"schemaVersion\":1," +
                $"\"sdkGraphSha256\":\"{sdkGraphSha256}\"," +
                $"\"selectionId\":\"{selectionId}\"" +
                "}\n";
            WriteAtomic(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.RestartMarkerAssetPath),
                new System.Text.UTF8Encoding(false).GetBytes(text));
        }

        public static void AcknowledgeAfterRestart(
            string selectionId,
            string sdkGraphSha256,
            string currentInventorySha256)
        {
            SdkProjectPaths.RequireStableId(selectionId, "restart.selectionId");
            SdkProjectPaths.RequireSha256(sdkGraphSha256, "restart.sdkGraphSha256");
            SdkProjectPaths.RequireSha256(
                currentInventorySha256,
                "restart.currentInventorySha256");
            var markerPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.RestartMarkerAssetPath);
            if (!File.Exists(markerPath))
            {
                return;
            }

            var root = SdkStrictJson.ParseFile(markerPath, true);
            if (root.RequireProperty("schemaVersion", "$restart")
                    .RequireInt32("$restart.schemaVersion") != 1)
            {
                throw new InvalidDataException("不支持 SDK 重启标记版本。");
            }
            RequireEqual(
                ReadString(root, "selectionId"),
                selectionId,
                "重启标记 selectionId");
            RequireEqual(
                ReadString(root, "sdkGraphSha256"),
                sdkGraphSha256,
                "重启标记 sdkGraphSha256");
            RequireEqual(
                ReadString(root, "currentInventorySha256"),
                currentInventorySha256,
                "重启标记原生库存摘要");
            var originalProcessId = root.RequireProperty("editorProcessId", "$restart")
                .RequireInt32("$restart.editorProcessId");
            if (originalProcessId == System.Diagnostics.Process.GetCurrentProcess().Id)
            {
                throw new InvalidOperationException(
                    "原生插件库存变化必须在新的 Unity Editor 进程中确认，当前仍是原进程。");
            }

            File.Delete(markerPath);
        }

        internal static void RequireCleared()
        {
            var path = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.RestartMarkerAssetPath);
            if (!File.Exists(path))
            {
                return;
            }

            var root = SdkStrictJson.ParseFile(path, true);
            var selectionId = ReadString(root, "selectionId");
            var graph = ReadString(root, "sdkGraphSha256");
            throw new InvalidOperationException(
                $"SDK 原生插件库存仍要求重启确认：selection={selectionId}，graph={graph}。");
        }

        private static string ReadString(SdkJsonValue root, string name)
        {
            return root.RequireProperty(name, "$restart")
                .RequireString("$restart." + name);
        }

        private static void RequireEqual(string actual, string expected, string field)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{field} 不匹配；期望 {expected}，实际 {actual}。");
            }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(
                directory,
                ".restart." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, bytes);
                if (File.Exists(path))
                {
                    File.Replace(temporaryPath, path, null);
                }
                else
                {
                    File.Move(temporaryPath, path);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
    }
}
