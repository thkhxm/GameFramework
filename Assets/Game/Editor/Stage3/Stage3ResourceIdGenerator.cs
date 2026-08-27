using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 从六包内容目录确定性生成业务层可引用的强类型资源标识。
    /// </summary>
    public static class Stage3ResourceIdGenerator
    {
        public const string OutputFilePath =
            "Assets/Game/Generated/Resources/GameResourceIds.Generated.cs";

        private const string GeneratedNamespace = "TGF.Game.Generated.Resources";
        private const string PackageMarkerFileName = "PackageMarker.txt";
        private const string BootstrapManifestRelativePath = "Build/BuildManifest.json";
        private const string CodeManifestRelativePath = "manifest/code-package.json";

        private static readonly HashSet<string> excludedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".asmdef",
                ".asmref",
                ".cs",
                ".dll",
                ".meta",
                ".rsp",
            };

        [MenuItem("TGF/阶段三/生成强类型资源 ID")]
        public static void Generate()
        {
            var expected = BuildExpectedSource();
            var absoluteOutputPath = ToAbsoluteProjectPath(OutputFilePath);
            var current = File.Exists(absoluteOutputPath)
                ? NormalizeNewLines(File.ReadAllText(absoluteOutputPath, Encoding.UTF8))
                : string.Empty;

            if (!string.Equals(current, expected, StringComparison.Ordinal))
            {
                var outputDirectory = Path.GetDirectoryName(absoluteOutputPath)
                    ?? throw new InvalidOperationException("强类型资源 ID 输出目录无效。");
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(
                    absoluteOutputPath,
                    expected,
                    new UTF8Encoding(false));
                AssetDatabase.ImportAsset(
                    OutputFilePath,
                    ImportAssetOptions.ForceSynchronousImport
                    | ImportAssetOptions.ForceUpdate);
            }

            ValidateGeneratedSource();
            Debug.Log("[STAGE3_RESOURCE_IDS_OK] 强类型 AssetId/SceneId 已生成并通过确定性校验。");
        }

        public static void ValidateGeneratedSource()
        {
            var absoluteOutputPath = ToAbsoluteProjectPath(OutputFilePath);
            if (!File.Exists(absoluteOutputPath))
            {
                throw new InvalidOperationException(
                    $"缺少强类型资源 ID 生成物：{OutputFilePath}。请先运行阶段三生成器。");
            }

            var actual = NormalizeNewLines(
                File.ReadAllText(absoluteOutputPath, Encoding.UTF8));
            var expected = BuildExpectedSource();
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"强类型资源 ID 生成物已过期：{OutputFilePath}。禁止带着旧地址进入资源构建，请重新运行阶段三生成器。");
            }
        }

        /// <summary>
        /// 构造当前六包内容对应的完整源码，供生成器与测试共享同一事实源。
        /// </summary>
        public static string BuildExpectedSource()
        {
            var definitions = CollectDefinitions();
            return RenderSource(definitions);
        }

        private static IReadOnlyList<ResourceIdDefinition> CollectDefinitions()
        {
            var definitions = new Dictionary<string, ResourceIdDefinition>(
                StringComparer.Ordinal);

            AddDefinition(
                definitions,
                ResourcePackageId.Bootstrap,
                BootstrapManifestRelativePath,
                false);
            AddDefinition(
                definitions,
                ResourcePackageId.Code,
                CodeManifestRelativePath,
                false);

            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var packageId = ResourcePackageCatalog.OrderedIds[index];
                if (packageId == ResourcePackageId.Code)
                {
                    continue;
                }

                var packageRoot = ResourcePackageCatalog.GetContentDirectory(packageId);
                var absolutePackageRoot = ToAbsoluteProjectPath(packageRoot);
                if (!Directory.Exists(absolutePackageRoot))
                {
                    throw new DirectoryNotFoundException(
                        $"强类型资源 ID 生成时缺少内容目录：{packageRoot}。");
                }

                var files = Directory.GetFiles(
                        absolutePackageRoot,
                        "*",
                        SearchOption.AllDirectories)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                for (var fileIndex = 0; fileIndex < files.Length; fileIndex++)
                {
                    var file = files[fileIndex];
                    if (!ShouldGenerateIdentifier(file))
                    {
                        continue;
                    }

                    var relativePath = GetRelativePath(absolutePackageRoot, file);
                    if (packageId == ResourcePackageId.Bootstrap
                        && string.Equals(
                            relativePath,
                            BootstrapManifestRelativePath,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    AddDefinition(
                        definitions,
                        packageId,
                        relativePath,
                        string.Equals(
                            Path.GetExtension(relativePath),
                            ".unity",
                            StringComparison.OrdinalIgnoreCase));
                }
            }

            var result = definitions.Values
                .OrderBy(definition => (int)definition.PackageId)
                .ThenBy(definition => definition.Address, StringComparer.Ordinal)
                .ToArray();
            ValidateIdentifierCollisions(result);
            return result;
        }

        private static bool ShouldGenerateIdentifier(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            if (string.Equals(
                    fileName,
                    PackageMarkerFileName,
                    StringComparison.Ordinal))
            {
                return false;
            }

            var extension = Path.GetExtension(filePath);
            return !excludedExtensions.Contains(extension);
        }

        private static void AddDefinition(
            IDictionary<string, ResourceIdDefinition> definitions,
            ResourcePackageId packageId,
            string relativePath,
            bool isScene)
        {
            var normalized = relativePath.Replace('\\', '/').TrimStart('/');
            var extension = Path.GetExtension(normalized);
            if (!string.IsNullOrEmpty(extension))
            {
                normalized = normalized.Substring(0, normalized.Length - extension.Length);
            }

            if (string.IsNullOrWhiteSpace(normalized))
            {
                throw new InvalidDataException(
                    $"资源包 {ResourcePackageCatalog.GetPackageName(packageId)} 包含空地址。");
            }

            var value = $"{ResourcePackageCatalog.GetPrefix(packageId)}:{normalized}";
            var definition = new ResourceIdDefinition(
                packageId,
                normalized,
                BuildIdentifier(normalized),
                isScene,
                relativePath);
            if (definitions.TryGetValue(value, out var existing))
            {
                throw new InvalidDataException(
                    $"资源移除最后一个扩展名后发生地址冲突：{existing.SourcePath} 与 {relativePath} 均映射到 {value}。请重命名资源以保证 YooAsset 地址唯一。");
            }

            definitions.Add(value, definition);
        }

        private static void ValidateIdentifierCollisions(
            IReadOnlyList<ResourceIdDefinition> definitions)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < definitions.Count; index++)
            {
                var definition = definitions[index];
                var key = $"{definition.IsScene}:{definition.PackageId}:{definition.Identifier}";
                if (!fields.TryGetValue(key, out var existingAddress))
                {
                    fields.Add(key, definition.Address);
                    continue;
                }

                throw new InvalidDataException(
                    $"资源地址生成了重复字段名 {definition.Identifier}：{existingAddress} 与 {definition.Address}。请重命名资源以保持强类型 API 唯一。");
            }
        }

        private static string BuildIdentifier(string address)
        {
            var builder = new StringBuilder(address.Length + 4);
            var capitalizeNext = true;
            for (var index = 0; index < address.Length; index++)
            {
                var character = address[index];
                if (!char.IsLetterOrDigit(character))
                {
                    if (builder.Length > 0 && builder[builder.Length - 1] != '_')
                    {
                        builder.Append('_');
                    }

                    capitalizeNext = true;
                    continue;
                }

                if (builder.Length == 0 && char.IsDigit(character))
                {
                    builder.Append('_');
                }

                builder.Append(capitalizeNext
                    ? char.ToUpperInvariant(character)
                    : character);
                capitalizeNext = false;
            }

            while (builder.Length > 0 && builder[builder.Length - 1] == '_')
            {
                builder.Length--;
            }

            if (builder.Length == 0)
            {
                throw new InvalidDataException($"资源地址无法生成 C# 字段名：{address}。");
            }

            return builder.ToString();
        }

        private static string RenderSource(IReadOnlyList<ResourceIdDefinition> definitions)
        {
            var builder = new StringBuilder(8192);
            AppendLine(builder, "using System;");
            AppendLine(builder, "using System.Collections.Generic;");
            AppendLine(builder, "using TGF.Game.Contracts;");
            AppendLine(builder);
            AppendLine(builder, $"namespace {GeneratedNamespace}");
            AppendLine(builder, "{");
            AppendLine(builder, "    // 此文件由 Stage3ResourceIdGenerator 自动生成，禁止手工修改。");
            RenderIdentifierClass(builder, definitions, false, "GameAssetIds", "AssetId");
            AppendLine(builder);
            RenderIdentifierClass(builder, definitions, true, "GameSceneIds", "SceneId");
            AppendLine(builder, "}");
            return builder.ToString();
        }

        private static void RenderIdentifierClass(
            StringBuilder builder,
            IReadOnlyList<ResourceIdDefinition> definitions,
            bool isScene,
            string className,
            string idType)
        {
            var selected = definitions
                .Where(definition => definition.IsScene == isScene)
                .ToArray();
            AppendLine(builder, $"    public static class {className}");
            AppendLine(builder, "    {");
            for (var packageIndex = 0;
                 packageIndex < ResourcePackageCatalog.OrderedIds.Count;
                 packageIndex++)
            {
                var packageId = ResourcePackageCatalog.OrderedIds[packageIndex];
                var packageDefinitions = selected
                    .Where(definition => definition.PackageId == packageId)
                    .ToArray();
                if (packageDefinitions.Length == 0)
                {
                    continue;
                }

                AppendLine(builder, $"        public static class {packageId}");
                AppendLine(builder, "        {");
                for (var index = 0; index < packageDefinitions.Length; index++)
                {
                    var definition = packageDefinitions[index];
                    var value = EscapeCSharpString(definition.Value);
                    AppendLine(
                        builder,
                        $"            public static readonly {idType} {definition.Identifier} = new {idType}(\"{value}\");");
                }

                AppendLine(builder, "        }");
                AppendLine(builder);
            }

            AppendLine(builder, $"        private static readonly IReadOnlyList<{idType}> all =");
            AppendLine(builder, $"            Array.AsReadOnly(new {idType}[]");
            AppendLine(builder, "            {");
            for (var index = 0; index < selected.Length; index++)
            {
                var definition = selected[index];
                AppendLine(
                    builder,
                    $"                {definition.PackageId}.{definition.Identifier},");
            }

            AppendLine(builder, "            });");
            AppendLine(builder);
            AppendLine(builder, $"        public static IReadOnlyList<{idType}> All => all;");
            AppendLine(builder, "    }");
        }

        private static string EscapeCSharpString(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string NormalizeNewLines(string value)
        {
            return value.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static string ToAbsoluteProjectPath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), assetPath));
        }

        private static string GetRelativePath(string rootPath, string filePath)
        {
            var normalizedRoot = Path.GetFullPath(rootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var normalizedFile = Path.GetFullPath(filePath);
            if (!normalizedFile.StartsWith(
                    normalizedRoot,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"资源文件不在预期包目录中：{normalizedFile}。");
            }

            return normalizedFile.Substring(normalizedRoot.Length).Replace('\\', '/');
        }

        private static void AppendLine(StringBuilder builder, string value = "")
        {
            builder.Append(value).Append('\n');
        }

        private sealed class ResourceIdDefinition
        {
            public ResourceIdDefinition(
                ResourcePackageId packageId,
                string address,
                string identifier,
                bool isScene,
                string sourcePath)
            {
                PackageId = packageId;
                Address = address;
                Identifier = identifier;
                IsScene = isScene;
                SourcePath = sourcePath;
            }

            public ResourcePackageId PackageId { get; }

            public string Address { get; }

            public string Identifier { get; }

            public bool IsScene { get; }

            public string SourcePath { get; }

            public string Value =>
                $"{ResourcePackageCatalog.GetPrefix(PackageId)}:{Address}";
        }
    }
}
