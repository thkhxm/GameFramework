using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Presentation.Effects;
using UnityEngine;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// uGUI 面板 View 的统一生命周期。业务控制器只能经接口驱动该 View。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public class UiPanelView : MonoBehaviour, IUiPanel, IUiPanelBinding, IUiPanelTransitionBinding
    {
        [SerializeField]
        private string serializedPanelId = string.Empty;

        private UiPanelId runtimePanelId;
        private IViewTransitionService transitions;
        private CanvasGroup canvasGroup;

        public UiPanelId Id => runtimePanelId.IsValid
            ? runtimePanelId
            : new UiPanelId(serializedPanelId);

        public RectTransform Root => (RectTransform)transform;

        public bool IsCreated { get; private set; }

        protected CanvasGroup CanvasGroup => canvasGroup != null
            ? canvasGroup
            : canvasGroup = GetComponent<CanvasGroup>();

        public void Bind(UiPanelId panelId)
        {
            if (!panelId.IsValid)
            {
                throw new ArgumentException("面板标识不能为空。", nameof(panelId));
            }

            if (runtimePanelId.IsValid && runtimePanelId != panelId)
            {
                throw new InvalidOperationException(
                    $"面板已绑定为 {runtimePanelId}，不能再次绑定为 {panelId}。");
            }

            runtimePanelId = panelId;
        }

        public void BindTransitions(IViewTransitionService transitionService)
        {
            transitions = transitionService ?? throw new ArgumentNullException(nameof(transitionService));
        }

        public virtual UniTask OnCreateAsync(UiOpenContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (IsCreated)
            {
                throw new InvalidOperationException($"面板 {Id} 已执行创建生命周期。");
            }

            IsCreated = true;
            return UniTask.CompletedTask;
        }

        public virtual async UniTask OnOpenAsync(UiOpenContext context, CancellationToken token)
        {
            if (!IsCreated)
            {
                throw new InvalidOperationException($"面板 {Id} 尚未执行创建生命周期。");
            }

            gameObject.SetActive(true);
            CanvasGroup.interactable = true;
            CanvasGroup.blocksRaycasts = true;
            if (transitions != null)
            {
                await transitions.PlayOpenAsync(Root, token);
            }
        }

        public virtual UniTask OnCoverAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CanvasGroup.interactable = false;
            CanvasGroup.blocksRaycasts = false;
            return UniTask.CompletedTask;
        }

        public virtual UniTask OnRevealAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CanvasGroup.interactable = true;
            CanvasGroup.blocksRaycasts = true;
            return UniTask.CompletedTask;
        }

        public virtual async UniTask OnCloseAsync(CancellationToken token)
        {
            CanvasGroup.interactable = false;
            CanvasGroup.blocksRaycasts = false;
            if (transitions != null)
            {
                await transitions.PlayCloseAsync(Root, token);
            }

            gameObject.SetActive(false);
        }

        public virtual void ResetForCache()
        {
            CanvasGroup.alpha = 1f;
            Root.localScale = Vector3.one;
            CanvasGroup.interactable = false;
            CanvasGroup.blocksRaycasts = false;
        }

        public virtual void Release()
        {
            transitions?.Release(Root);
            IsCreated = false;
        }
    }
}
