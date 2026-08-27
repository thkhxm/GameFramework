using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Performance.Contracts
{
    /// <summary>
    /// 不依赖 Unity 类型的网格坐标。
    /// </summary>
    public readonly struct GridPoint : IEquatable<GridPoint>
    {
        public GridPoint(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X { get; }

        public int Y { get; }

        public bool Equals(GridPoint other) => X == other.X && Y == other.Y;

        public override bool Equals(object obj) => obj is GridPoint other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (X * 397) ^ Y;
            }
        }

        public override string ToString() => $"({X}, {Y})";

        public static bool operator ==(GridPoint left, GridPoint right) => left.Equals(right);

        public static bool operator !=(GridPoint left, GridPoint right) => !left.Equals(right);
    }

    /// <summary>
    /// 只读网格数据。代价为零表示不可通行，其他值表示进入单元格的相对代价。
    /// </summary>
    public sealed class GridMapData
    {
        private readonly byte[] traversalCosts;

        public GridMapData(int width, int height, byte[] traversalCosts)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "网格宽度必须大于零。");
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "网格高度必须大于零。");
            }

            int cellCount;
            try
            {
                cellCount = checked(width * height);
            }
            catch (OverflowException exception)
            {
                throw new ArgumentException("网格尺寸超出支持范围。", nameof(width), exception);
            }

            if (traversalCosts == null)
            {
                throw new ArgumentNullException(nameof(traversalCosts));
            }

            if (traversalCosts.Length != cellCount)
            {
                throw new ArgumentException(
                    $"网格代价数量应为 {cellCount}，实际为 {traversalCosts.Length}。",
                    nameof(traversalCosts));
            }

            Width = width;
            Height = height;
            this.traversalCosts = (byte[])traversalCosts.Clone();
        }

        public int Width { get; }

        public int Height { get; }

        public int CellCount => traversalCosts.Length;

        public bool Contains(GridPoint point) =>
            point.X >= 0 && point.X < Width && point.Y >= 0 && point.Y < Height;

        public byte GetTraversalCost(GridPoint point)
        {
            if (!Contains(point))
            {
                throw new ArgumentOutOfRangeException(nameof(point), $"网格坐标越界：{point}。");
            }

            return traversalCosts[(point.Y * Width) + point.X];
        }

        public byte[] CopyTraversalCosts() => (byte[])traversalCosts.Clone();
    }

    public enum PathResultStatus
    {
        Success = 0,
        NoPath = 1,
    }

    /// <summary>
    /// 普通托管 DTO 形式的寻路请求。
    /// </summary>
    public sealed class PathRequest
    {
        public PathRequest(GridMapData map, GridPoint start, GridPoint target, bool allowDiagonal = false)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            Start = start;
            Target = target;
            AllowDiagonal = allowDiagonal;
        }

        public GridMapData Map { get; }

        public GridPoint Start { get; }

        public GridPoint Target { get; }

        public bool AllowDiagonal { get; }
    }

    /// <summary>
    /// 不可变寻路结果，路径同时包含起点和终点。
    /// </summary>
    public sealed class PathResult
    {
        private readonly GridPoint[] points;

        public PathResult(PathResultStatus status, GridPoint[] points, int totalCost, int visitedNodeCount)
        {
            if (totalCost < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(totalCost));
            }

            if (visitedNodeCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(visitedNodeCount));
            }

            Status = status;
            this.points = points == null ? Array.Empty<GridPoint>() : (GridPoint[])points.Clone();
            TotalCost = totalCost;
            VisitedNodeCount = visitedNodeCount;
        }

        public PathResultStatus Status { get; }

        public int Count => points.Length;

        public GridPoint this[int index] => points[index];

        public int TotalCost { get; }

        public int VisitedNodeCount { get; }

        public GridPoint[] CopyPoints() => (GridPoint[])points.Clone();
    }

    /// <summary>
    /// 流场句柄只包含服务生成的托管标识，不暴露底层存储。
    /// </summary>
    public readonly struct FlowFieldHandle : IEquatable<FlowFieldHandle>
    {
        public FlowFieldHandle(long value)
        {
            Value = value;
        }

        public long Value { get; }

        public bool IsValid => Value > 0;

        public bool Equals(FlowFieldHandle other) => Value == other.Value;

        public override bool Equals(object obj) => obj is FlowFieldHandle other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public static bool operator ==(FlowFieldHandle left, FlowFieldHandle right) => left.Equals(right);

        public static bool operator !=(FlowFieldHandle left, FlowFieldHandle right) => !left.Equals(right);
    }

    public sealed class FlowFieldRequest
    {
        public FlowFieldRequest(GridMapData map, GridPoint target, bool allowDiagonal = false)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            Target = target;
            AllowDiagonal = allowDiagonal;
        }

        public GridMapData Map { get; }

        public GridPoint Target { get; }

        public bool AllowDiagonal { get; }
    }

    /// <summary>
    /// 单个网格位置的流场采样结果。
    /// </summary>
    public readonly struct FlowFieldSample
    {
        public FlowFieldSample(bool isReachable, int directionX, int directionY, int remainingCost)
        {
            IsReachable = isReachable;
            DirectionX = directionX;
            DirectionY = directionY;
            RemainingCost = remainingCost;
        }

        public bool IsReachable { get; }

        public int DirectionX { get; }

        public int DirectionY { get; }

        public int RemainingCost { get; }
    }

    /// <summary>
    /// 大量单位共享目标时使用的寻路门面。
    /// </summary>
    public interface IPathfindingService : IDisposable
    {
        int ActiveFlowFieldCount { get; }

        UniTask<PathResult> FindPathAsync(PathRequest request, CancellationToken token);

        UniTask<FlowFieldHandle> CreateFlowFieldAsync(FlowFieldRequest request, CancellationToken token);

        bool TrySampleFlowField(FlowFieldHandle handle, GridPoint point, out FlowFieldSample sample);

        bool Release(FlowFieldHandle handle);
    }

    public readonly struct SpatialQueryPoint
    {
        public SpatialQueryPoint(int entityId, float x, float y)
        {
            EntityId = entityId;
            X = x;
            Y = y;
        }

        public int EntityId { get; }

        public float X { get; }

        public float Y { get; }
    }

    /// <summary>
    /// 批量圆形范围候选查询请求。
    /// </summary>
    public sealed class SpatialQueryRequest
    {
        private readonly SpatialQueryPoint[] points;

        public SpatialQueryRequest(
            SpatialQueryPoint[] points,
            float centerX,
            float centerY,
            float radius,
            int maximumResultCount)
        {
            if (points == null)
            {
                throw new ArgumentNullException(nameof(points));
            }

            if (float.IsNaN(centerX) || float.IsInfinity(centerX))
            {
                throw new ArgumentOutOfRangeException(nameof(centerX));
            }

            if (float.IsNaN(centerY) || float.IsInfinity(centerY))
            {
                throw new ArgumentOutOfRangeException(nameof(centerY));
            }

            if (radius < 0f || float.IsNaN(radius) || float.IsInfinity(radius))
            {
                throw new ArgumentOutOfRangeException(nameof(radius), "查询半径必须为有限的非负数。");
            }

            if (maximumResultCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumResultCount), "最大结果数必须大于零。");
            }

            this.points = (SpatialQueryPoint[])points.Clone();
            CenterX = centerX;
            CenterY = centerY;
            Radius = radius;
            MaximumResultCount = maximumResultCount;
        }

        public int Count => points.Length;

        public SpatialQueryPoint this[int index] => points[index];

        public float CenterX { get; }

        public float CenterY { get; }

        public float Radius { get; }

        public int MaximumResultCount { get; }

        public SpatialQueryPoint[] CopyPoints() => (SpatialQueryPoint[])points.Clone();
    }

    public readonly struct SpatialQueryCandidate
    {
        public SpatialQueryCandidate(int entityId, float x, float y, float squaredDistance)
        {
            EntityId = entityId;
            X = x;
            Y = y;
            SquaredDistance = squaredDistance;
        }

        public int EntityId { get; }

        public float X { get; }

        public float Y { get; }

        public float SquaredDistance { get; }
    }

    public sealed class SpatialQueryResult
    {
        private readonly SpatialQueryCandidate[] candidates;

        public SpatialQueryResult(int scannedCount, SpatialQueryCandidate[] candidates)
        {
            if (scannedCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(scannedCount));
            }

            ScannedCount = scannedCount;
            this.candidates = candidates == null
                ? Array.Empty<SpatialQueryCandidate>()
                : (SpatialQueryCandidate[])candidates.Clone();
        }

        public int ScannedCount { get; }

        public int Count => candidates.Length;

        public SpatialQueryCandidate this[int index] => candidates[index];

        public SpatialQueryCandidate[] CopyCandidates() => (SpatialQueryCandidate[])candidates.Clone();
    }

    /// <summary>
    /// 空间查询接口只交换托管 DTO，Job 和 Native 容器由 AOT 实现独占。
    /// </summary>
    public interface ISpatialQueryService : IDisposable
    {
        int ActiveOperationCount { get; }

        UniTask<SpatialQueryResult> QueryAsync(SpatialQueryRequest request, CancellationToken token);
    }

    public readonly struct PathfindingProviderAvailability
    {
        public PathfindingProviderAvailability(
            string providerId,
            string requiredVersion,
            bool isAvailable,
            string diagnostic)
        {
            ProviderId = providerId ?? string.Empty;
            RequiredVersion = requiredVersion ?? string.Empty;
            IsAvailable = isAvailable;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public string ProviderId { get; }

        public string RequiredVersion { get; }

        public bool IsAvailable { get; }

        public string Diagnostic { get; }
    }

    /// <summary>
    /// 商业寻路插件只通过可用性边界接入，缺少授权资产时不得伪造实现。
    /// </summary>
    public interface ICommercialPathfindingAdapter
    {
        PathfindingProviderAvailability Availability { get; }
    }
}
