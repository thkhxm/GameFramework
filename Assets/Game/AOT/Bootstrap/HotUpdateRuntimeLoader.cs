using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using HybridCLR;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;

namespace TGF.Game.Bootstrap
{
    public interface IHotUpdateRuntime
    {
        bool IsInitialized { get; }

        string LoadedCodeVersion { get; }

        IHotUpdateEntry Entry { get; }

        UniTask InitializeAsync(IGameContext context, CancellationToken token);

        void Tick(float deltaTime);

        void LateTick(float deltaTime);

        UniTask ShutdownAsync(CancellationToken token);
    }

    public interface IHybridClrRuntimeAdapter
    {
        void LoadAotMetadata(string address, byte[] bytes);

        Assembly LoadAssembly(string assemblyName, byte[] dllBytes, byte[] pdbBytes);
    }

    /// <summary>
    /// 先校验全部代码包内容，再加载 AOT 补充元数据，最后按依赖拓扑装载热更新程序集。
    /// </summary>
    public sealed class HotUpdateRuntimeLoader : IHotUpdateRuntime
    {
        private readonly IResourceService resources;
        private readonly ILogService log;
        private readonly IHybridClrRuntimeAdapter runtime;
        private readonly IBuildIdentityProvider identityProvider;
        private readonly Func<Type, IHotUpdateEntry> entryFactory;

        public HotUpdateRuntimeLoader(
            IResourceService resources,
            ILogService log,
            IHybridClrRuntimeAdapter runtime = null,
            IBuildIdentityProvider identityProvider = null,
            Func<Type, IHotUpdateEntry> entryFactory = null)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.runtime = runtime ?? new HybridClrRuntimeAdapter();
            this.identityProvider = identityProvider;
            this.entryFactory = entryFactory
                ?? (entryType => (IHotUpdateEntry)Activator.CreateInstance(entryType));
        }

        public bool IsInitialized { get; private set; }

        public string LoadedCodeVersion { get; private set; } = string.Empty;

        public IHotUpdateEntry Entry { get; private set; }

        public async UniTask InitializeAsync(IGameContext context, CancellationToken token)
        {
            try
            {
                await InitializeCoreAsync(context, token);
            }
            catch (OperationCanceledException)
            {
                log.Warning("HotUpdate", "LoadCancelled", "热更新代码包加载被调用方取消。");
                throw;
            }
            catch (Exception exception)
            {
                log.Error(exception, "HotUpdate", "LoadFailed");
                throw;
            }
        }

