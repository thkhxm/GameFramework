using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Animation;
using TGF.Game.Presentation.Camera;
using TGF.Game.Presentation.Input;
using TGF.Game.Presentation.UI;

namespace TGF.Game.Presentation.Runtime
{
    /// <summary>
    /// 把表现层具体服务收敛为热更新可长期兼容的门面；热更新只能提交意图，
    /// 无法取得 Unity 对象、场景对象或服务定位入口。
    /// </summary>
    internal sealed class PresentationHotUpdateFacade : IHotUpdatePresentationFacade
    {
        private readonly UiFacade ui;
        private readonly InputFacade input;
        private readonly CameraFacade camera;
        private readonly AnimationFacade animation;
        private bool disposed;

        public PresentationHotUpdateFacade(
            IUIService uiService,
            IInputCommandSource inputSource,
            ICameraService cameraService,
            ICharacterAnimationService animationService)
        {
            ui = new UiFacade(uiService ?? throw new ArgumentNullException(nameof(uiService)));
            input = new InputFacade(inputSource ?? throw new ArgumentNullException(nameof(inputSource)));
            camera = new CameraFacade(cameraService ?? throw new ArgumentNullException(nameof(cameraService)));
            animation = new AnimationFacade(
                animationService ?? throw new ArgumentNullException(nameof(animationService)));
        }

        public bool IsReady => !disposed
                               && ui.IsReady
                               && input.IsReady
                               && camera.IsReady
                               && animation.IsReady;

        public IHotUpdateUiFacade Ui => ui;

        public IHotUpdateInputFacade Input => input;

        public IHotUpdateCameraFacade Camera => camera;

        public IHotUpdateAnimationFacade Animation => animation;

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            input.Dispose();
        }

        private sealed class UiFacade : IHotUpdateUiFacade
        {
            private readonly IUIService service;

            public UiFacade(IUIService service)
            {
                this.service = service;
            }

            public bool IsReady => service != null;

            public async UniTask OpenAsync(
                string panelId,
                IHotUpdateUiPayload payload,
                CancellationToken token)
            {
                if (string.IsNullOrWhiteSpace(panelId))
                {
                    throw new ArgumentException("面板标识不能为空。", nameof(panelId));
                }

                if (payload == null)
                {
                    throw new ArgumentNullException(nameof(payload));
                }

                object runtimePayload = payload is IHotUpdateListDataSource dataSource
                    ? new ReusableListDataSourceAdapter(dataSource)
                    : payload;

                await service.OpenAsync(
                    new UiOpenContext(
                        new UiPanelId(panelId),
                        payload: runtimePayload),
                    token);
            }

            public UniTask<bool> CloseAsync(string panelId, CancellationToken token)
            {
                if (string.IsNullOrWhiteSpace(panelId))
                {
                    throw new ArgumentException("面板标识不能为空。", nameof(panelId));
                }

                return service.CloseAsync(new UiPanelId(panelId), token);
            }

            public UniTask<bool> BackAsync(CancellationToken token)
            {
                return service.BackAsync(token);
            }
        }

        private sealed class InputFacade : IHotUpdateInputFacade, IDisposable
        {
            private readonly IInputCommandSource source;
            private bool disposed;

            public InputFacade(IInputCommandSource source)
            {
                this.source = source;
                source.MenuIssued += OnMenuIssued;
            }

            public bool IsReady => !disposed && source != null;

            public event Action CancelIssued;

            public void SetGameplayMode()
            {
                ThrowIfDisposed();
                source.SetMode(InputMapMode.Gameplay);
            }

            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                source.MenuIssued -= OnMenuIssued;
                CancelIssued = null;
            }

            private void OnMenuIssued(MenuCommand command)
            {
                if (!disposed && command.Type == MenuCommandType.Cancel)
                {
                    CancelIssued?.Invoke();
                }
            }

            private void ThrowIfDisposed()
            {
                if (disposed)
                {
                    throw new ObjectDisposedException(nameof(InputFacade));
                }
            }
        }

        private sealed class CameraFacade : IHotUpdateCameraFacade
        {
            private readonly ICameraService service;

            public CameraFacade(ICameraService service)
            {
                this.service = service;
            }

            public bool IsReady => service != null;

            public void SetPriority(string rigId, int priority)
            {
                service.SetPriority(RequireRigId(rigId), priority);
            }

            public void SetBoundary(string rigId, string boundaryId)
            {
                if (string.IsNullOrWhiteSpace(boundaryId))
                {
                    throw new ArgumentException("镜头边界标识不能为空。", nameof(boundaryId));
                }

                service.SetBoundary(
                    RequireRigId(rigId),
                    new CameraBoundaryId(boundaryId));
            }

            private static CameraRigId RequireRigId(string rigId)
            {
                if (string.IsNullOrWhiteSpace(rigId))
                {
                    throw new ArgumentException("镜头 Rig 标识不能为空。", nameof(rigId));
                }

                return new CameraRigId(rigId);
            }
        }

        private sealed class AnimationFacade : IHotUpdateAnimationFacade
        {
            private readonly ICharacterAnimationService service;

            public AnimationFacade(ICharacterAnimationService service)
            {
                this.service = service;
            }

            public bool IsReady => service != null;

            public void Acquire(string actorId, bool resetAnimator)
            {
                service.Acquire(CreateActorId(actorId), resetAnimator);
            }

            public void Recycle(string actorId)
            {
                service.Recycle(CreateActorId(actorId));
            }

            private static AnimationActorId CreateActorId(string actorId)
            {
                if (string.IsNullOrWhiteSpace(actorId))
                {
                    throw new ArgumentException("动画角色标识不能为空。", nameof(actorId));
                }

                return new AnimationActorId(actorId);
            }
        }

        private sealed class ReusableListDataSourceAdapter : IReusableListDataSource
        {
            private readonly IHotUpdateListDataSource source;

            public ReusableListDataSourceAdapter(IHotUpdateListDataSource source)
            {
                this.source = source;
            }

            public int Count => source.Count;

            public ReusableListItemData GetItem(int index)
            {
                HotUpdateListItemData item = source.GetItem(index);
                return new ReusableListItemData(item.PrimaryText, item.SecondaryText);
            }
        }
    }
}
