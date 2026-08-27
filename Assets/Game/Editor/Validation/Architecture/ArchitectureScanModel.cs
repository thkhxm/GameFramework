using System;
using System.Collections.Generic;
using System.Linq;

namespace TGF.Game.Editor.Validation.Architecture
{
    public static class ArchitectureDiagnosticCodes
    {
        public const string AotReferencesHotUpdate = "ARCH001";
        public const string HotUpdateReferencesPerformanceRuntime = "ARCH002";
        public const string EntitiesAssemblyConfiguredAsHotUpdate = "ARCH003";
        public const string PublicApiLeaksNativeType = "ARCH004";
        public const string RuntimeScriptUsesAssemblyCSharp = "ARCH005";
        public const string HybridClrConfigurationInvalid = "ARCH006";
        public const string BusinessAssemblyReferencesAddressables = "ARCH007";
        public const string AssemblyDependencyCannotBeResolved = "ARCH008";
    }

    public sealed class ArchitectureDiagnostic
    {
        public ArchitectureDiagnostic(string code, string subject, string message)
        {
            Code = code ?? string.Empty;
            Subject = subject ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public string Code { get; }

        public string Subject { get; }

        public string Message { get; }

        public override string ToString()
        {
            return $"[{Code}] {Subject}: {Message}";
        }
    }

    public sealed class AsmdefDescriptor
    {
        public AsmdefDescriptor(
            string name,
            string guid,
            string assetPath,
            IEnumerable<string> references,
            bool isBusinessAssembly)
        {
            Name = name ?? string.Empty;
            Guid = guid ?? string.Empty;
            AssetPath = assetPath ?? string.Empty;
            References = (references ?? Array.Empty<string>()).ToArray();
            IsBusinessAssembly = isBusinessAssembly;
        }

        public string Name { get; }

        public string Guid { get; }

        public string AssetPath { get; }

        public IReadOnlyList<string> References { get; }

        public bool IsBusinessAssembly { get; }
    }

    public sealed class RuntimeScriptDescriptor
    {
        public RuntimeScriptDescriptor(string assetPath, string assemblyName, bool hasContainingAsmdef)
        {
            AssetPath = assetPath ?? string.Empty;
            AssemblyName = assemblyName ?? string.Empty;
            HasContainingAsmdef = hasContainingAsmdef;
        }

        public string AssetPath { get; }

        public string AssemblyName { get; }

        public bool HasContainingAsmdef { get; }
    }

    public sealed class HybridClrConfigurationDescriptor
    {
        public HybridClrConfigurationDescriptor(
            bool isReadable,
            bool isEnabled,
            IEnumerable<string> hotUpdateAssemblies,
            string failureReason)
        {
            IsReadable = isReadable;
            IsEnabled = isEnabled;
            HotUpdateAssemblies = (hotUpdateAssemblies ?? Array.Empty<string>()).ToArray();
            FailureReason = failureReason ?? string.Empty;
        }

        public bool IsReadable { get; }

        public bool IsEnabled { get; }

        public IReadOnlyList<string> HotUpdateAssemblies { get; }

        public string FailureReason { get; }
    }

    public sealed class PublicApiLeakDescriptor
    {
        public PublicApiLeakDescriptor(string apiPath, string forbiddenType)
        {
            ApiPath = apiPath ?? string.Empty;
            ForbiddenType = forbiddenType ?? string.Empty;
        }

        public string ApiPath { get; }

        public string ForbiddenType { get; }
    }

    public sealed class CompiledAssemblyDescriptor
    {
        public CompiledAssemblyDescriptor(
            string name,
            string sourcePath,
            IEnumerable<string> references,
            IEnumerable<PublicApiLeakDescriptor> publicApiLeaks)
        {
            Name = name ?? string.Empty;
            SourcePath = sourcePath ?? string.Empty;
            References = (references ?? Array.Empty<string>()).ToArray();
            PublicApiLeaks = (publicApiLeaks ?? Array.Empty<PublicApiLeakDescriptor>()).ToArray();
        }

        public string Name { get; }

        public string SourcePath { get; }

        public IReadOnlyList<string> References { get; }

        public IReadOnlyList<PublicApiLeakDescriptor> PublicApiLeaks { get; }
    }

    public sealed class ArchitectureScanSnapshot
    {
        public ArchitectureScanSnapshot(
            IEnumerable<AsmdefDescriptor> asmdefs,
            IEnumerable<RuntimeScriptDescriptor> runtimeScripts,
            HybridClrConfigurationDescriptor hybridClrConfiguration,
            IEnumerable<CompiledAssemblyDescriptor> compiledAssemblies,
            IEnumerable<ArchitectureDiagnostic> collectionDiagnostics = null)
        {
            Asmdefs = (asmdefs ?? Array.Empty<AsmdefDescriptor>()).ToArray();
            RuntimeScripts = (runtimeScripts ?? Array.Empty<RuntimeScriptDescriptor>()).ToArray();
            HybridClrConfiguration = hybridClrConfiguration ??
                new HybridClrConfigurationDescriptor(false, false, Array.Empty<string>(), "未提供 HybridCLR 配置快照");
            CompiledAssemblies = (compiledAssemblies ?? Array.Empty<CompiledAssemblyDescriptor>()).ToArray();
            CollectionDiagnostics = (collectionDiagnostics ?? Array.Empty<ArchitectureDiagnostic>()).ToArray();
        }

        public IReadOnlyList<AsmdefDescriptor> Asmdefs { get; }

        public IReadOnlyList<RuntimeScriptDescriptor> RuntimeScripts { get; }

        public HybridClrConfigurationDescriptor HybridClrConfiguration { get; }

        public IReadOnlyList<CompiledAssemblyDescriptor> CompiledAssemblies { get; }

        public IReadOnlyList<ArchitectureDiagnostic> CollectionDiagnostics { get; }
    }
}
