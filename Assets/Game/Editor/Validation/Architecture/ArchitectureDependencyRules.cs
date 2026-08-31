using System;
using System.Collections.Generic;
using System.Linq;

namespace TGF.Game.Editor.Validation.Architecture
{
    public static class ArchitectureDependencyRules
    {
        public const string EntitiesAotAssemblyName = "TGF.Game.Performance.Entities.AOT";

        public static readonly IReadOnlyList<string> ExpectedHotUpdateAssemblies = new[]
        {
            "TGF.Game.HotUpdate.Entry",
            "TGF.Game.HotUpdate.ConfigGenerated",
            "TGF.Game.HotUpdate.Gameplay",
            "TGF.Game.HotUpdate.UI",
            "TGF.Game.HotUpdate.Activities",
            "TGF.Game.HotUpdate.NetworkHandlers",
        };

        public static readonly IReadOnlyCollection<string> ForbiddenHotUpdateDependencies = new HashSet<string>(
            new[]
            {
                "Unity.Entities",
                "Unity.Entities.Graphics",
                "Unity.Burst",
                "Unity.Jobs",
                "Unity.Collections",
                "Unity.Mathematics",
                EntitiesAotAssemblyName,
                "Assembly-CSharp-firstpass",
                "DOTween",
                "DOTweenPro",
                "DOTween.Modules",
                "DOTweenPro.Scripts",
                "DemiLib",
                "UniTask.DOTween",
            },
            StringComparer.Ordinal);

        private static readonly IReadOnlyCollection<string> KnownPredefinedAssemblyReferences = new HashSet<string>(
            new[]
            {
                "Unity.Jobs",
                "UnityEngine",
                "UnityEditor",
            },
            StringComparer.Ordinal);

