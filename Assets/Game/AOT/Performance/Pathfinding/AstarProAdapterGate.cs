using TGF.Game.Performance.Contracts;

namespace TGF.Game.Performance.Pathfinding
{
    /// <summary>
    /// A* Pathfinding Project Pro 商业资产门禁。
    /// 当前仓库没有合法授权资产，因此仅报告不可用，不加载类型也不使用反射探测。
    /// </summary>
    public sealed class AstarProAdapterGate : ICommercialPathfindingAdapter
    {
        public const string ProviderId = "AstarPathfindingProjectPro";
        public const string RequiredVersion = "5.4.6";

        public PathfindingProviderAvailability Availability =>
            new PathfindingProviderAvailability(
                ProviderId,
                RequiredVersion,
                false,
                "仓库未包含已授权的 A* Pathfinding Project Pro 5.4.6 资产；使用内置 Grid A* 与 FlowField。");
    }
}
