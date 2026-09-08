using System;
using System.Collections.Generic;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 构建期间已经验证的 SDK 工作区快照。
    /// </summary>
    public sealed class SdkWorkspaceSnapshot
    {
        internal SdkWorkspaceSnapshot(
            string lockPath,
            string lockSha256,
            string catalogSha256,
            string selectionId,
            string sdkGraphSha256,
            string target,
            string manifestSha256,
            string packagesLockSha256,
            SdkCompositionPlan composition,
            SdkInventorySnapshot inventory)
        {
            LockPath = lockPath;
            LockSha256 = lockSha256;
            CatalogSha256 = catalogSha256;
            SelectionId = selectionId;
            SdkGraphSha256 = sdkGraphSha256;
            Target = target;
            ManifestSha256 = manifestSha256;
            PackagesLockSha256 = packagesLockSha256;
            Composition = composition;
            Inventory = inventory;
        }

        public string LockPath { get; }

        public string LockSha256 { get; }

        public string CatalogSha256 { get; }

        public string SelectionId { get; }

        public string SdkGraphSha256 { get; }

        public string Target { get; }

        public string ManifestSha256 { get; }

        public string PackagesLockSha256 { get; }

        public SdkCompositionPlan Composition { get; }

        public SdkInventorySnapshot Inventory { get; }
    }

    /// <summary>
    /// 非默认选择的强类型 Composition 输入；不假设供应商工厂具有共同签名。
    /// </summary>
    public sealed class SdkCompositionPlan
    {
        internal SdkCompositionPlan(
            string selectionId,
            string sdkGraphSha256,
            string target,
            SdkCompositionProvider[] providers,
            string[] assemblyReferences)
        {
            SelectionId = selectionId;
            SdkGraphSha256 = sdkGraphSha256;
            Target = target;
            Providers = Array.AsReadOnly(providers ?? Array.Empty<SdkCompositionProvider>());
            AssemblyReferences = Array.AsReadOnly(
                assemblyReferences ?? Array.Empty<string>());
        }

        public string SelectionId { get; }

        public string SdkGraphSha256 { get; }

        public string Target { get; }

        public IReadOnlyList<SdkCompositionProvider> Providers { get; }

        public IReadOnlyList<string> AssemblyReferences { get; }

        public bool RequiresProviderMaterialization => Providers.Count > 0;
    }

    /// <summary>
    /// 一个 provider 的确定性装配输入。
    /// </summary>
    public sealed class SdkCompositionProvider
    {
        internal SdkCompositionProvider(
            string nodeId,
            string capability,
            string providerId,
            string adapterAssembly,
            string factoryType,
            string configurationReference)
        {
            NodeId = nodeId;
            Capability = capability;
            ProviderId = providerId;
            AdapterAssembly = adapterAssembly;
            FactoryType = factoryType;
            ConfigurationReference = configurationReference;
        }

        public string NodeId { get; }

        public string Capability { get; }

        public string ProviderId { get; }

        public string AdapterAssembly { get; }

        public string FactoryType { get; }

        public string ConfigurationReference { get; }
    }

    /// <summary>
    /// 已物化 provider 配置的可验证文件绑定；只记录路径与摘要，不记录配置内容。
    /// </summary>
    public sealed class SdkProviderMaterialization
    {
        public SdkProviderMaterialization(
            string nodeId,
            string configurationReference,
            string configurationPath)
        {
            NodeId = nodeId;
            ConfigurationReference = configurationReference;
            ConfigurationPath = configurationPath;
        }

        public string NodeId { get; }

        public string ConfigurationReference { get; }

        public string ConfigurationPath { get; }
    }

    /// <summary>
    /// Unity 当前加载状态的库存摘要。
    /// </summary>
    public sealed class SdkInventorySnapshot
    {
        internal SdkInventorySnapshot(
            string[] managedPackageIds,
            string[] providerAssemblies,
            string[] sdkPluginAssetPaths,
            string nativeInventorySha256)
        {
            ManagedPackageIds = Array.AsReadOnly(
                managedPackageIds ?? Array.Empty<string>());
            ProviderAssemblies = Array.AsReadOnly(
                providerAssemblies ?? Array.Empty<string>());
            SdkPluginAssetPaths = Array.AsReadOnly(
                sdkPluginAssetPaths ?? Array.Empty<string>());
            NativeInventorySha256 = nativeInventorySha256;
        }

        public IReadOnlyList<string> ManagedPackageIds { get; }

        public IReadOnlyList<string> ProviderAssemblies { get; }

        public IReadOnlyList<string> SdkPluginAssetPaths { get; }

        public string NativeInventorySha256 { get; }
    }

    internal sealed class SdkLockModel
    {
        public int SchemaVersion;
        public string ResolverVersion;
        public string CatalogId;
        public string CatalogSha256;
        public string SelectionId;
        public string SelectionSha256;
        public string Target;
        public string SdkGraphSha256;
        public SdkLockNodeModel[] Nodes;
        public SdkManifestDependencyModel[] ManifestDependencies;
        public SdkCompositionEntryModel[] Composition;
    }

    internal sealed class SdkLockNodeModel
    {
        public string Id;
        public string NodeType;
        public string Capability;
        public string ProviderId;
        public string Version;
        public string[] Platforms;
        public string[] Dependencies;
        public string[] RequiredBy;
        public SdkClaimModel[] Claims;
    }

    internal sealed class SdkClaimModel
    {
        public string Kind;
        public string Id;
        public string Version;
        public string Source;
        public string Sha256;
    }

    internal sealed class SdkManifestDependencyModel
    {
        public string PackageId;
        public string Value;
        public string[] RequiredBy;
    }

    internal sealed class SdkCompositionEntryModel
    {
        public string NodeId;
        public string Capability;
        public string ProviderId;
        public string AdapterAssembly;
        public string FactoryType;
    }

    internal sealed class SdkCatalogModel
    {
        public string CatalogId;
        public string ResolverVersion;
        public string[] ManagedPackagePrefixes;
        public SdkCatalogNodeModel[] Nodes;
    }

    internal sealed class SdkCatalogNodeModel
    {
        public string Id;
        public string NodeType;
        public string Capability;
        public string ProviderId;
        public string Version;
        public SdkManifestDependencyModel ManifestDependency;
        public SdkCompositionEntryModel Composition;
    }

    internal sealed class SdkSelectionModel
    {
        public string SelectionId;
        public string Target;
        public string[] SelectedNodes;
        public IReadOnlyDictionary<string, string> ConfigurationReferences;
    }

    internal sealed class SdkManifestPlanModel
    {
        public string Action;
        public string CurrentManifestSha256;
        public string NextManifestSha256;
        public string LockSha256;
        public string SelectionId;
        public string SdkGraphSha256;
        public SdkPackagesLockObservationModel PackagesLock;
    }

    internal sealed class SdkPackagesLockObservationModel
    {
        public string State;
        public string Sha256;
        public string[] CurrentManagedPackageIds;
        public string[] ExpectedManagedPackageIds;
    }

    internal sealed class SdkProviderFingerprint
    {
        public SdkProviderFingerprint(string providerId, params string[] tokens)
        {
            ProviderId = providerId;
            Tokens = tokens;
        }

        public string ProviderId { get; }

        public string[] Tokens { get; }
    }
}
