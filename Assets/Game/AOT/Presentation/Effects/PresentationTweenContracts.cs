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

        public static bool IsAvailable => false;

        public static string BlockReason =>
            "项目未包含经授权且完成目标平台验证的 DOTween Core/Pro，因此只启用内置表现动画实现。";
    }
}
