using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using UnityEditor;
using UnityEditor.Compilation;

namespace TGF.Game.Editor.Stage7
{
    /// <summary>
    /// 使用已编译 Player DLL 验证热更新依赖和 AOT 公共 API，避免源码别名绕过门禁。
    /// </summary>
    public static class Stage7CompiledBoundaryScanner
    {
        private static readonly string[] ForbiddenAssemblyNames =
        {
            "Unity.Entities",
            "Unity.Entities.Graphics",
            "Unity.Burst",
            "Unity.Jobs",
            "Unity.Collections",
            "Unity.Mathematics",
            "TGF.Game.Performance.Entities.AOT",
        };

        private static readonly string[] ForbiddenNamespacePrefixes =
        {
            "Unity.Entities",
            "Unity.Burst",
            "Unity.Jobs",
            "Unity.Collections",
            "Unity.Mathematics",
        };

        public static IReadOnlyList<string> Scan()
        {
            var diagnostics = new List<string>();
            UnityEditor.Compilation.Assembly[] playerAssemblies = CompilationPipeline
                .GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Where(item => item.name.StartsWith("TGF.Game.", StringComparison.Ordinal))
                .OrderBy(item => item.name, StringComparer.Ordinal)
                .ToArray();

            foreach (UnityEditor.Compilation.Assembly compiled in playerAssemblies)
            {
                string path = ResolveAssemblyPath(compiled);
                if (path == null)
                {
                    diagnostics.Add($"无法定位已编译程序集：{compiled.name}。");
                    continue;
                }

                try
                {
                    using var resolver = CreateResolver(compiled, path);
                    using var stream = File.Open(
                        path,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var assembly = AssemblyDefinition.ReadAssembly(
                        stream,
                        new ReaderParameters
                        {
                            InMemory = true,
                            ReadingMode = ReadingMode.Immediate,
                            ReadSymbols = false,
                            AssemblyResolver = resolver,
                        });
                    if (IsHotUpdate(compiled.name))
                    {
                        ScanHotUpdateReferences(assembly, diagnostics);
                    }

                    if (compiled.name.EndsWith(".AOT", StringComparison.Ordinal))
                    {
                        ScanPublicApi(assembly.MainModule, compiled.name, diagnostics);
                    }
                }
                catch (Exception exception)
                {
                    diagnostics.Add($"无法扫描程序集 {compiled.name}：{exception.Message}");
                }
            }

            return diagnostics
                .Distinct(StringComparer.Ordinal)
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToArray();
        }

        private static DefaultAssemblyResolver CreateResolver(
            UnityEditor.Compilation.Assembly compiled,
            string assemblyPath)
        {
            var resolver = new DefaultAssemblyResolver();
            try
            {
                foreach (string directory in CollectSearchDirectories(compiled, assemblyPath))
                {
                    resolver.AddSearchDirectory(directory);
                }

                return resolver;
            }
            catch
            {
                resolver.Dispose();
                throw;
            }
        }

        private static IReadOnlyList<string> CollectSearchDirectories(
            UnityEditor.Compilation.Assembly compiled,
            string assemblyPath)
        {
            string editorContents = EditorApplication.applicationContentsPath;
            var candidates = new List<string>
            {
                Path.GetDirectoryName(assemblyPath),
                ToAbsolutePath(Path.Combine("Library", "ScriptAssemblies")),
                Path.Combine(editorContents, "Managed"),
                Path.Combine(editorContents, "Managed", "UnityEngine"),
                Path.Combine(editorContents, "NetStandard", "ref", "2.1.0"),
                Path.Combine(editorContents, "NetStandard", "compat", "2.1.0", "shims", "netfx"),
                Path.Combine(editorContents, "NetStandard", "compat", "2.1.0", "shims", "netstandard"),
                Path.Combine(editorContents, "UnityReferenceAssemblies", "unity-4.8-api"),
                Path.Combine(editorContents, "MonoBleedingEdge", "lib", "mono", "4.5"),
            };
            candidates.AddRange(compiled.compiledAssemblyReferences.Select(GetReferenceDirectory));
            candidates.AddRange(compiled.assemblyReferences.Select(item =>
                GetReferenceDirectory(item.outputPath)));
            return candidates
                .Where(item => !string.IsNullOrWhiteSpace(item) && Directory.Exists(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string GetReferenceDirectory(string referencePath)
        {
            if (string.IsNullOrWhiteSpace(referencePath))
            {
                return string.Empty;
            }

            string absolute = Path.IsPathRooted(referencePath)
                ? Path.GetFullPath(referencePath)
                : ToAbsolutePath(referencePath);
            return Path.GetDirectoryName(absolute) ?? string.Empty;
        }

        private static string ToAbsolutePath(string projectRelativePath)
        {
            string projectRoot = Directory.GetParent(UnityEngine.Application.dataPath)?.FullName
                ?? Environment.CurrentDirectory;
            return Path.GetFullPath(Path.Combine(projectRoot, projectRelativePath));
        }

        private static void ScanHotUpdateReferences(
            AssemblyDefinition assembly,
            ICollection<string> diagnostics)
        {
            foreach (AssemblyNameReference reference in assembly.MainModule.AssemblyReferences)
            {
                if (ForbiddenAssemblyNames.Any(forbidden =>
                        string.Equals(reference.Name, forbidden, StringComparison.Ordinal) ||
                        reference.Name.StartsWith(forbidden + ".", StringComparison.Ordinal)))
                {
                    diagnostics.Add(
                        $"热更新程序集 {assembly.Name.Name} 引用了禁止依赖 {reference.Name}。");
                }
            }
        }

        private static void ScanPublicApi(
            ModuleDefinition module,
            string assemblyName,
            ICollection<string> diagnostics)
        {
            foreach (TypeDefinition type in EnumerateTypes(module.Types).Where(IsExternallyVisible))
            {
                InspectType(type.BaseType, $"{type.FullName} 的基类", assemblyName, diagnostics);
                foreach (InterfaceImplementation implementation in type.Interfaces)
                {
                    InspectType(
                        implementation.InterfaceType,
                        $"{type.FullName} 的接口",
                        assemblyName,
                        diagnostics);
                }

                InspectGenericParameters(type.GenericParameters, type.FullName, assemblyName, diagnostics);
                foreach (FieldDefinition field in type.Fields.Where(IsExternallyVisible))
                {
                    InspectType(
                        field.FieldType,
                        $"{type.FullName}.{field.Name}",
                        assemblyName,
                        diagnostics);
                }

                foreach (MethodDefinition method in type.Methods.Where(IsExternallyVisible))
                {
                    InspectType(
                        method.ReturnType,
                        $"{method.FullName} 的返回值",
                        assemblyName,
                        diagnostics);
                    foreach (ParameterDefinition parameter in method.Parameters)
                    {
                        InspectType(
                            parameter.ParameterType,
                            $"{method.FullName} 的参数 {parameter.Name}",
                            assemblyName,
                            diagnostics);
                    }

                    InspectGenericParameters(
                        method.GenericParameters,
                        method.FullName,
                        assemblyName,
                        diagnostics);
                }

                foreach (PropertyDefinition property in type.Properties.Where(IsExternallyVisible))
                {
                    InspectType(
                        property.PropertyType,
                        $"{type.FullName}.{property.Name}",
                        assemblyName,
                        diagnostics);
                }

                foreach (EventDefinition eventDefinition in type.Events.Where(IsExternallyVisible))
                {
                    InspectType(
                        eventDefinition.EventType,
                        $"{type.FullName}.{eventDefinition.Name}",
                        assemblyName,
                        diagnostics);
                }
            }
        }

        private static void InspectGenericParameters(
            IEnumerable<GenericParameter> parameters,
            string apiPath,
            string assemblyName,
            ICollection<string> diagnostics)
        {
            foreach (GenericParameter parameter in parameters)
            {
                foreach (GenericParameterConstraint constraint in parameter.Constraints)
                {
                    InspectType(
                        constraint.ConstraintType,
                        $"{apiPath} 的泛型约束 {parameter.Name}",
                        assemblyName,
                        diagnostics);
                }
            }
        }

        private static void InspectType(
            TypeReference type,
            string apiPath,
            string assemblyName,
            ICollection<string> diagnostics)
        {
            InspectType(type, apiPath, assemblyName, diagnostics, new HashSet<string>(StringComparer.Ordinal));
        }

        private static void InspectType(
            TypeReference type,
            string apiPath,
            string assemblyName,
            ICollection<string> diagnostics,
            ISet<string> visited)
        {
            if (type == null || !visited.Add(type.FullName))
            {
                return;
            }

            string typeNamespace = type.Namespace ?? string.Empty;
            if (ForbiddenNamespacePrefixes.Any(prefix =>
                    string.Equals(typeNamespace, prefix, StringComparison.Ordinal) ||
                    typeNamespace.StartsWith(prefix + ".", StringComparison.Ordinal)))
            {
                diagnostics.Add(
                    $"AOT 程序集 {assemblyName} 的公共 API“{apiPath}”泄漏禁止类型 {type.FullName}。");
            }

            if (type.DeclaringType != null)
            {
                InspectType(type.DeclaringType, apiPath, assemblyName, diagnostics, visited);
            }

            if (type is GenericInstanceType generic)
            {
                foreach (TypeReference argument in generic.GenericArguments)
                {
                    InspectType(argument, apiPath, assemblyName, diagnostics, visited);
                }
            }

            if (type is TypeSpecification specification && !(type is GenericInstanceType))
            {
                InspectType(specification.ElementType, apiPath, assemblyName, diagnostics, visited);
            }
        }

        private static IEnumerable<TypeDefinition> EnumerateTypes(IEnumerable<TypeDefinition> roots)
        {
            foreach (TypeDefinition type in roots)
            {
                yield return type;
                foreach (TypeDefinition nested in EnumerateTypes(type.NestedTypes))
                {
                    yield return nested;
                }
            }
        }

        private static bool IsExternallyVisible(TypeDefinition type)
        {
            if (!type.IsNested)
            {
                return type.IsPublic;
            }

            return (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) &&
                   IsExternallyVisible(type.DeclaringType);
        }

        private static bool IsExternallyVisible(FieldDefinition field) =>
            field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;

        private static bool IsExternallyVisible(MethodDefinition method) =>
            method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        private static bool IsExternallyVisible(PropertyDefinition property) =>
            (property.GetMethod != null && IsExternallyVisible(property.GetMethod)) ||
            (property.SetMethod != null && IsExternallyVisible(property.SetMethod));

        private static bool IsExternallyVisible(EventDefinition eventDefinition) =>
            (eventDefinition.AddMethod != null && IsExternallyVisible(eventDefinition.AddMethod)) ||
            (eventDefinition.RemoveMethod != null && IsExternallyVisible(eventDefinition.RemoveMethod));

        private static bool IsHotUpdate(string name) =>
            name.StartsWith("TGF.Game.HotUpdate.", StringComparison.Ordinal);

        private static string ResolveAssemblyPath(UnityEditor.Compilation.Assembly assembly)
        {
            string[] candidates =
            {
                assembly.outputPath,
                Path.Combine("Library", "ScriptAssemblies", assembly.name + ".dll"),
            };
            foreach (string candidate in candidates.Where(item => !string.IsNullOrWhiteSpace(item)))
            {
                string absolute = Path.IsPathRooted(candidate)
                    ? Path.GetFullPath(candidate)
                    : ToAbsolutePath(candidate);
                if (File.Exists(absolute))
                {
                    return absolute;
                }
            }

            return null;
        }
    }
}