        public static IReadOnlyList<ArchitectureDiagnostic> Evaluate(ArchitectureScanSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var diagnostics = new List<ArchitectureDiagnostic>(snapshot.CollectionDiagnostics);
            var graph = BuildDependencyGraph(snapshot.Asmdefs, snapshot.CompiledAssemblies, diagnostics);

            ValidateAotDirection(graph, diagnostics);
            ValidateHotUpdateDependencies(graph, diagnostics);
            ValidateHybridClrConfiguration(snapshot, graph, diagnostics);
            ValidatePublicApiLeaks(snapshot.CompiledAssemblies, graph, diagnostics);
            ValidateRuntimeScriptAssemblies(snapshot.RuntimeScripts, diagnostics);
            ValidateAddressablesReferences(snapshot.Asmdefs, graph, diagnostics);

            return diagnostics
                .GroupBy(item => $"{item.Code}\n{item.Subject}\n{item.Message}", StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(item => item.Code, StringComparer.Ordinal)
                .ThenBy(item => item.Subject, StringComparer.Ordinal)
                .ThenBy(item => item.Message, StringComparer.Ordinal)
                .ToArray();
        }

        private static AssemblyDependencyGraph BuildDependencyGraph(
            IReadOnlyList<AsmdefDescriptor> asmdefs,
            IReadOnlyList<CompiledAssemblyDescriptor> compiledAssemblies,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            var graph = new AssemblyDependencyGraph();
            var names = new Dictionary<string, AsmdefDescriptor>(StringComparer.Ordinal);
            var guids = new Dictionary<string, AsmdefDescriptor>(StringComparer.OrdinalIgnoreCase);

            foreach (var asmdef in asmdefs.OrderBy(item => item.AssetPath, StringComparer.Ordinal))
            {
                var isControlledAsmdef = IsControlledAsmdef(asmdef);
                if (string.IsNullOrWhiteSpace(asmdef.Name))
                {
                    if (isControlledAsmdef)
                    {
                        diagnostics.Add(new ArchitectureDiagnostic(
                            ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                            asmdef.AssetPath,
                            "asmdef 缺少有效程序集名称"));
                    }

                    continue;
                }

                graph.AddNode(asmdef.Name);
                if (names.TryGetValue(asmdef.Name, out var existingByName))
                {
                    if (isControlledAsmdef || IsControlledAsmdef(existingByName))
                    {
                        diagnostics.Add(new ArchitectureDiagnostic(
                            ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                            asmdef.Name,
                            $"程序集名称重复：{existingByName.AssetPath} 与 {asmdef.AssetPath}"));
                    }
                }
                else
                {
                    names.Add(asmdef.Name, asmdef);
                }

                if (string.IsNullOrWhiteSpace(asmdef.Guid))
                {
                    if (isControlledAsmdef)
                    {
                        diagnostics.Add(new ArchitectureDiagnostic(
                            ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                            asmdef.AssetPath,
                            "asmdef 缺少可解析 GUID"));
                    }
                }
                else if (guids.TryGetValue(asmdef.Guid, out var existingByGuid))
                {
                    if (isControlledAsmdef || IsControlledAsmdef(existingByGuid))
                    {
                        diagnostics.Add(new ArchitectureDiagnostic(
                            ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                            asmdef.Guid,
                            $"asmdef GUID 重复：{existingByGuid.AssetPath} 与 {asmdef.AssetPath}"));
                    }
                }
                else
                {
                    guids.Add(asmdef.Guid, asmdef);
                }
            }

            foreach (var asmdef in asmdefs.Where(item => !string.IsNullOrWhiteSpace(item.Name)))
            {
                if (!IsControlledAsmdef(asmdef))
                {
                    continue;
                }

                foreach (var reference in asmdef.References)
                {
                    if (!TryResolveReference(reference, names, guids, out var resolvedName))
                    {
                        var normalizedReference = reference?.Trim() ?? string.Empty;
                        if (KnownPredefinedAssemblyReferences.Contains(normalizedReference))
                        {
                            graph.AddEdge(asmdef.Name, normalizedReference);
                            continue;
                        }

                        diagnostics.Add(new ArchitectureDiagnostic(
                            ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                            asmdef.Name,
                            $"无法解析 asmdef 依赖“{reference}”（{asmdef.AssetPath}）"));
                        continue;
                    }

                    graph.AddEdge(asmdef.Name, resolvedName);
                }
            }

            foreach (var assembly in compiledAssemblies)
            {
                if (string.IsNullOrWhiteSpace(assembly.Name))
                {
                    continue;
                }

                graph.AddNode(assembly.Name);
                foreach (var reference in assembly.References.Where(item => !string.IsNullOrWhiteSpace(item)))
                {
                    graph.AddEdge(assembly.Name, reference);
                }
            }

            return graph;
        }

        private static bool TryResolveReference(
            string reference,
            IReadOnlyDictionary<string, AsmdefDescriptor> names,
            IReadOnlyDictionary<string, AsmdefDescriptor> guids,
            out string resolvedName)
        {
            resolvedName = string.Empty;
            if (string.IsNullOrWhiteSpace(reference))
            {
                return false;
            }

            const string guidPrefix = "GUID:";
            if (reference.StartsWith(guidPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var guid = reference.Substring(guidPrefix.Length).Trim();
                if (!guids.TryGetValue(guid, out var targetByGuid))
                {
                    return false;
                }

                resolvedName = targetByGuid.Name;
                return true;
            }

            if (!names.TryGetValue(reference.Trim(), out var targetByName))
            {
                return false;
            }

            resolvedName = targetByName.Name;
            return true;
        }

        private static void ValidateAotDirection(
            AssemblyDependencyGraph graph,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            foreach (var source in graph.Nodes.Where(IsAotAssembly).OrderBy(item => item, StringComparer.Ordinal))
            {
                foreach (var target in graph.Nodes.Where(IsHotUpdateAssembly).OrderBy(item => item, StringComparer.Ordinal))
                {
                    if (!graph.TryFindPath(source, target, out var path))
                    {
                        continue;
                    }

                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.AotReferencesHotUpdate,
                        source,
                        $"AOT 程序集不得直接或传递引用热更新程序集；依赖路径：{string.Join(" -> ", path)}"));
                }
            }
        }

