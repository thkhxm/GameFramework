using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using NUnit.Framework;
using TGF.Game.Editor.Validation.Architecture;

namespace TGF.Game.Tests.EditMode.Architecture
{
    public sealed class CecilCompiledAssemblyReaderTests
    {
        [Test]
        public void Read_PublicFieldRecursivelyContainsNativeArray_ReportsLeak()
        {
            using var stream = CreateAssemblyWithNestedNativeArrayField(FieldAttributes.Public);

            var descriptor = CecilCompiledAssemblyReader.Read(stream, "内存测试 DLL");

            Assert.That(descriptor.PublicApiLeaks.Count, Is.EqualTo(1));
            Assert.That(descriptor.PublicApiLeaks[0].ApiPath, Does.Contain("Items"));
            Assert.That(descriptor.PublicApiLeaks[0].ForbiddenType, Does.Contain("Unity.Collections.NativeArray"));
        }

        [Test]
        public void Read_PrivateFieldRecursivelyContainsNativeArray_DoesNotReportLeak()
        {
            using var stream = CreateAssemblyWithNestedNativeArrayField(FieldAttributes.Private);

            var descriptor = CecilCompiledAssemblyReader.Read(stream, "内存测试 DLL");

            Assert.That(descriptor.PublicApiLeaks, Is.Empty);
        }

        [TestCase("Unity.Entities", "Entity")]
        [TestCase("Unity.Entities", "World")]
        [TestCase("Unity.Entities", "EntityManager")]
        [TestCase("Unity.Entities", "BlobAssetReference`1")]
        [TestCase("Unity.Jobs", "JobHandle")]
        [TestCase("Unity.Collections", "NativeList`1")]
        [TestCase("Unity.Collections.LowLevel.Unsafe", "NativeHashMap`2")]
        public void Read_PublicFieldUsesForbiddenType_ReportsLeak(string typeNamespace, string typeName)
        {
            using var stream = CreateAssemblyWithForbiddenField(typeNamespace, typeName);

            var descriptor = CecilCompiledAssemblyReader.Read(stream, "内存测试 DLL");

            Assert.That(descriptor.PublicApiLeaks.Any(item => item.ForbiddenType.Contains(typeName.Split('`')[0])), Is.True);
        }

        [TestCase("Unity.Entities", "Entity", "Unity.Entities")]
        [TestCase("Unity.Entities.Graphics", "RenderMesh", "Unity.Entities.Graphics")]
        [TestCase("Unity.Burst", "BurstCompileAttribute", "Unity.Burst")]
        [TestCase("Unity.Jobs", "JobHandle", "Unity.Jobs")]
        [TestCase("Unity.Collections", "NativeArray`1", "Unity.Collections")]
        [TestCase("Unity.Mathematics", "float3", "Unity.Mathematics")]
        public void Read_ForbiddenNamespaceTypeReference_AddsSyntheticDependency(
            string typeNamespace,
            string typeName,
            string expectedDependency)
        {
            using var stream = CreateAssemblyWithForbiddenField(typeNamespace, typeName);

            var descriptor = CecilCompiledAssemblyReader.Read(stream, "内存测试 DLL");

            Assert.That(descriptor.References, Does.Contain(expectedDependency));
        }

        private static MemoryStream CreateAssemblyWithNestedNativeArrayField(FieldAttributes visibility)
        {
            var assembly = CreateAssembly(out var module, out var contract);
            var unityCollections = new AssemblyNameReference("Unity.Collections", new Version(1, 0, 0, 0));
            module.AssemblyReferences.Add(unityCollections);

            var nativeArrayDefinition = new TypeReference(
                "Unity.Collections",
                "NativeArray`1",
                module,
                unityCollections,
                true);
            var nativeArray = new GenericInstanceType(nativeArrayDefinition);
            nativeArray.GenericArguments.Add(module.TypeSystem.Int32);

            var readOnlyListDefinition = new TypeReference(
                "System.Collections.Generic",
                "IReadOnlyList`1",
                module,
                module.TypeSystem.CoreLibrary);
            var readOnlyList = new GenericInstanceType(readOnlyListDefinition);
            readOnlyList.GenericArguments.Add(new ArrayType(nativeArray));
            contract.Fields.Add(new FieldDefinition("Items", visibility, readOnlyList));

            return WriteAndDispose(assembly);
        }

        private static MemoryStream CreateAssemblyWithForbiddenField(string typeNamespace, string typeName)
        {
            var assembly = CreateAssembly(out var module, out var contract);
            var scope = new AssemblyNameReference(typeNamespace, new Version(1, 0, 0, 0));
            module.AssemblyReferences.Add(scope);
            TypeReference fieldType = new TypeReference(typeNamespace, typeName, module, scope, true);
            var genericAritySeparator = typeName.IndexOf('`');
            if (genericAritySeparator >= 0)
            {
                var argumentCount = int.Parse(typeName.Substring(genericAritySeparator + 1));
                var genericType = new GenericInstanceType(fieldType);
                for (var index = 0; index < argumentCount; index++)
                {
                    genericType.GenericArguments.Add(module.TypeSystem.Int32);
                }

                fieldType = genericType;
            }

            contract.Fields.Add(new FieldDefinition("Value", FieldAttributes.Public, fieldType));
            return WriteAndDispose(assembly);
        }

        private static AssemblyDefinition CreateAssembly(out ModuleDefinition module, out TypeDefinition contract)
        {
            var assembly = AssemblyDefinition.CreateAssembly(
                new AssemblyNameDefinition("TGF.Game.Contracts.AOT", new Version(1, 0, 0, 0)),
                "TGF.Game.Contracts.AOT",
                ModuleKind.Dll);
            module = assembly.MainModule;
            contract = new TypeDefinition(
                "TGF.Game.Contracts",
                "ITestContract",
                TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract,
                null);
            module.Types.Add(contract);
            return assembly;
        }

        private static MemoryStream WriteAndDispose(AssemblyDefinition assembly)
        {
            var stream = new MemoryStream();
            assembly.Write(stream);
            assembly.Dispose();
            stream.Position = 0;
            return stream;
        }
    }
}
