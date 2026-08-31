using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TGF.Game.Presentation.Effects
{
    public enum PresentationEase
    {
        Linear = 0,
        EaseOutCubic = 1,
        EaseInCubic = 2,
        EaseInOutCubic = 3,
    }

    /// <summary>
    /// 仅服务非权威表现，不得用来推进战斗、网络或存档状态。
    /// </summary>
    public interface IPresentationTweenService : IDisposable
    {
        UniTask TweenFloatAsync(
            object owner,
            float from,
            float to,
            float durationSeconds,
            PresentationEase ease,
            Action<float> apply,
            CancellationToken token);

        void Cancel(object owner);

        void Release(object owner);
    }

    public interface IViewTransitionService
    {
        UniTask PlayOpenAsync(RectTransform root, CancellationToken token);

        UniTask PlayCloseAsync(RectTransform root, CancellationToken token);

        void Cancel(RectTransform root);

        void Release(RectTransform root);
    }

    /// <summary>
    /// 商业 Tween 适配器的授权与实机验证门禁。
    /// </summary>
    public static class CommercialTweenAdapterGate
    {
        public const string RequiredCoreVersion = "1.3.030";
        public const string RequiredProVersion = "1.0.430";
        public const string CompileSymbol = "TGF_DOTWEEN_LICENSED_VALIDATED";

        public static bool IsAvailable =>
            PresentationTweenServiceFactory.TryGetLicensedProvider(
                out _,
                out string coreVersion,
                out string proVersion)
            && string.Equals(coreVersion, RequiredCoreVersion, StringComparison.Ordinal)
            && string.Equals(proVersion, RequiredProVersion, StringComparison.Ordinal);

        public static string BlockReason => IsAvailable
            ? string.Empty
            : "项目未生成经授权且通过版本门禁的 DOTween AOT 实现，因此只启用内置表现动画实现。";
    }

    /// <summary>
    /// 公开仓库默认创建内置实现；合法本机供给会在同一 AOT 程序集补全 partial hook。
    /// </summary>
    public static partial class PresentationTweenServiceFactory
    {
        public const string BuiltInProviderId = "tgf.builtin";

        public static IPresentationTweenService Create()
        {
            var metadata = new LicensedProviderMetadata();
            ResolveLicensedProvider(ref metadata);
            IPresentationTweenService service = null;
            CreateLicensed(ref service);

            bool hasMetadata = metadata.IsSpecified;
            if (!hasMetadata && service == null)
            {
                return new BuiltInPresentationTweenService();
            }

            if (!hasMetadata || service == null)
            {
                service?.Dispose();
                throw new InvalidOperationException("DOTween AOT 实现与供应者元数据不完整。");
            }

            ValidateLicensedMetadata(metadata);
            return service;
        }

        public static bool TryGetLicensedProvider(
            out string providerId,
            out string coreVersion,
            out string proVersion)
        {
            var metadata = new LicensedProviderMetadata();
            ResolveLicensedProvider(ref metadata);
            if (!metadata.IsSpecified)
            {
                providerId = string.Empty;
                coreVersion = string.Empty;
                proVersion = string.Empty;
                return false;
            }

            ValidateLicensedMetadata(metadata);
            providerId = metadata.ProviderId;
            coreVersion = metadata.CoreVersion;
            proVersion = metadata.ProVersion;
            return true;
        }

        static partial void CreateLicensed(ref IPresentationTweenService service);

        static partial void ResolveLicensedProvider(ref LicensedProviderMetadata metadata);

        private static void ValidateLicensedMetadata(LicensedProviderMetadata metadata)
        {
            if (string.IsNullOrWhiteSpace(metadata.ProviderId)
                || !string.Equals(
                    metadata.CoreVersion,
                    CommercialTweenAdapterGate.RequiredCoreVersion,
                    StringComparison.Ordinal)
                || !string.Equals(
                    metadata.ProVersion,
                    CommercialTweenAdapterGate.RequiredProVersion,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"DOTween AOT 供应者元数据无效：provider={metadata.ProviderId ?? "<null>"}，" +
                    $"core={metadata.CoreVersion ?? "<null>"}，pro={metadata.ProVersion ?? "<null>"}。");
            }
        }

        private struct LicensedProviderMetadata
        {
            public string ProviderId;
            public string CoreVersion;
            public string ProVersion;

            public bool IsSpecified => ProviderId != null
                                       || CoreVersion != null
                                       || ProVersion != null;
        }
    }
}
