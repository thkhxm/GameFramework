using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace TGF.Game.Editor.ThirdPartySdk
{
    internal static class SdkProjectPaths
    {
        public const string CatalogAssetPath = "ThirdPartySdk/catalog/sdk-catalog.json";
        public const string ManifestAssetPath = "Packages/manifest.json";
        public const string PackagesLockAssetPath = "Packages/packages-lock.json";
        public const string CompositionAsmdefAssetPath =
            "Assets/Game/AOT/Infrastructure/ThirdPartySdk/Composition/TGF.Game.SDK.Composition.AOT.asmdef";
        public const string CompositionSourceAssetPath =
            "Assets/Game/AOT/Infrastructure/ThirdPartySdk/Composition/SdkComposition.Generated.cs";
        public const string MaterializationReceiptAssetPath =
            "Library/TGF/SdkSync/composition-materialization.json";
        public const string RestartMarkerAssetPath =
            "Library/TGF/SdkSync/restart-required.json";
        public const string BuildManifestAssetPath =
            "Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json";

        public static string ProjectRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        public static string GetProjectPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            {
                throw new ArgumentException("项目相对路径不合法。", nameof(relativePath));
            }

            return Path.GetFullPath(Path.Combine(ProjectRoot, relativePath));
        }

        public static string ResolveLockPath(string configuredPath)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                throw new InvalidDataException(
                    "构建必须提供 TGF_SDK_LOCK_PATH，禁止推断当前 SDK lock。");
            }

            var fullPath = Path.GetFullPath(
                Path.IsPathRooted(configuredPath)
                    ? configuredPath
                    : Path.Combine(ProjectRoot, configuredPath));
            RequireWithin(
                fullPath,
                GetProjectPath("ThirdPartySdk/locks"),
                "SDK lock");
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("SDK lock 不存在。", fullPath);
            }

            return fullPath;
        }

        public static string GetSelectionPath(string selectionId)
        {
            RequireStableId(selectionId, "selectionId");
            var path = GetProjectPath(
                $"ThirdPartySdk/selections/{selectionId}.json");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "SDK lock 对应的 selection 文件不存在。",
                    path);
            }

            return path;
        }

        public static void RequireStableId(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"{field} 必须是非空稳定 ID。");
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                var valid = character >= 'a' && character <= 'z'
                    || character >= '0' && character <= '9'
                    || character == '.'
                    || character == '-';
                if (!valid || index == 0 && (character == '.' || character == '-'))
                {
                    throw new InvalidDataException(
                        $"{field} 不是稳定小写 ID：{value}。");
                }
            }
        }

        public static string RequireSha256(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
            {
                throw new InvalidDataException($"{field} 必须是 64 位小写 SHA-256。");
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (!((character >= '0' && character <= '9')
                      || (character >= 'a' && character <= 'f')))
                {
                    throw new InvalidDataException(
                        $"{field} 必须是 64 位小写 SHA-256。");
                }
            }

            return value;
        }

        public static string ComputeFileSha256(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("待计算摘要的文件不存在。", path);
            }

            using (var stream = File.OpenRead(path))
            using (var algorithm = SHA256.Create())
            {
                return ToLowerHex(algorithm.ComputeHash(stream));
            }
        }

        public static string ComputeSha256(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            using (var algorithm = SHA256.Create())
            {
                return ToLowerHex(algorithm.ComputeHash(bytes));
            }
        }

        public static string NormalizeAssetPath(string path)
        {
            return (path ?? string.Empty).Replace('\\', '/');
        }

        public static void RequireWithin(string path, string root, string purpose)
        {
            var resolvedPath = Path.GetFullPath(path);
            var resolvedRoot = Path.GetFullPath(root).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            var comparison = Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (string.Equals(resolvedPath, resolvedRoot, comparison)
                || resolvedPath.StartsWith(
                    resolvedRoot + Path.DirectorySeparatorChar,
                    comparison))
            {
                return;
            }

            throw new InvalidOperationException(
                $"{purpose} 路径越过允许根：{resolvedPath}。");
        }

        private static string ToLowerHex(byte[] bytes)
        {
            return BitConverter.ToString(bytes)
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }
    }
}
