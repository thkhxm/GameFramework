using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 保存同一次清单校验取得的字节，供启动流程直接装载。
    /// </summary>
    public sealed class VerifiedCodePackage
    {
        private VerifiedCodePackage(CodePackageDescriptor descriptor, Dictionary<string, byte[]> files)
        {
            Descriptor = descriptor;
            Files = files;
        }

        public CodePackageDescriptor Descriptor { get; }

        public IReadOnlyDictionary<string, byte[]> Files { get; }

        public static UniTask<VerifiedCodePackage> LoadAsync(IResourceService resources, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var yoo = resources as YooAssetResourceService;
            var prepared = yoo?.TakeStartupCodePackage();
            if (prepared != null)
            {
                return UniTask.FromResult(prepared);
            }

            return ReadAsync(
                resources.LoadAssetAsync<TextAsset>,
                yoo?.GetActivePackageVersion(ResourcePackageId.Code),
                token);
        }

        internal static async UniTask<VerifiedCodePackage> ReadAsync(
            Func<AssetId, CancellationToken, UniTask<AssetLease<TextAsset>>> loadAsset,
            string activeVersion,
            CancellationToken token)
        {
            var descriptor = await LoadDescriptorAsync(loadAsset, token);
            ValidateVersionCompatibility(descriptor, activeVersion);
            var files = await LoadAndVerifyFilesAsync(loadAsset, descriptor, token);
            return new VerifiedCodePackage(descriptor, files);
        }

        private static async UniTask<CodePackageDescriptor> LoadDescriptorAsync(
            Func<AssetId, CancellationToken, UniTask<AssetLease<TextAsset>>> loadAsset,
            CancellationToken token)
        {
            using (var lease = await loadAsset(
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

        private static async UniTask<Dictionary<string, byte[]>> LoadAndVerifyFilesAsync(
            Func<AssetId, CancellationToken, UniTask<AssetLease<TextAsset>>> loadAsset,
            CodePackageDescriptor descriptor,
            CancellationToken token)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (var index = 0; index < descriptor.files.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var file = descriptor.files[index];
                var id = new AssetId($"code:{file.address}");
                using (var lease = await loadAsset(id, token))
                {
                    result.Add(file.address, lease.Asset.bytes);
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

        private static void ValidateVersionCompatibility(
            CodePackageDescriptor descriptor,
            string activeVersion)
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
    }
}
