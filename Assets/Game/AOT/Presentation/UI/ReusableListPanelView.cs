using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// 复用列表演示面板的 AOT View，只接收普通数据源，不持有热更新业务状态。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReusableListPanelView : UiPanelView
    {
        [SerializeField]
        private ReusableListView listView;

        public void Configure(ReusableListView targetListView)
        {
            listView = targetListView != null
                ? targetListView
                : throw new ArgumentNullException(nameof(targetListView));
        }

        public override UniTask OnCreateAsync(UiOpenContext context, CancellationToken token)
        {
            if (listView == null)
            {
                throw new InvalidOperationException($"面板 {Id} 缺少复用列表组件。");
            }

            return base.OnCreateAsync(context, token);
        }

        public override async UniTask OnOpenAsync(UiOpenContext context, CancellationToken token)
        {
            if (!(context.Payload is IReusableListDataSource dataSource))
            {
                throw new InvalidOperationException(
                    $"面板 {Id} 需要 IReusableListDataSource 打开数据。");
            }

            listView.SetDataSource(dataSource);
            await base.OnOpenAsync(context, token);
        }
    }
}
