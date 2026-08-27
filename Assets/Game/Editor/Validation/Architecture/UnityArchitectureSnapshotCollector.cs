using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditorInternal;
using UnityEngine;

namespace TGF.Game.Editor.Validation.Architecture
{
    public static class UnityArchitectureSnapshotCollector
    {
        private const string GameAssetsRoot = "Assets/Game";
        private const string HybridClrSettingsPath = "ProjectSettings/HybridCLRSettings.asset";

        public static ArchitectureScanSnapshot Collect()
        {
            var diagnostics = new List<ArchitectureDiagnostic>();
            var asmdefs = CollectAsmdefs(diagnostics);
            var runtimeScripts = CollectRuntimeScripts(asmdefs);
            var hybridClrConfiguration = CollectHybridClrConfiguration();
            var compiledAssemblies = CollectCompiledAssemblies(diagnostics);
            return new ArchitectureScanSnapshot(
                asmdefs,
                runtimeScripts,
                hybridClrConfiguration,
                compiledAssemblies,
                diagnostics);
        }

        private static IReadOnlyList<AsmdefDescriptor> CollectAsmdefs(ICollection<ArchitectureDiagnostic> diagnostics)
        {
            var result = new List<AsmdefDescriptor>();
            foreach (var guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset").OrderBy(item => item, StringComparer.Ordinal))
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrWhiteSpace(assetPath) || !assetPath.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var asset = AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(assetPath);
                    if (asset == null)
                    {
                        throw new InvalidDataException("AssetDatabase 无法加载程序集定义资源");
                    }

                    var data = JsonUtility.FromJson<AssemblyDefinitionJson>(asset.text);
                    if (data == null)
                    {
                        throw new InvalidDataException("JSON 反序列化结果为空");
                    }

                    result.Add(new AsmdefDescriptor(
                        data.name,
                        guid,
                        NormalizeAssetPath(assetPath),
                        data.references ?? Array.Empty<string>(),
                        IsBusinessAssembly(assetPath, data.name)));
                }
                catch (Exception exception)
                {
                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                        assetPath,
                        $"无法读取 asmdef：{exception.Message}"));
                }
            }

            return result;
        }

        private static IReadOnlyList<RuntimeScriptDescriptor> CollectRuntimeScripts(IReadOnlyList<AsmdefDescriptor> asmdefs)
        {
            var gameRoot = Path.Combine(Application.dataPath, "Game");
            if (!Directory.Exists(gameRoot))
            {
                return Array.Empty<RuntimeScriptDescriptor>();
            }

            var asmdefDirectories = new HashSet<string>(
                asmdefs
                    .Where(item => item.AssetPath.StartsWith(GameAssetsRoot + "/", StringComparison.OrdinalIgnoreCase))
                    .Select(item => NormalizeAssetPath(Path.GetDirectoryName(item.AssetPath) ?? string.Empty)),
                StringComparer.OrdinalIgnoreCase);
            var scripts = new List<RuntimeScriptDescriptor>();
            foreach (var file in Directory.EnumerateFiles(gameRoot, "*.cs", SearchOption.AllDirectories))
            {
                var assetPath = ToAssetPath(file);
                if (!IsRuntimeGameScript(assetPath))
                {
                    continue;
                }

                var assemblyName = CompilationPipeline.GetAssemblyNameFromScriptPath(assetPath) ?? string.Empty;
                scripts.Add(new RuntimeScriptDescriptor(
                    assetPath,
                    assemblyName,
                    HasContainingAsmdef(assetPath, asmdefDirectories)));
            }

            return scripts;
        }

        private static HybridClrConfigurationDescriptor CollectHybridClrConfiguration()
        {
            var absolutePath = ToAbsolutePath(HybridClrSettingsPath);
            if (!File.Exists(absolutePath))
            {
                return new HybridClrConfigurationDescriptor(
                    false,
                    false,
                    Array.Empty<string>(),
                    "配置文件不存在");
            }

            try
            {
                var objects = InternalEditorUtility.LoadSerializedFileAndForget(HybridClrSettingsPath);
                if (objects == null || objects.Length != 1 || objects[0] == null)
                {
                    return new HybridClrConfigurationDescriptor(
                        false,
                        false,
                        Array.Empty<string>(),
                        "配置文件未能反序列化为唯一对象");
                }

                var serializedObject = new SerializedObject(objects[0]);
                var enabledProperty = serializedObject.FindProperty("enable");
                var definitionsProperty = serializedObject.FindProperty("hotUpdateAssemblyDefinitions");
                var namesProperty = serializedObject.FindProperty("hotUpdateAssemblies");
                var preservedNamesProperty = serializedObject.FindProperty("preserveHotUpdateAssemblies");
                if (enabledProperty == null ||
                    definitionsProperty == null ||
                    namesProperty == null ||
                    preservedNamesProperty == null)
                {
                    return new HybridClrConfigurationDescriptor(
                        false,
                        false,
                        Array.Empty<string>(),
                        "配置字段缺失或版本不兼容");
                }

                var names = new List<string>();
                for (var index = 0; index < definitionsProperty.arraySize; index++)
                {
                    var definition = definitionsProperty.GetArrayElementAtIndex(index).objectReferenceValue as AssemblyDefinitionAsset;
                    if (definition == null)
                    {
                        names.Add(string.Empty);
                        continue;
                    }

                    var definitionData = JsonUtility.FromJson<AssemblyDefinitionJson>(definition.text);
                    names.Add(definitionData?.name ?? string.Empty);
                }

                for (var index = 0; index < namesProperty.arraySize; index++)
                {
                    names.Add(namesProperty.GetArrayElementAtIndex(index).stringValue);
                }

                for (var index = 0; index < preservedNamesProperty.arraySize; index++)
                {
                    names.Add(preservedNamesProperty.GetArrayElementAtIndex(index).stringValue);
                }

                return new HybridClrConfigurationDescriptor(
                    true,
                    enabledProperty.boolValue,
                    names,
                    string.Empty);
            }
            catch (Exception exception)
            {
                return new HybridClrConfigurationDescriptor(
                    false,
                    false,
                    Array.Empty<string>(),
                    exception.Message);
            }
        }

        private static IReadOnlyList<CompiledAssemblyDescriptor> CollectCompiledAssemblies(
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            var result = new List<CompiledAssemblyDescriptor>();
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                         .Where(item => item.name.StartsWith("TGF.Game.", StringComparison.Ordinal))
                         .OrderBy(item => item.name, StringComparer.Ordinal))
            {
                var assemblyPath = ResolveCompiledAssemblyPath(assembly);
                if (assemblyPath == null)
                {
                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                        assembly.name,
                        "无法定位已编译 Player 程序集，不能执行 Cecil 引用与公共 API 扫描"));
                    continue;
                }

                try
                {
                    result.Add(CecilCompiledAssemblyReader.Read(
                        assemblyPath,
                        CollectAssemblySearchDirectories(assembly, assemblyPath)));
                }
                catch (Exception exception)
                {
                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                        assembly.name,
                        $"Cecil 无法读取已编译程序集“{assemblyPath}”：{exception.Message}"));
                }
            }

            return result;
        }

        private static IReadOnlyList<string> CollectAssemblySearchDirectories(
            UnityEditor.Compilation.Assembly assembly,
            string assemblyPath)
        {
            var candidates = new List<string>
            {
                Path.GetDirectoryName(assemblyPath),
                ToAbsolutePath(Path.Combine("Library", "ScriptAssemblies")),
                Path.Combine(EditorApplication.applicationContentsPath, "Managed"),
                Path.Combine(EditorApplication.applicationContentsPath, "Managed", "UnityEngine"),
                Path.Combine(EditorApplication.applicationContentsPath, "NetStandard", "ref", "2.1.0"),
                Path.Combine(EditorApplication.applicationContentsPath, "NetStandard", "compat", "2.1.0", "shims", "netfx"),
                Path.Combine(EditorApplication.applicationContentsPath, "NetStandard", "compat", "2.1.0", "shims", "netstandard"),
            };
            candidates.AddRange(assembly.compiledAssemblyReferences.Select(GetReferenceDirectory));
            candidates.AddRange(assembly.assemblyReferences.Select(item => GetReferenceDirectory(item.outputPath)));
            return candidates
                .Where(item => !string.IsNullOrWhiteSpace(item) && Directory.Exists(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string GetReferenceDirectory(string referencePath)
        {
            if (string.IsNullOrWhiteSpace(referencePath))
            {
                return string.Empty;
            }

            var absolutePath = Path.IsPathRooted(referencePath)
                ? Path.GetFullPath(referencePath)
                : ToAbsolutePath(referencePath);
            return Path.GetDirectoryName(absolutePath) ?? string.Empty;
        }

        private static string ResolveCompiledAssemblyPath(UnityEditor.Compilation.Assembly assembly)
        {
            var candidates = new[]
            {
                assembly.outputPath,
                Path.Combine("Library", "ScriptAssemblies", assembly.name + ".dll"),
            };
            foreach (var candidate in candidates.Where(item => !string.IsNullOrWhiteSpace(item)))
            {
                var fullPath = Path.IsPathRooted(candidate)
                    ? Path.GetFullPath(candidate)
                    : ToAbsolutePath(candidate);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }

            return null;
        }

        private static bool HasContainingAsmdef(string scriptAssetPath, ISet<string> asmdefDirectories)
        {
            var current = NormalizeAssetPath(Path.GetDirectoryName(scriptAssetPath) ?? string.Empty);
            while (current.StartsWith(GameAssetsRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (asmdefDirectories.Contains(current))
                {
                    return true;
                }

                var parent = NormalizeAssetPath(Path.GetDirectoryName(current) ?? string.Empty);
                if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = parent;
            }

            return false;
        }

        private static bool IsRuntimeGameScript(string assetPath)
        {
            var normalized = "/" + NormalizeAssetPath(assetPath).Trim('/') + "/";
            return normalized.StartsWith("/Assets/Game/", StringComparison.OrdinalIgnoreCase) &&
                   normalized.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0 &&
                   normalized.IndexOf("/Tests/", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool IsBusinessAssembly(string assetPath, string assemblyName)
        {
            var normalized = "/" + NormalizeAssetPath(assetPath).Trim('/') + "/";
            return normalized.StartsWith("/Assets/Game/", StringComparison.OrdinalIgnoreCase) &&
                   normalized.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0 &&
                   normalized.IndexOf("/Tests/", StringComparison.OrdinalIgnoreCase) < 0 &&
                   !(assemblyName ?? string.Empty).StartsWith("TGF.Game.Editor", StringComparison.Ordinal) &&
                   !(assemblyName ?? string.Empty).StartsWith("TGF.Game.Tests", StringComparison.Ordinal);
        }

        private static string ToAbsolutePath(string projectRelativePath)
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            return Path.GetFullPath(Path.Combine(projectRoot, projectRelativePath));
        }

        private static string ToAssetPath(string absolutePath)
        {
            var normalizedAbsolutePath = NormalizeAssetPath(Path.GetFullPath(absolutePath));
            var projectRoot = NormalizeAssetPath(Path.GetDirectoryName(Application.dataPath) ?? string.Empty).TrimEnd('/');
            return normalizedAbsolutePath.Substring(projectRoot.Length + 1);
        }

        private static string NormalizeAssetPath(string path)
        {
            return path.Replace('\\', '/');
        }

        [Serializable]
        private sealed class AssemblyDefinitionJson
        {
            public string name;
            public string[] references;
        }
    }
}
