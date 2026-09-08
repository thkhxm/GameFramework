using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Foundation
{
    /// <summary>
    /// AOT 与热更新业务唯一共享的固定入口契约。
    /// </summary>
    public interface IHotUpdateEntry
    {
        UniTask InitializeAsync(IGameContext context, CancellationToken token);

        UniTask EnterGameAsync(CancellationToken token);

        void Tick(float deltaTime);

        void LateTick(float deltaTime);

        UniTask ShutdownAsync(CancellationToken token);
    }

    /// <summary>
    /// AOT 表现层向热更新业务公开的稳定门面。该门面只传递受控意图和普通 DTO，
    /// 不暴露 Unity 对象、场景查找能力或表现层具体实现。
    /// </summary>
    public interface IHotUpdatePresentationFacade : IDisposable
    {
        bool IsReady { get; }

        IHotUpdateUiFacade Ui { get; }

        IHotUpdateInputFacade Input { get; }

        IHotUpdateCameraFacade Camera { get; }

        IHotUpdateAnimationFacade Animation { get; }
    }

    /// <summary>
    /// 可跨 AOT 与热更新程序集传递的列表项，不依赖 UI 组件。
    /// </summary>
    public readonly struct HotUpdateListItemData
    {
        public HotUpdateListItemData(string primaryText, string secondaryText)
        {
            PrimaryText = primaryText ?? string.Empty;
            SecondaryText = secondaryText ?? string.Empty;
        }

        public string PrimaryText { get; }

        public string SecondaryText { get; }
    }

    /// <summary>
    /// AOT UI 门面只透传该标记对象，不解析任何业务类型。
    /// </summary>
    public interface IHotUpdateUiPayload
    {
    }

    /// <summary>
    /// 热更新侧的只读列表数据边界，由 AOT 表现层适配为实际复用列表。
    /// </summary>
    public interface IHotUpdateListDataSource : IHotUpdateUiPayload
    {
        int Count { get; }

        HotUpdateListItemData GetItem(int index);
    }

    public interface IHotUpdateUiFacade
    {
        bool IsReady { get; }

        UniTask OpenAsync(
            string panelId,
            IHotUpdateUiPayload payload,
            CancellationToken token);

        UniTask<bool> CloseAsync(string panelId, CancellationToken token);

        UniTask<bool> BackAsync(CancellationToken token);
    }

    public interface IHotUpdateInputFacade
    {
        bool IsReady { get; }

        event Action CancelIssued;

        void SetGameplayMode();
    }

    public interface IHotUpdateCameraFacade
    {
        bool IsReady { get; }

        void SetPriority(string rigId, int priority);

        void SetBoundary(string rigId, string boundaryId);
    }

    public interface IHotUpdateAnimationFacade
    {
        bool IsReady { get; }

        void Acquire(string actorId, bool resetAnimator);

        void Recycle(string actorId);
    }

    /// <summary>
    /// 由热更新入口实现的可选稳定扩展。AOT 只依赖此接口，绝不引用热更新具体类型。
    /// </summary>
    public interface IHotUpdatePresentationBinder
    {
        bool IsPresentationBound { get; }

        UniTask BindPresentationAsync(
            IHotUpdatePresentationFacade presentation,
            CancellationToken token);
    }

    /// <summary>
    /// 热更新侧实际解析 Luban 配置后返回的只读摘要，AOT 不接触热更新具体配置类型。
    /// </summary>
    public readonly struct HotUpdateConfigCatalogSnapshot
    {
        public HotUpdateConfigCatalogSnapshot(
            string dataVersion,
            int itemCount,
            int starterItemId,
            int starterItemCount)
        {
            DataVersion = dataVersion ?? string.Empty;
            ItemCount = itemCount;
            StarterItemId = starterItemId;
            StarterItemCount = starterItemCount;
        }

        public string DataVersion { get; }

        public int ItemCount { get; }

        public int StarterItemId { get; }

        public int StarterItemCount { get; }
    }

    /// <summary>
    /// 供 AOT 验收边界请求热更新程序集重新读取当前已发布 ConfigPackage 的稳定接口。
    /// </summary>
    public interface IHotUpdateConfigRefreshProbe
    {
        UniTask<HotUpdateConfigCatalogSnapshot> ReadCurrentConfigCatalogAsync(
            CancellationToken token);
    }

    /// <summary>
    /// 集中保存 AOT 反射装载热更新入口所需的全部固定标识。
    /// </summary>
    public static class HotUpdateEntryDescriptor
    {
        public const string AssemblyName = "TGF.Game.HotUpdate.Entry";
        public const string TypeName = "TGF.Game.HotUpdate.Entry.FrameworkHotUpdateEntry";
        public const string CodePackageDescriptorAddress = "code:manifest/code-package";
        public const string DemoProbeMethodName = "GetCodeBehaviorVersion";

        public static AssetId CodePackageDescriptorAssetId =>
            new AssetId(CodePackageDescriptorAddress);
    }
}
