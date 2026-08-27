using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace TGF.Game.Editor.Validation.Architecture
{
    public static class CecilCompiledAssemblyReader
    {
        public static CompiledAssemblyDescriptor Read(string assemblyPath)
        {
            return Read(assemblyPath, Array.Empty<string>());
        }

        public static CompiledAssemblyDescriptor Read(string assemblyPath, IEnumerable<string> searchDirectories)
        {
            using var resolver = new DefaultAssemblyResolver();
            var directories = (searchDirectories ?? Array.Empty<string>())
                .Append(Path.GetDirectoryName(assemblyPath) ?? string.Empty)
                .Where(item => !string.IsNullOrWhiteSpace(item) && Directory.Exists(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase);
            foreach (var directory in directories)
            {
                resolver.AddSearchDirectory(directory);
            }

            using var stream = File.Open(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(stream, assemblyPath, resolver);
        }

        public static CompiledAssemblyDescriptor Read(Stream assemblyStream, string sourcePath)
        {
            return Read(assemblyStream, sourcePath, null);
        }

        private static CompiledAssemblyDescriptor Read(
            Stream assemblyStream,
            string sourcePath,
            IAssemblyResolver assemblyResolver)
        {
            if (assemblyStream == null)
            {
                throw new ArgumentNullException(nameof(assemblyStream));
            }

            var readerParameters = new ReaderParameters
            {
                InMemory = true,
                ReadSymbols = false,
                ReadingMode = ReadingMode.Immediate,
            };
            if (assemblyResolver != null)
            {
                readerParameters.AssemblyResolver = assemblyResolver;
            }

            using var assembly = AssemblyDefinition.ReadAssembly(assemblyStream, readerParameters);

            var references = new HashSet<string>(assembly.MainModule.AssemblyReferences
                .Select(item => item.Name)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (var typeReference in assembly.MainModule.GetTypeReferences())
            {
                var forbiddenDependency = MapForbiddenNamespaceDependency(typeReference.Namespace);
                if (forbiddenDependency != null)
                {
                    references.Add(forbiddenDependency);
                }
            }

            var leaks = FindPublicApiLeaks(assembly.MainModule);
            return new CompiledAssemblyDescriptor(
                assembly.Name.Name,
                sourcePath,
                references.OrderBy(item => item, StringComparer.Ordinal),
                leaks);
        }

        private static IReadOnlyList<PublicApiLeakDescriptor> FindPublicApiLeaks(ModuleDefinition module)
        {
            var leaks = new List<PublicApiLeakDescriptor>();
            foreach (var type in EnumerateTypes(module.Types).Where(IsExternallyVisible))
            {
                InspectTypeSignature(type, leaks);
                foreach (var field in type.Fields.Where(IsExternallyVisible))
                {
                    InspectTypeReference(field.FieldType, $"{type.FullName}.{field.Name}", leaks, new HashSet<string>(StringComparer.Ordinal));
                }

                foreach (var method in type.Methods.Where(IsExternallyVisible))
                {
                    InspectTypeReference(method.ReturnType, $"{method.FullName} 的返回值", leaks, new HashSet<string>(StringComparer.Ordinal));
                    foreach (var parameter in method.Parameters)
                    {
                        InspectTypeReference(
                            parameter.ParameterType,
                            $"{method.FullName} 的参数 {parameter.Name}",
                            leaks,
                            new HashSet<string>(StringComparer.Ordinal));
                    }

                    InspectGenericParameters(method.GenericParameters, method.FullName, leaks);
                }

                foreach (var property in type.Properties.Where(IsExternallyVisible))
                {
                    InspectTypeReference(property.PropertyType, $"{type.FullName}.{property.Name}", leaks, new HashSet<string>(StringComparer.Ordinal));
                    foreach (var parameter in property.Parameters)
                    {
                        InspectTypeReference(
                            parameter.ParameterType,
                            $"{type.FullName}.{property.Name} 的索引参数 {parameter.Name}",
                            leaks,
                            new HashSet<string>(StringComparer.Ordinal));
                    }
                }

                foreach (var eventDefinition in type.Events.Where(IsExternallyVisible))
                {
                    InspectTypeReference(
                        eventDefinition.EventType,
                        $"{type.FullName}.{eventDefinition.Name}",
                        leaks,
                        new HashSet<string>(StringComparer.Ordinal));
                }
            }

            return leaks
                .GroupBy(item => $"{item.ApiPath}\n{item.ForbiddenType}", StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(item => item.ApiPath, StringComparer.Ordinal)
                .ThenBy(item => item.ForbiddenType, StringComparer.Ordinal)
                .ToArray();
        }

        private static IEnumerable<TypeDefinition> EnumerateTypes(IEnumerable<TypeDefinition> roots)
        {
            foreach (var type in roots)
            {
                yield return type;
                foreach (var nested in EnumerateTypes(type.NestedTypes))
                {
                    yield return nested;
                }
            }
        }

        private static bool IsExternallyVisible(TypeDefinition type)
        {
            if (type.IsNested)
            {
                return (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) &&
                       IsExternallyVisible(type.DeclaringType);
            }

            return type.IsPublic;
        }

        private static bool IsExternallyVisible(FieldDefinition field)
        {
            return field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;
        }

        private static bool IsExternallyVisible(MethodDefinition method)
        {
            return method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;
        }

        private static bool IsExternallyVisible(PropertyDefinition property)
        {
            return (property.GetMethod != null && IsExternallyVisible(property.GetMethod)) ||
                   (property.SetMethod != null && IsExternallyVisible(property.SetMethod));
        }

        private static bool IsExternallyVisible(EventDefinition eventDefinition)
        {
            return (eventDefinition.AddMethod != null && IsExternallyVisible(eventDefinition.AddMethod)) ||
                   (eventDefinition.RemoveMethod != null && IsExternallyVisible(eventDefinition.RemoveMethod)) ||
                   (eventDefinition.InvokeMethod != null && IsExternallyVisible(eventDefinition.InvokeMethod));
        }

        private static void InspectTypeSignature(TypeDefinition type, ICollection<PublicApiLeakDescriptor> leaks)
        {
            if (type.BaseType != null)
            {
                InspectTypeReference(type.BaseType, $"{type.FullName} 的基类", leaks, new HashSet<string>(StringComparer.Ordinal));
            }

            foreach (var interfaceImplementation in type.Interfaces)
            {
                InspectTypeReference(
                    interfaceImplementation.InterfaceType,
                    $"{type.FullName} 的接口",
                    leaks,
                    new HashSet<string>(StringComparer.Ordinal));
            }

            InspectGenericParameters(type.GenericParameters, type.FullName, leaks);
        }

        private static void InspectGenericParameters(
            IEnumerable<GenericParameter> parameters,
            string apiPath,
            ICollection<PublicApiLeakDescriptor> leaks)
        {
            foreach (var parameter in parameters)
            {
                foreach (var constraint in parameter.Constraints)
                {
                    InspectTypeReference(
                        constraint.ConstraintType,
                        $"{apiPath} 的泛型约束 {parameter.Name}",
                        leaks,
                        new HashSet<string>(StringComparer.Ordinal));
                }
            }
        }

        private static void InspectTypeReference(
            TypeReference type,
            string apiPath,
            ICollection<PublicApiLeakDescriptor> leaks,
            ISet<string> visited)
        {
            if (type == null)
            {
                return;
            }

            var identity = type.FullName;
            if (!visited.Add(identity))
            {
                return;
            }

            if (IsForbiddenPublicApiType(type))
            {
                leaks.Add(new PublicApiLeakDescriptor(apiPath, type.FullName));
            }

            if (type.DeclaringType != null)
            {
                InspectTypeReference(type.DeclaringType, apiPath, leaks, visited);
            }

            if (type is GenericInstanceType genericInstance)
            {
                foreach (var argument in genericInstance.GenericArguments)
                {
                    InspectTypeReference(argument, apiPath, leaks, visited);
                }
            }

            if (type is TypeSpecification typeSpecification && !(type is GenericInstanceType))
            {
                InspectTypeReference(typeSpecification.ElementType, apiPath, leaks, visited);
            }

            if (type is OptionalModifierType optionalModifier)
            {
                InspectTypeReference(optionalModifier.ModifierType, apiPath, leaks, visited);
            }

            if (type is RequiredModifierType requiredModifier)
            {
                InspectTypeReference(requiredModifier.ModifierType, apiPath, leaks, visited);
            }

            if (type is GenericParameter genericParameter)
            {
                foreach (var constraint in genericParameter.Constraints)
                {
                    InspectTypeReference(constraint.ConstraintType, apiPath, leaks, visited);
                }
            }
        }

        private static bool IsForbiddenPublicApiType(TypeReference type)
        {
            if (type is TypeSpecification && !(type is GenericInstanceType))
            {
                return false;
            }

            var typeNamespace = type.Namespace ?? string.Empty;
            var nameWithoutArity = (type.Name ?? string.Empty).Split('`')[0];
            if (string.Equals(typeNamespace, "Unity.Entities", StringComparison.Ordinal) &&
                (string.Equals(nameWithoutArity, "Entity", StringComparison.Ordinal) ||
                 string.Equals(nameWithoutArity, "World", StringComparison.Ordinal) ||
                 string.Equals(nameWithoutArity, "EntityManager", StringComparison.Ordinal) ||
                 string.Equals(nameWithoutArity, "BlobAssetReference", StringComparison.Ordinal)))
            {
                return true;
            }

            if (string.Equals(typeNamespace, "Unity.Jobs", StringComparison.Ordinal) &&
                string.Equals(nameWithoutArity, "JobHandle", StringComparison.Ordinal))
            {
                return true;
            }

            return typeNamespace.StartsWith("Unity.Collections", StringComparison.Ordinal) &&
                   nameWithoutArity.StartsWith("Native", StringComparison.Ordinal);
        }

        private static string MapForbiddenNamespaceDependency(string typeNamespace)
        {
            if (string.IsNullOrWhiteSpace(typeNamespace))
            {
                return null;
            }

            if (typeNamespace.StartsWith("Unity.Entities.Graphics", StringComparison.Ordinal))
            {
                return "Unity.Entities.Graphics";
            }

            if (typeNamespace.StartsWith("Unity.Entities", StringComparison.Ordinal))
            {
                return "Unity.Entities";
            }

            if (typeNamespace.StartsWith("Unity.Burst", StringComparison.Ordinal))
            {
                return "Unity.Burst";
            }

            if (typeNamespace.StartsWith("Unity.Jobs", StringComparison.Ordinal))
            {
                return "Unity.Jobs";
            }

            if (typeNamespace.StartsWith("Unity.Collections", StringComparison.Ordinal))
            {
                return "Unity.Collections";
            }

            return typeNamespace.StartsWith("Unity.Mathematics", StringComparison.Ordinal)
                ? "Unity.Mathematics"
                : null;
        }
    }
}
