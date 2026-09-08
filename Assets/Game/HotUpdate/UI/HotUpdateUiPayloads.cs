using TGF.Game.Foundation;

namespace TGF.Game.HotUpdate.UI
{
    /// <summary>
    /// 为不需要业务数据的 HotUpdate 面板提供可复用的空 payload，同时保证 UI 热更新程序集独立存在。
    /// </summary>
    public sealed class EmptyHotUpdateUiPayload : IHotUpdateUiPayload
    {
        public static readonly EmptyHotUpdateUiPayload Instance =
            new EmptyHotUpdateUiPayload();

        private EmptyHotUpdateUiPayload()
        {
        }
    }
}