        private static void ValidateHotUpdateDependencies(
            AssemblyDependencyGraph graph,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            foreach (var source in graph.Nodes.Where(IsHotUpdateAssembly).OrderBy(item => item, StringComparer.Ordinal))
            {
                foreach (var forbidden in ForbiddenHotUpdateDependencies.OrderBy(item => item, StringComparer.Ordinal))
                {
                    if (!graph.TryFindPath(source, forbidden, out var path))
                    {
                        continue;
                    }

                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.HotUpdateReferencesPerformanceRuntime,
                        source,
                        $"热更新程序集不得直接或传递引用“{forbidden}”；依赖路径：{string.Join(" -> ", path)}"));
                }
            }
        }

        private static void ValidateHybridClrConfiguration(
            ArchitectureScanSnapshot snapshot,
            AssemblyDependencyGraph graph,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            var configuration = snapshot.HybridClrConfiguration;
            if (!configuration.IsReadable)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "ProjectSettings/HybridCLRSettings.asset",
                    $"HybridCLR 配置不可读取，扫描按失败处理：{configuration.FailureReason}"));
                return;
            }

            if (!configuration.IsEnabled)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "ProjectSettings/HybridCLRSettings.asset",
                    "HybridCLR 未启用"));
            }

            var actualHotUpdateAsmdefs = new HashSet<string>(
                graph.Nodes.Where(IsHotUpdateAssembly),
                StringComparer.Ordinal);
            var unexpectedHotUpdateAsmdefs = actualHotUpdateAsmdefs
                .Except(ExpectedHotUpdateAssemblies, StringComparer.Ordinal)
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedHotUpdateAsmdefs.Length > 0)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "热更新程序集清单",
                    $"存在未纳入受控预期清单的热更新程序集：{string.Join("、", unexpectedHotUpdateAsmdefs)}"));
            }

            var expected = new HashSet<string>(
                ExpectedHotUpdateAssemblies.Where(actualHotUpdateAsmdefs.Contains),
                StringComparer.Ordinal);
            if (expected.Count == 0)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "热更新程序集清单",
                    "未发现任何预期的 HotUpdate asmdef，无法证明 HybridCLR 配置完整"));
            }

            var invalidConfiguredNames = configuration.HotUpdateAssemblies
                .Where(string.IsNullOrWhiteSpace)
                .ToArray();
            if (invalidConfiguredNames.Length > 0)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "ProjectSettings/HybridCLRSettings.asset",
                    "HybridCLR 热更新清单包含空程序集名称"));
            }

            var configured = configuration.HotUpdateAssemblies
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(NormalizeAssemblyName)
                .ToArray();
            if (configured.Length != configured.Distinct(StringComparer.Ordinal).Count())
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "ProjectSettings/HybridCLRSettings.asset",
                    "HybridCLR 热更新清单包含重复程序集"));
            }

            var configuredSet = new HashSet<string>(configured, StringComparer.Ordinal);
            var missing = expected.Except(configuredSet, StringComparer.Ordinal).OrderBy(item => item, StringComparer.Ordinal).ToArray();
            var extra = configuredSet.Except(expected, StringComparer.Ordinal).OrderBy(item => item, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0 || extra.Length > 0)
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid,
                    "ProjectSettings/HybridCLRSettings.asset",
                    $"HybridCLR 热更新清单与实际预期不一致；缺少：{FormatNames(missing)}；多余：{FormatNames(extra)}"));
            }

            if (configuredSet.Contains(EntitiesAotAssemblyName))
            {
                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.EntitiesAssemblyConfiguredAsHotUpdate,
                    EntitiesAotAssemblyName,
                    "Entities AOT 程序集被加入 HybridCLR 热更新清单"));
            }
        }

        private static void ValidatePublicApiLeaks(
            IReadOnlyList<CompiledAssemblyDescriptor> compiledAssemblies,
            AssemblyDependencyGraph graph,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            var hotUpdateRoots = graph.Nodes.Where(IsHotUpdateAssembly).ToArray();
            var assembliesExposedToHotUpdate = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in hotUpdateRoots)
            {
                foreach (var reachable in graph.GetReachableNodes(root))
                {
                    if (IsAotAssembly(reachable))
                    {
                        assembliesExposedToHotUpdate.Add(reachable);
                    }
                }
            }

            foreach (var assembly in compiledAssemblies
                         .Where(item => assembliesExposedToHotUpdate.Contains(item.Name))
                         .OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                foreach (var leak in assembly.PublicApiLeaks
                             .OrderBy(item => item.ApiPath, StringComparer.Ordinal)
                             .ThenBy(item => item.ForbiddenType, StringComparer.Ordinal))
                {
                    diagnostics.Add(new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.PublicApiLeaksNativeType,
                        assembly.Name,
                        $"暴露给热更新层的公共 API“{leak.ApiPath}”泄漏原生类型“{leak.ForbiddenType}”"));
                }
            }
        }

        private static void ValidateRuntimeScriptAssemblies(
            IReadOnlyList<RuntimeScriptDescriptor> runtimeScripts,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            foreach (var script in runtimeScripts.OrderBy(item => item.AssetPath, StringComparer.Ordinal))
            {
                var explicitlyUsesAssemblyCSharp = script.AssemblyName.StartsWith("Assembly-CSharp", StringComparison.Ordinal);
                var cannotResolveToAsmdef = string.IsNullOrWhiteSpace(script.AssemblyName) && !script.HasContainingAsmdef;
                if (!explicitlyUsesAssemblyCSharp && !cannotResolveToAsmdef)
                {
                    continue;
                }

                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.RuntimeScriptUsesAssemblyCSharp,
                    script.AssetPath,
                    string.IsNullOrWhiteSpace(script.AssemblyName)
                        ? "Assets/Game 运行时脚本不在任何 asmdef 边界内，将泄漏到 Assembly-CSharp"
                        : $"Assets/Game 运行时脚本被编译到“{script.AssemblyName}”"));
            }
        }

        private static void ValidateAddressablesReferences(
            IReadOnlyList<AsmdefDescriptor> asmdefs,
            AssemblyDependencyGraph graph,
            ICollection<ArchitectureDiagnostic> diagnostics)
        {
            foreach (var asmdef in asmdefs
                         .Where(item => item.IsBusinessAssembly)
                         .OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                if (!graph.HasDirectEdge(asmdef.Name, "Unity.Addressables"))
                {
                    continue;
                }

                diagnostics.Add(new ArchitectureDiagnostic(
                    ArchitectureDiagnosticCodes.BusinessAssemblyReferencesAddressables,
                    asmdef.Name,
                    $"业务 asmdef 不得直接引用 Addressables（{asmdef.AssetPath}）；资源主线必须保持 YooAsset 单一来源"));
            }
        }

        private static bool IsAotAssembly(string name)
        {
            return name.StartsWith("TGF.Game.", StringComparison.Ordinal) &&
                   name.EndsWith(".AOT", StringComparison.Ordinal);
        }

        private static bool IsHotUpdateAssembly(string name)
        {
            return name.StartsWith("TGF.Game.HotUpdate.", StringComparison.Ordinal);
        }

        private static string NormalizeAssemblyName(string name)
        {
            var trimmed = name.Trim();
            return trimmed.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring(0, trimmed.Length - 4)
                : trimmed;
        }

        private static string FormatNames(IReadOnlyCollection<string> names)
        {
            return names.Count == 0 ? "无" : string.Join("、", names);
        }

        private static bool IsControlledAsmdef(AsmdefDescriptor asmdef)
        {
            return asmdef.AssetPath.StartsWith("Assets/Game/", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class AssemblyDependencyGraph
        {
            private readonly Dictionary<string, HashSet<string>> edges =
                new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            public IEnumerable<string> Nodes => edges.Keys;

            public void AddNode(string name)
            {
                if (!edges.ContainsKey(name))
                {
                    edges.Add(name, new HashSet<string>(StringComparer.Ordinal));
                }
            }

            public void AddEdge(string source, string target)
            {
                AddNode(source);
                AddNode(target);
                edges[source].Add(target);
            }

            public bool HasDirectEdge(string source, string target)
            {
                return edges.TryGetValue(source, out var references) && references.Contains(target);
            }

            public IEnumerable<string> GetReachableNodes(string source)
            {
                if (!edges.ContainsKey(source))
                {
                    yield break;
                }

                var visited = new HashSet<string>(StringComparer.Ordinal) { source };
                var queue = new Queue<string>();
                queue.Enqueue(source);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    foreach (var next in edges[current].OrderBy(item => item, StringComparer.Ordinal))
                    {
                        if (!visited.Add(next))
                        {
                            continue;
                        }

                        queue.Enqueue(next);
                        yield return next;
                    }
                }
            }

            public bool TryFindPath(string source, string target, out IReadOnlyList<string> path)
            {
                path = Array.Empty<string>();
                if (string.Equals(source, target, StringComparison.Ordinal) ||
                    !edges.ContainsKey(source) ||
                    !edges.ContainsKey(target))
                {
                    return false;
                }

                var previous = new Dictionary<string, string>(StringComparer.Ordinal);
                var visited = new HashSet<string>(StringComparer.Ordinal) { source };
                var queue = new Queue<string>();
                queue.Enqueue(source);

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    foreach (var next in edges[current].OrderBy(item => item, StringComparer.Ordinal))
                    {
                        if (!visited.Add(next))
                        {
                            continue;
                        }

                        previous[next] = current;
                        if (string.Equals(next, target, StringComparison.Ordinal))
                        {
                            path = ReconstructPath(source, target, previous);
                            return true;
                        }

                        queue.Enqueue(next);
                    }
                }

                return false;
            }

            private static IReadOnlyList<string> ReconstructPath(
                string source,
                string target,
                IReadOnlyDictionary<string, string> previous)
            {
                var result = new List<string> { target };
                var current = target;
                while (!string.Equals(current, source, StringComparison.Ordinal))
                {
                    current = previous[current];
                    result.Add(current);
                }

                result.Reverse();
                return result;
            }
        }
    }
}
