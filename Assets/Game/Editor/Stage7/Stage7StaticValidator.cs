using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TGF.Game.Editor.Validation.Architecture;
using TGF.Game.Performance.Pathfinding;
using Unity.Burst;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace TGF.Game.Editor.Stage7
{
    public static class Stage7StaticValidator
    {
        private const string EntitiesAssemblyName = "TGF.Game.Performance.Entities.AOT";
        private const string EntitiesSymbol = "TGF_ENABLE_ENTITIES";
        private const string EntitiesAsmdefPath =
            "Assets/Game/AOT/Performance/Entities/TGF.Game.Performance.Entities.AOT.asmdef";

        private static readonly string[] ForbiddenHotUpdateTokens =
        {
            "Unity.Entities",
            "Unity.Burst",
            "Unity.Jobs",
            "Unity.Collections",
            "Unity.Mathematics",
            "NativeArray<",
            "NativeList<",
            "NativeHashMap<",
            "NativeParallelHashMap<",
            "JobHandle",
        };

        [MenuItem("TGF/阶段7/验证性能层静态门禁")]
        public static void Validate()
        {
            ValidateOrThrow();
            Debug.Log("[FRAMEWORK_STAGE7_STATIC_READY] 阶段7/8性能层静态门禁通过。");
        }

        public static void ValidateForCli()
        {
            Validate();
        }

        public static void ValidateOrThrow()
        {
            ValidatePackageBaseline();
            ValidateEntitiesDefaultDisabled();
            ValidateCommercialAdapterGate();
            ValidateJobsBurstSource();
            ValidateHotUpdateSourcesAndAsmdefs();
            ValidateArchitectureGraph();
            Stage7PlayerEvidenceImporter.ValidateApiContract();
            IReadOnlyList<string> compiledDiagnostics = Stage7CompiledBoundaryScanner.Scan();
            if (compiledDiagnostics.Count > 0)
            {
                throw new InvalidOperationException(
                    "阶段7已编译边界扫描失败：" + Environment.NewLine +
                    string.Join(Environment.NewLine, compiledDiagnostics));
            }
        }

        private static void ValidatePackageBaseline()
        {
            RequirePackage("Packages/com.unity.burst", "1.8.30");
            RequirePackage("Packages/com.unity.collections", "6.5.0");
            RequirePackage("Packages/com.unity.memoryprofiler", "1.1.12");
            RequirePackage("Packages/com.unity.performance.profile-analyzer", "1.4.0");
            if (!BurstCompiler.IsEnabled)
            {
                throw new InvalidOperationException("Burst 编译器当前被禁用，不能验证阶段7默认实现。");
            }
        }

        private static void RequirePackage(string assetPath, string expectedVersion)
        {
            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
            if (package == null)
            {
                throw new InvalidOperationException($"阶段7缺少包：{assetPath}。");
            }

            if (!string.Equals(package.version, expectedVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"包 {package.name} 版本应为 {expectedVersion}，实际为 {package.version}。");
            }
        }

        private static void ValidateEntitiesDefaultDisabled()
        {
            string manifest = ReadProjectFile("Packages/manifest.json");
            string lockFile = ReadProjectFile("Packages/packages-lock.json");
            if (manifest.Contains("com.unity.entities") || lockFile.Contains("com.unity.entities"))
            {
                throw new InvalidOperationException("阶段8默认关闭治理禁止安装或解析 Entities 包。");
            }

            string asmdef = ReadProjectFile(EntitiesAsmdefPath);
            var data = JsonUtility.FromJson<AsmdefData>(asmdef);
            if (data == null ||
                !string.Equals(data.name, EntitiesAssemblyName, StringComparison.Ordinal) ||
                data.defineConstraints == null ||
                data.defineConstraints.Length != 1 ||
                !string.Equals(data.defineConstraints[0], EntitiesSymbol, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Entities AOT 骨架必须仅由 TGF_ENABLE_ENTITIES 约束启用。");
            }

            NamedBuildTarget[] targets =
            {
                NamedBuildTarget.Standalone,
                NamedBuildTarget.Android,
                NamedBuildTarget.iOS,
                NamedBuildTarget.WebGL,
            };
            foreach (NamedBuildTarget target in targets)
            {
                string symbols = PlayerSettings.GetScriptingDefineSymbols(target);
                if (symbols.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Any(item => string.Equals(item.Trim(), EntitiesSymbol, StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException(
                        $"{target} 默认启用了 {EntitiesSymbol}，违反阶段8关闭策略。");
                }
            }
        }

        private static void ValidateCommercialAdapterGate()
        {
            var gate = new AstarProAdapterGate();
            if (gate.Availability.IsAvailable ||
                !string.Equals(
                    gate.Availability.RequiredVersion,
                    AstarProAdapterGate.RequiredVersion,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("A* Pro 授权资产缺失时可用性必须明确为 false。");
            }
        }

        private static void ValidateJobsBurstSource()
        {
            string jobsRoot = AbsoluteProjectPath("Assets/Game/AOT/Performance/Jobs");
            string combined = string.Join(
                Environment.NewLine,
                Directory.GetFiles(jobsRoot, "*.cs", SearchOption.AllDirectories)
                    .OrderBy(item => item, StringComparer.Ordinal)
                    .Select(File.ReadAllText));
            string[] requiredTokens =
            {
                "[BurstCompile]",
                "IJobParallelFor",
                "NativeParallelHashMap",
                "Allocator.Persistent",
                "CompleteActiveJob",
                "SortJob",
            };
            foreach (string token in requiredTokens)
            {
                if (!combined.Contains(token))
                {
                    throw new InvalidOperationException($"Jobs/Burst 实现缺少核心证据：{token}。");
                }
            }

            if (combined.Contains("Unity.Entities"))
            {
                throw new InvalidOperationException("阶段7 Jobs 默认实现不得依赖 Entities。");
            }
        }

        private static void ValidateHotUpdateSourcesAndAsmdefs()
        {
            string root = AbsoluteProjectPath("Assets/Game/HotUpdate");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file);
                foreach (string token in ForbiddenHotUpdateTokens)
                {
                    if (text.Contains(token))
                    {
                        throw new InvalidOperationException(
                            $"HotUpdate 源码包含性能层禁止类型：{ToProjectPath(file)} -> {token}。");
                    }
                }
            }

            foreach (string file in Directory.GetFiles(root, "*.asmdef", SearchOption.AllDirectories)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file);
                foreach (string token in ForbiddenHotUpdateTokens.Take(5).Append(EntitiesAssemblyName))
                {
                    if (text.Contains(token))
                    {
                        throw new InvalidOperationException(
                            $"HotUpdate asmdef 包含性能层禁止引用：{ToProjectPath(file)} -> {token}。");
                    }
                }
            }
        }

        private static void ValidateArchitectureGraph()
        {
            IReadOnlyList<ArchitectureDiagnostic> diagnostics = ArchitectureDependencyScan.ScanProject();
            string[] relevantCodes =
            {
                ArchitectureDiagnosticCodes.HotUpdateReferencesPerformanceRuntime,
                ArchitectureDiagnosticCodes.EntitiesAssemblyConfiguredAsHotUpdate,
                ArchitectureDiagnosticCodes.PublicApiLeaksNativeType,
                ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
            };
            ArchitectureDiagnostic[] relevant = diagnostics
                .Where(item => relevantCodes.Contains(item.Code, StringComparer.Ordinal))
                .ToArray();
            if (relevant.Length > 0)
            {
                throw new InvalidOperationException(
                    "阶段7架构依赖门禁失败：" + Environment.NewLine +
                    string.Join(Environment.NewLine, relevant.Select(item => item.ToString())));
            }
        }

        private static string ReadProjectFile(string projectRelativePath)
        {
            string path = AbsoluteProjectPath(projectRelativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"阶段7门禁缺少文件：{projectRelativePath}。", path);
            }

            return File.ReadAllText(path);
        }

        private static string AbsoluteProjectPath(string projectRelativePath)
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            return Path.GetFullPath(Path.Combine(root, projectRelativePath));
        }

        private static string ToProjectPath(string absolutePath)
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) +
                                    Path.DirectorySeparatorChar;
            string normalizedPath = Path.GetFullPath(absolutePath);
            return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                ? normalizedPath.Substring(normalizedRoot.Length).Replace('\\', '/')
                : normalizedPath.Replace('\\', '/');
        }

        [Serializable]
        private sealed class AsmdefData
        {
            public string name;
            public string[] defineConstraints;
        }
    }
}
