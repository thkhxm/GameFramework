using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Presentation.Input;
using TGF.Game.Presentation.UI;

namespace TGF.Game.HotUpdate.UI.Demo
{
    /// <summary>
    /// 热更新 Presenter 只接收普通菜单命令，不读取任何设备 API。
    /// </summary>
    public sealed class DemoPanelPresenter : IDisposable
    {
        public static readonly UiPanelId PanelId = new UiPanelId("ui.stage4.demo");

        private readonly IUIService ui;
        private readonly IInputCommandSource input;
        private readonly Action<Exception> errorSink;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private bool disposed;

        public DemoPanelPresenter(
            IUIService ui,
            IInputCommandSource input,
            Action<Exception> errorSink)
        {
            this.ui = ui ?? throw new ArgumentNullException(nameof(ui));
            this.input = input ?? throw new ArgumentNullException(nameof(input));
            this.errorSink = errorSink ?? throw new ArgumentNullException(nameof(errorSink));
            input.MenuIssued += OnMenuIssued;
        }

        public UniTask<IUiPanel> OpenAsync(IReusableListDataSource dataSource, CancellationToken token)
        {
            ThrowIfDisposed();
            if (dataSource == null)
            {
                throw new ArgumentNullException(nameof(dataSource));
            }

            return ui.OpenAsync(new UiOpenContext(PanelId, payload: dataSource), token);
        }

        public UniTask<bool> CloseAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            return ui.CloseAsync(PanelId, token);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            input.MenuIssued -= OnMenuIssued;
            lifetime.Cancel();
            lifetime.Dispose();
        }

        private void OnMenuIssued(MenuCommand command)
        {
            if (command.Type != MenuCommandType.Cancel || disposed)
            {
                return;
            }

            ui.BackAsync(lifetime.Token).Forget(exception =>
            {
                if (!(exception is OperationCanceledException))
                {
                    errorSink(exception);
                }
            });
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(DemoPanelPresenter));
            }
        }
    }
}
