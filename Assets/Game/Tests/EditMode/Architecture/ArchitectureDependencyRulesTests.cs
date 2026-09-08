using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Editor.Validation.Architecture;

namespace TGF.Game.Tests.EditMode.Architecture
{
    public sealed class ArchitectureDependencyRulesTests
    {
        [Test]
        public void Evaluate_AotDirectlyReferencesHotUpdate_ReportsArch001()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var aot = Asmdef("TGF.Game.Foundation.AOT", hotUpdate.Name);

            var diagnostics = Evaluate(new[] { hotUpdate, aot });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.AotReferencesHotUpdate, "Foundation.AOT");
        }

        [Test]
        public void Evaluate_AotTransitivelyReferencesHotUpdate_ReportsDependencyPath()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Gameplay");
            var middle = Asmdef("TGF.Game.Foundation.AOT", hotUpdate.Name);
            var source = Asmdef("TGF.Game.Bootstrap.AOT", middle.Name);

            var diagnostics = Evaluate(new[] { hotUpdate, middle, source });

            Assert.That(
                diagnostics.Any(item =>
                    item.Code == ArchitectureDiagnosticCodes.AotReferencesHotUpdate &&
                    item.Subject == source.Name &&
                    item.Message.Contains($"{source.Name} -> {middle.Name} -> {hotUpdate.Name}")),
                Is.True);
        }

        [TestCase("Unity.Entities")]
        [TestCase("Unity.Entities.Graphics")]
        [TestCase("Unity.Burst")]
        [TestCase("Unity.Jobs")]
        [TestCase("Unity.Collections")]
        [TestCase("Unity.Mathematics")]
        [TestCase("TGF.Game.Performance.Entities.AOT")]
        [TestCase("Assembly-CSharp-firstpass")]
        [TestCase("DemiLib")]
        public void Evaluate_HotUpdateCompiledReferenceUsesForbiddenAssembly_ReportsArch002(string forbiddenAssembly)
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var compiled = new CompiledAssemblyDescriptor(
                hotUpdate.Name,
                "内存程序集",
                new[] { forbiddenAssembly },
                Array.Empty<PublicApiLeakDescriptor>());

            var diagnostics = Evaluate(new[] { hotUpdate }, compiledAssemblies: new[] { compiled });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.HotUpdateReferencesPerformanceRuntime, forbiddenAssembly);
        }

        [TestCase("DOTween")]
        [TestCase("DOTweenPro")]
        [TestCase("DOTween.Modules")]
        [TestCase("DOTweenPro.Scripts")]
        [TestCase("UniTask.DOTween")]
        public void Evaluate_HotUpdateReferencesPresentationTweenAssembly_DoesNotReportArch002(
            string tweenAssembly)
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.UI");
            var compiled = new CompiledAssemblyDescriptor(
                hotUpdate.Name,
                "内存程序集",
                new[] { tweenAssembly },
                Array.Empty<PublicApiLeakDescriptor>());

            var diagnostics = Evaluate(
                new[] { hotUpdate },
                compiledAssemblies: new[] { compiled });

            Assert.That(
                diagnostics.Any(item =>
                    item.Code == ArchitectureDiagnosticCodes.HotUpdateReferencesPerformanceRuntime
                    && item.Message.Contains(tweenAssembly, StringComparison.Ordinal)),
                Is.False);
        }

        [Test]
        public void Evaluate_HotUpdateTransitivelyReferencesForbiddenAssembly_ReportsDependencyPath()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Gameplay");
            var facade = Asmdef("TGF.Game.Foundation.AOT");
            var compiled = new[]
            {
                Compiled(hotUpdate.Name, facade.Name),
                Compiled(facade.Name, "Unity.Burst"),
            };

            var diagnostics = Evaluate(new[] { hotUpdate, facade }, compiledAssemblies: compiled);

            Assert.That(
                diagnostics.Any(item =>
                    item.Code == ArchitectureDiagnosticCodes.HotUpdateReferencesPerformanceRuntime &&
                    item.Message.Contains($"{hotUpdate.Name} -> {facade.Name} -> Unity.Burst")),
                Is.True);
        }

        [Test]
        public void Evaluate_EntitiesAotConfiguredAsHotUpdate_ReportsArch003()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var configuration = ReadableHybridClr(hotUpdate.Name, ArchitectureDependencyRules.EntitiesAotAssemblyName);

            var diagnostics = Evaluate(new[] { hotUpdate }, hybridClr: configuration);

            AssertDiagnostic(
                diagnostics,
                ArchitectureDiagnosticCodes.EntitiesAssemblyConfiguredAsHotUpdate,
                ArchitectureDependencyRules.EntitiesAotAssemblyName);
        }

        [Test]
        public void Evaluate_PublicApiLeaksNativeTypeFromReachableAot_ReportsArch004()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry", "TGF.Game.Contracts.AOT");
            var contracts = Asmdef("TGF.Game.Contracts.AOT");
            var compiled = new[]
            {
                Compiled(hotUpdate.Name, contracts.Name),
                new CompiledAssemblyDescriptor(
                    contracts.Name,
                    "内存程序集",
                    Array.Empty<string>(),
                    new[] { new PublicApiLeakDescriptor("IContract.Read()", "Unity.Collections.NativeArray`1") }),
            };

            var diagnostics = Evaluate(new[] { hotUpdate, contracts }, compiledAssemblies: compiled);

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.PublicApiLeaksNativeType, "NativeArray");
        }

        [Test]
        public void Evaluate_UnreachableAotPublicApiLeak_DoesNotReportArch004()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var isolated = Asmdef("TGF.Game.Internal.AOT");
            var compiled = new[]
            {
                Compiled(hotUpdate.Name),
                new CompiledAssemblyDescriptor(
                    isolated.Name,
                    "内存程序集",
                    Array.Empty<string>(),
                    new[] { new PublicApiLeakDescriptor("Internal.Read()", "Unity.Jobs.JobHandle") }),
            };

            var diagnostics = Evaluate(new[] { hotUpdate, isolated }, compiledAssemblies: compiled);

            Assert.That(diagnostics.Any(item => item.Code == ArchitectureDiagnosticCodes.PublicApiLeaksNativeType), Is.False);
        }

        [TestCase("Assembly-CSharp")]
        [TestCase("Assembly-CSharp-firstpass")]
        public void Evaluate_RuntimeScriptUsesPredefinedAssembly_ReportsArch005(string assemblyName)
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var script = new RuntimeScriptDescriptor("Assets/Game/Runtime/Leaked.cs", assemblyName, false);

            var diagnostics = Evaluate(new[] { hotUpdate }, runtimeScripts: new[] { script });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.RuntimeScriptUsesAssemblyCSharp, script.AssetPath);
        }

        [Test]
        public void Evaluate_UnresolvedRuntimeScriptWithoutContainingAsmdef_ReportsArch005()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var script = new RuntimeScriptDescriptor("Assets/Game/Runtime/Leaked.cs", string.Empty, false);

            var diagnostics = Evaluate(new[] { hotUpdate }, runtimeScripts: new[] { script });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.RuntimeScriptUsesAssemblyCSharp, "泄漏到 Assembly-CSharp");
        }

        [Test]
        public void Evaluate_HybridClrConfigurationUnreadable_ReportsArch006()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var configuration = new HybridClrConfigurationDescriptor(false, false, Array.Empty<string>(), "测试损坏配置");

            var diagnostics = Evaluate(new[] { hotUpdate }, hybridClr: configuration);

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid, "测试损坏配置");
        }

        [Test]
        public void Evaluate_HybridClrConfigurationDisabled_ReportsArch006()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var configuration = new HybridClrConfigurationDescriptor(true, false, new[] { hotUpdate.Name }, string.Empty);

            var diagnostics = Evaluate(new[] { hotUpdate }, hybridClr: configuration);

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid, "未启用");
        }

        [Test]
        public void Evaluate_HybridClrExpectedListMismatch_ReportsArch006()
        {
            var entry = Asmdef("TGF.Game.HotUpdate.Entry");
            var gameplay = Asmdef("TGF.Game.HotUpdate.Gameplay");
            var configuration = ReadableHybridClr(entry.Name);

            var diagnostics = Evaluate(new[] { entry, gameplay }, hybridClr: configuration);

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.HybridClrConfigurationInvalid, gameplay.Name);
        }

        [Test]
        public void Evaluate_BusinessAsmdefDirectlyReferencesAddressables_ReportsArch007()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var addressables = Asmdef("Unity.Addressables", assetPath: "Packages/com.unity.addressables/Runtime/Unity.Addressables.asmdef");
            var business = Asmdef("TGF.Game.Resource.AOT", addressables.Name, isBusinessAssembly: true);

            var diagnostics = Evaluate(new[] { hotUpdate, addressables, business });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.BusinessAssemblyReferencesAddressables, business.Name);
        }

        [Test]
        public void Evaluate_UnresolvedAsmdefGuid_ReportsArch008()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry", "GUID:ffffffffffffffffffffffffffffffff");

            var diagnostics = Evaluate(new[] { hotUpdate });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved, "GUID:ffffffff");
        }

        [Test]
        public void Evaluate_UnresolvedAsmdefName_ReportsArch008()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry", "Missing.Assembly");

            var diagnostics = Evaluate(new[] { hotUpdate });

            AssertDiagnostic(diagnostics, ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved, "Missing.Assembly");
        }

        [Test]
        public void Evaluate_KnownPredefinedAssemblyReference_DoesNotReportArch008()
        {
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry");
            var jobs = Asmdef("TGF.Game.Performance.Jobs.AOT", "Unity.Jobs");

            var diagnostics = Evaluate(new[] { hotUpdate, jobs });

            Assert.That(diagnostics.Any(item => item.Code == ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved), Is.False);
        }

        [Test]
        public void Evaluate_ValidGraph_ReturnsNoDiagnostics()
        {
            var contracts = Asmdef("TGF.Game.Contracts.AOT");
            var hotUpdate = Asmdef("TGF.Game.HotUpdate.Entry", contracts.Name);
            var compiled = new[]
            {
                Compiled(contracts.Name),
                Compiled(hotUpdate.Name, contracts.Name),
            };

            var diagnostics = Evaluate(new[] { contracts, hotUpdate }, compiledAssemblies: compiled);

            Assert.That(diagnostics, Is.Empty);
        }

        private static IReadOnlyList<ArchitectureDiagnostic> Evaluate(
            IEnumerable<AsmdefDescriptor> asmdefs,
            IEnumerable<RuntimeScriptDescriptor> runtimeScripts = null,
            HybridClrConfigurationDescriptor hybridClr = null,
            IEnumerable<CompiledAssemblyDescriptor> compiledAssemblies = null)
        {
            var asmdefArray = asmdefs.ToArray();
            var configuredNames = asmdefArray
                .Select(item => item.Name)
                .Where(ArchitectureDependencyRules.ExpectedHotUpdateAssemblies.Contains)
                .ToArray();
            var snapshot = new ArchitectureScanSnapshot(
                asmdefArray,
                runtimeScripts ?? Array.Empty<RuntimeScriptDescriptor>(),
                hybridClr ?? ReadableHybridClr(configuredNames),
                compiledAssemblies ?? Array.Empty<CompiledAssemblyDescriptor>());
            return ArchitectureDependencyRules.Evaluate(snapshot);
        }

        private static AsmdefDescriptor Asmdef(
            string name,
            string reference = null,
            bool isBusinessAssembly = false,
            string assetPath = null)
        {
            return new AsmdefDescriptor(
                name,
                CreateGuid(name),
                assetPath ?? $"Assets/Game/{name}/{name}.asmdef",
                reference == null ? Array.Empty<string>() : new[] { reference },
                isBusinessAssembly);
        }

        private static string CreateGuid(string value)
        {
            var hash = value.Aggregate(17, (current, character) => unchecked((current * 31) + character));
            return $"{Math.Abs((long)hash):x32}";
        }

        private static CompiledAssemblyDescriptor Compiled(string name, params string[] references)
        {
            return new CompiledAssemblyDescriptor(
                name,
                "内存程序集",
                references,
                Array.Empty<PublicApiLeakDescriptor>());
        }

        private static HybridClrConfigurationDescriptor ReadableHybridClr(params string[] names)
        {
            return new HybridClrConfigurationDescriptor(true, true, names, string.Empty);
        }

        private static void AssertDiagnostic(
            IEnumerable<ArchitectureDiagnostic> diagnostics,
            string code,
            string expectedText)
        {
            Assert.That(
                diagnostics.Any(item =>
                    item.Code == code &&
                    (item.Subject.Contains(expectedText) || item.Message.Contains(expectedText))),
                Is.True,
                $"未找到包含“{expectedText}”的 {code} 诊断");
        }
    }
}