        private async UniTask InitializeCoreAsync(IGameContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (IsInitialized)
            {
                throw new InvalidOperationException("HybridCLR 热更新运行时已初始化。");
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            CodePackageDescriptor descriptor;
            Dictionary<string, byte[]> files;
            try
            {
                descriptor = await LoadDescriptorAsync(token);
                ValidateVersionCompatibility(descriptor);
                files = await LoadAndVerifyFilesAsync(descriptor, token);
            }
            catch (FrameworkOperationException) when (CanRollbackCodePackage())
            {
                var yooAssetResources = (YooAssetResourceService)resources;
                await yooAssetResources.RollbackAsync(ResourcePackageId.Code, token);
                log.Warning(
                    "HotUpdate",
                    "CodePackageRollbackSucceeded",
                    "[STAGE3_CODE_HASH_ROLLBACK] 当前代码包校验失败，已切换上一稳定 CodePackage 并重新校验。");
                descriptor = await LoadDescriptorAsync(token);
                ValidateVersionCompatibility(descriptor);
                files = await LoadAndVerifyFilesAsync(descriptor, token);
            }

            for (var index = 0; index < descriptor.metadataAddresses.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var address = descriptor.metadataAddresses[index];
                runtime.LoadAotMetadata(address, files[address]);
            }

            var orderedAssemblies = CodePackageValidator.TopologicalSort(descriptor.assemblies);
            var loaded = new Dictionary<string, Assembly>(StringComparer.Ordinal);
            for (var index = 0; index < orderedAssemblies.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var assembly = orderedAssemblies[index];
                files.TryGetValue(assembly.pdbAddress ?? string.Empty, out var pdbBytes);
                loaded.Add(
                    assembly.assemblyName,
                    runtime.LoadAssembly(
                        assembly.assemblyName,
                        files[assembly.dllAddress],
                        pdbBytes));
            }

            if (!loaded.TryGetValue(descriptor.entryAssembly, out var entryAssembly))
            {
                throw CreateFailure("代码包未装载固定入口程序集。");
            }

            var entryType = entryAssembly.GetType(descriptor.entryType, false, false);
            if (entryType == null || !typeof(IHotUpdateEntry).IsAssignableFrom(entryType))
            {
                throw CreateFailure($"固定入口类型无效：{descriptor.entryType}。");
            }

            Entry = entryFactory(entryType)
                ?? throw CreateFailure("固定入口工厂返回了空实例。");
            try
            {
                await Entry.InitializeAsync(context, token);
                await Entry.EnterGameAsync(token);
                LoadedCodeVersion = descriptor.codeVersion;
                identityProvider?.UpdateVersions(codeVersion: LoadedCodeVersion);
                IsInitialized = true;
                log.Information(
                    "HotUpdate",
                    "Load",
                    $"[STAGE3_HYBRIDCLR_LOAD_OK] 已加载代码版本 {LoadedCodeVersion}，且 AOT 元数据先于热更新程序集完成装载。");
            }
            catch (Exception startupException)
            {
                Exception cleanupFailure = null;
                try
                {
                    if (Entry != null)
                    {
                        await Entry.ShutdownAsync(CancellationToken.None);
                    }
                }
                catch (Exception exception)
                {
                    cleanupFailure = exception;
                }
                finally
                {
                    Entry = null;
                    LoadedCodeVersion = string.Empty;
                    IsInitialized = false;
                }

                if (cleanupFailure != null)
                {
                    throw CreateFailure(
                        "热更新入口启动失败，且入口回滚清理同时失败。",
                        new AggregateException(startupException, cleanupFailure));
                }

                throw;
            }
        }

        public void Tick(float deltaTime)
        {
            if (IsInitialized)
            {
                Entry.Tick(deltaTime);
            }
        }

        public void LateTick(float deltaTime)
        {
            if (IsInitialized)
            {
                Entry.LateTick(deltaTime);
            }
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            try
            {
                if (Entry != null)
                {
                    IHotUpdateEntry entry = Entry;
                    try
                    {
                        await entry.ShutdownAsync(token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        // 入口清理不能因调用方取消而遗留；无取消令牌的第二次调用必须先完成清理。
                        await entry.ShutdownAsync(CancellationToken.None);
                        throw;
                    }
                }
            }
            finally
            {
                Entry = null;
                LoadedCodeVersion = string.Empty;
                IsInitialized = false;
            }
        }

        private async UniTask<CodePackageDescriptor> LoadDescriptorAsync(CancellationToken token)
        {
            using (var lease = await resources.LoadAssetAsync<TextAsset>(
                       HotUpdateEntryDescriptor.CodePackageDescriptorAssetId,
                       token))
            {
                try
                {
                    return CodePackageDescriptorSerializer.Deserialize(lease.Asset.text);
                }
                catch (Exception exception) when (!(exception is OperationCanceledException))
                {
                    throw CreateFailure("代码包版本描述校验失败。", exception);
                }
            }
        }

        private async UniTask<Dictionary<string, byte[]>> LoadAndVerifyFilesAsync(
            CodePackageDescriptor descriptor,
            CancellationToken token)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (var index = 0; index < descriptor.files.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var file = descriptor.files[index];
                var id = new AssetId($"code:{file.address}");
                using (var lease = await resources.LoadAssetAsync<TextAsset>(id, token))
                {
                    result.Add(file.address, (byte[])lease.Asset.bytes.Clone());
                }
            }

            try
            {
                CodePackageValidator.ValidateContent(descriptor, result);
                return result;
            }
            catch (Exception exception)
            {
                throw CreateFailure("代码包文件 SHA-256 校验失败。", exception);
            }
        }

        private bool CanRollbackCodePackage()
        {
            if (!(resources is YooAssetResourceService yooAssetResources))
            {
                return false;
            }

            if (!yooAssetResources.SupportsVersionSwitching)
            {
                return false;
            }

            var versions = yooAssetResources.VersionLedger.Get(ResourcePackageId.Code);
            return !string.IsNullOrWhiteSpace(versions.previousStableVersion);
        }

        private void ValidateVersionCompatibility(CodePackageDescriptor descriptor)
        {
            if (!string.Equals(descriptor.appVersion, Application.version, StringComparison.Ordinal))
            {
                throw CreateFailure(
                    $"代码包应用版本 {descriptor.appVersion} 与 Player {Application.version} 不一致。");
            }

            if (!string.Equals(
                    descriptor.unityVersion,
                    Application.unityVersion,
                    StringComparison.Ordinal))
            {
                throw CreateFailure(
                    $"代码包 Unity 版本 {descriptor.unityVersion} 与运行时 {Application.unityVersion} 不一致。");
            }

            if (!Application.isEditor)
            {
                var expectedTarget = GetRuntimeCodePackageTarget();
                if (!string.Equals(descriptor.target, expectedTarget, StringComparison.Ordinal))
                {
                    throw CreateFailure(
                        $"代码包目标 {descriptor.target} 与运行平台 {expectedTarget} 不一致。");
                }
            }

            if (!(resources is YooAssetResourceService yooAssetResources))
            {
                return;
            }

            var activeVersion = yooAssetResources.VersionLedger
                .Get(ResourcePackageId.Code)
                .currentVersion;
            if (!string.IsNullOrWhiteSpace(activeVersion)
                && !string.Equals(activeVersion, descriptor.codeVersion, StringComparison.Ordinal))
            {
                throw CreateFailure(
                    $"代码描述版本 {descriptor.codeVersion} 与 CodePackage 清单版本 {activeVersion} 不一致。");
            }
        }

        private static string GetRuntimeCodePackageTarget()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer:
                    return "StandaloneWindows64";
                case RuntimePlatform.Android:
                    return "Android";
                case RuntimePlatform.IPhonePlayer:
                    return "iOS";
                case RuntimePlatform.WebGLPlayer:
                    return "WebGL";
                default:
                    throw CreateFailure($"运行平台 {Application.platform} 不支持代码包。");
            }
        }

        private static FrameworkOperationException CreateFailure(
            string message,
            Exception inner = null)
        {
            var failure = new FrameworkFailure(
                FrameworkErrorCategory.Resource,
                FrameworkErrorCode.OperationFailed,
                message);
            return inner == null
                ? new FrameworkOperationException("HotUpdate.Load", failure)
                : new FrameworkOperationException("HotUpdate.Load", failure, inner);
        }

        private sealed class HybridClrRuntimeAdapter : IHybridClrRuntimeAdapter
        {
            public void LoadAotMetadata(string address, byte[] bytes)
            {
                var result = RuntimeApi.LoadMetadataForAOTAssembly(
                    bytes,
                    HomologousImageMode.SuperSet);
                if (result != LoadImageErrorCode.OK
                    && result != LoadImageErrorCode.HOMOLOGOUS_ASSEMBLY_HAS_LOADED)
                {
                    throw new InvalidDataException(
                        $"AOT 补充元数据加载失败：{address}，错误码：{result}。");
                }
            }

            public Assembly LoadAssembly(
                string assemblyName,
                byte[] dllBytes,
                byte[] pdbBytes)
            {
                var assembly = pdbBytes == null || pdbBytes.Length == 0
                    ? Assembly.Load(dllBytes)
                    : Assembly.Load(dllBytes, pdbBytes);
                if (!string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"实际程序集名称 {assembly.GetName().Name} 与描述 {assemblyName} 不一致。");
                }

                return assembly;
            }
        }
    }
}
