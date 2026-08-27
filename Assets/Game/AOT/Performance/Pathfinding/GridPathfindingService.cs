using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Performance.Contracts;

namespace TGF.Game.Performance.Pathfinding
{
    /// <summary>
    /// 无商业插件依赖的确定性 Grid A* 与 FlowField 实现。
    /// </summary>
    public sealed class GridPathfindingService : IPathfindingService
    {
        private const int OrthogonalStepCost = 10;
        private const int DiagonalStepCost = 14;
        private const int YieldInterval = 256;

        private static readonly Direction[] CardinalDirections =
        {
            new Direction(1, 0, OrthogonalStepCost),
            new Direction(0, 1, OrthogonalStepCost),
            new Direction(-1, 0, OrthogonalStepCost),
            new Direction(0, -1, OrthogonalStepCost),
        };

        private static readonly Direction[] AllDirections =
        {
            new Direction(1, 0, OrthogonalStepCost),
            new Direction(0, 1, OrthogonalStepCost),
            new Direction(-1, 0, OrthogonalStepCost),
            new Direction(0, -1, OrthogonalStepCost),
            new Direction(1, 1, DiagonalStepCost),
            new Direction(-1, 1, DiagonalStepCost),
            new Direction(-1, -1, DiagonalStepCost),
            new Direction(1, -1, DiagonalStepCost),
        };

        private readonly object syncRoot = new object();
        private readonly Dictionary<long, FlowFieldData> flowFields =
            new Dictionary<long, FlowFieldData>();
        private static long globalNextHandle;
        private bool disposed;

        public int ActiveFlowFieldCount
        {
            get
            {
                lock (syncRoot)
                {
                    return flowFields.Count;
                }
            }
        }

        public async UniTask<PathResult> FindPathAsync(PathRequest request, CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            ValidateEndpoint(request.Map, request.Start, nameof(request.Start));
            ValidateEndpoint(request.Map, request.Target, nameof(request.Target));
            if (request.Map.GetTraversalCost(request.Start) == 0 ||
                request.Map.GetTraversalCost(request.Target) == 0)
            {
                return NoPath();
            }

            if (request.Start == request.Target)
            {
                return new PathResult(
                    PathResultStatus.Success,
                    new[] { request.Start },
                    0,
                    1);
            }

            int cellCount = request.Map.CellCount;
            var costs = new int[cellCount];
            var parents = new int[cellCount];
            var closed = new byte[cellCount];
            Array.Fill(costs, int.MaxValue);
            Array.Fill(parents, -1);

            int startIndex = ToIndex(request.Map, request.Start);
            int targetIndex = ToIndex(request.Map, request.Target);
            costs[startIndex] = 0;
            var open = new MinHeap();
            int startHeuristic = Heuristic(request.Start, request.Target, request.AllowDiagonal);
            open.Push(new HeapNode(startIndex, startHeuristic, startHeuristic));
            Direction[] directions = request.AllowDiagonal ? AllDirections : CardinalDirections;
            var visitedCount = 0;
            var iteration = 0;

            while (open.Count > 0)
            {
                if (++iteration % YieldInterval == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    ThrowIfDisposed();
                }

                token.ThrowIfCancellationRequested();
                HeapNode currentNode = open.Pop();
                if (closed[currentNode.Index] != 0)
                {
                    continue;
                }

                closed[currentNode.Index] = 1;
                visitedCount++;
                if (currentNode.Index == targetIndex)
                {
                    GridPoint[] path = ReconstructPath(request.Map, parents, targetIndex);
                    return new PathResult(
                        PathResultStatus.Success,
                        path,
                        costs[targetIndex],
                        visitedCount);
                }

                GridPoint current = ToPoint(request.Map, currentNode.Index);
                foreach (Direction direction in directions)
                {
                    var neighbor = new GridPoint(current.X + direction.X, current.Y + direction.Y);
                    if (!request.Map.Contains(neighbor) || !CanTraverse(request.Map, current, neighbor, direction))
                    {
                        continue;
                    }

                    int neighborIndex = ToIndex(request.Map, neighbor);
                    if (closed[neighborIndex] != 0)
                    {
                        continue;
                    }

                    int stepCost = checked(direction.StepCost * request.Map.GetTraversalCost(neighbor));
                    int proposed = checked(costs[currentNode.Index] + stepCost);
                    if (proposed >= costs[neighborIndex])
                    {
                        continue;
                    }

                    costs[neighborIndex] = proposed;
                    parents[neighborIndex] = currentNode.Index;
                    int heuristic = Heuristic(neighbor, request.Target, request.AllowDiagonal);
                    open.Push(new HeapNode(neighborIndex, checked(proposed + heuristic), heuristic));
                }
            }

            return new PathResult(
                PathResultStatus.NoPath,
                Array.Empty<GridPoint>(),
                0,
                visitedCount);
        }

        public async UniTask<FlowFieldHandle> CreateFlowFieldAsync(
            FlowFieldRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            ValidateEndpoint(request.Map, request.Target, nameof(request.Target));
            if (request.Map.GetTraversalCost(request.Target) == 0)
            {
                throw new ArgumentException("流场目标必须位于可通行单元格。", nameof(request));
            }

            int[] integration = new int[request.Map.CellCount];
            Array.Fill(integration, int.MaxValue);
            int targetIndex = ToIndex(request.Map, request.Target);
            integration[targetIndex] = 0;
            var open = new MinHeap();
            open.Push(new HeapNode(targetIndex, 0, 0));
            Direction[] directions = request.AllowDiagonal ? AllDirections : CardinalDirections;
            var iteration = 0;

            while (open.Count > 0)
            {
                if (++iteration % YieldInterval == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    ThrowIfDisposed();
                }

                token.ThrowIfCancellationRequested();
                HeapNode currentNode = open.Pop();
                if (currentNode.Priority != integration[currentNode.Index])
                {
                    continue;
                }

                GridPoint current = ToPoint(request.Map, currentNode.Index);
                foreach (Direction direction in directions)
                {
                    var neighbor = new GridPoint(current.X + direction.X, current.Y + direction.Y);
                    var reverse = new Direction(-direction.X, -direction.Y, direction.StepCost);
                    if (!request.Map.Contains(neighbor) || !CanTraverse(request.Map, neighbor, current, reverse))
                    {
                        continue;
                    }

                    int neighborIndex = ToIndex(request.Map, neighbor);
                    int enterCurrentCost = checked(
                        direction.StepCost * request.Map.GetTraversalCost(current));
                    int proposed = checked(integration[currentNode.Index] + enterCurrentCost);
                    if (proposed >= integration[neighborIndex])
                    {
                        continue;
                    }

                    integration[neighborIndex] = proposed;
                    open.Push(new HeapNode(neighborIndex, proposed, 0));
                }
            }

            var directionX = new sbyte[request.Map.CellCount];
            var directionY = new sbyte[request.Map.CellCount];
            for (var index = 0; index < request.Map.CellCount; index++)
            {
                if (index % YieldInterval == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    ThrowIfDisposed();
                }

                token.ThrowIfCancellationRequested();
                if (index == targetIndex || integration[index] == int.MaxValue)
                {
                    continue;
                }

                GridPoint point = ToPoint(request.Map, index);
                int bestCost = int.MaxValue;
                Direction bestDirection = default;
                foreach (Direction direction in directions)
                {
                    var neighbor = new GridPoint(point.X + direction.X, point.Y + direction.Y);
                    if (!request.Map.Contains(neighbor) ||
                        !CanTraverse(request.Map, point, neighbor, direction))
                    {
                        continue;
                    }

                    int neighborIndex = ToIndex(request.Map, neighbor);
                    if (integration[neighborIndex] == int.MaxValue)
                    {
                        continue;
                    }

                    int candidate = checked(
                        integration[neighborIndex] +
                        (direction.StepCost * request.Map.GetTraversalCost(neighbor)));
                    if (candidate < bestCost)
                    {
                        bestCost = candidate;
                        bestDirection = direction;
                    }
                }

                directionX[index] = (sbyte)bestDirection.X;
                directionY[index] = (sbyte)bestDirection.Y;
            }

            token.ThrowIfCancellationRequested();
            var data = new FlowFieldData(
                request.Map.Width,
                request.Map.Height,
                integration,
                directionX,
                directionY);
            lock (syncRoot)
            {
                ThrowIfDisposed();
                long value = Interlocked.Increment(ref globalNextHandle);
                if (value <= 0)
                {
                    throw new InvalidOperationException("流场句柄空间已经耗尽。");
                }

                var handle = new FlowFieldHandle(value);
                flowFields.Add(value, data);
                return handle;
            }
        }

        public bool TrySampleFlowField(
            FlowFieldHandle handle,
            GridPoint point,
            out FlowFieldSample sample)
        {
            lock (syncRoot)
            {
                if (disposed || !handle.IsValid || !flowFields.TryGetValue(handle.Value, out FlowFieldData data))
                {
                    sample = default;
                    return false;
                }

                return data.TrySample(point, out sample);
            }
        }

        public bool Release(FlowFieldHandle handle)
        {
            lock (syncRoot)
            {
                return !disposed && handle.IsValid && flowFields.Remove(handle.Value);
            }
        }

        public void Dispose()
        {
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }

                flowFields.Clear();
                disposed = true;
            }
        }

        private static PathResult NoPath() =>
            new PathResult(PathResultStatus.NoPath, Array.Empty<GridPoint>(), 0, 0);

        private static bool CanTraverse(
            GridMapData map,
            GridPoint from,
            GridPoint to,
            Direction direction)
        {
            if (map.GetTraversalCost(to) == 0)
            {
                return false;
            }

            if (direction.X == 0 || direction.Y == 0)
            {
                return true;
            }

            var horizontal = new GridPoint(from.X + direction.X, from.Y);
            var vertical = new GridPoint(from.X, from.Y + direction.Y);
            return map.Contains(horizontal) && map.Contains(vertical) &&
                   map.GetTraversalCost(horizontal) != 0 && map.GetTraversalCost(vertical) != 0;
        }

        private static int Heuristic(GridPoint point, GridPoint target, bool allowDiagonal)
        {
            int deltaX = Math.Abs(point.X - target.X);
            int deltaY = Math.Abs(point.Y - target.Y);
            if (!allowDiagonal)
            {
                return checked((deltaX + deltaY) * OrthogonalStepCost);
            }

            int diagonal = Math.Min(deltaX, deltaY);
            int straight = Math.Max(deltaX, deltaY) - diagonal;
            return checked((diagonal * DiagonalStepCost) + (straight * OrthogonalStepCost));
        }

        private static GridPoint[] ReconstructPath(GridMapData map, int[] parents, int targetIndex)
        {
            var reversed = new List<GridPoint>();
            int current = targetIndex;
            while (current >= 0)
            {
                reversed.Add(ToPoint(map, current));
                current = parents[current];
            }

            reversed.Reverse();
            return reversed.ToArray();
        }

        private static int ToIndex(GridMapData map, GridPoint point) =>
            checked((point.Y * map.Width) + point.X);

        private static GridPoint ToPoint(GridMapData map, int index) =>
            new GridPoint(index % map.Width, index / map.Width);

        private static void ValidateEndpoint(GridMapData map, GridPoint point, string parameterName)
        {
            if (!map.Contains(point))
            {
                throw new ArgumentOutOfRangeException(parameterName, $"寻路坐标越界：{point}。");
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(GridPathfindingService));
            }
        }

        private readonly struct Direction
        {
            public Direction(int x, int y, int stepCost)
            {
                X = x;
                Y = y;
                StepCost = stepCost;
            }

            public int X { get; }

            public int Y { get; }

            public int StepCost { get; }
        }

        private readonly struct HeapNode
        {
            public HeapNode(int index, int priority, int heuristic)
            {
                Index = index;
                Priority = priority;
                Heuristic = heuristic;
            }

            public int Index { get; }

            public int Priority { get; }

            public int Heuristic { get; }
        }

        private sealed class MinHeap
        {
            private readonly List<HeapNode> nodes = new List<HeapNode>();

            public int Count => nodes.Count;

            public void Push(HeapNode node)
            {
                nodes.Add(node);
                var index = nodes.Count - 1;
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (Compare(nodes[parent], node) <= 0)
                    {
                        break;
                    }

                    nodes[index] = nodes[parent];
                    index = parent;
                }

                nodes[index] = node;
            }

            public HeapNode Pop()
            {
                if (nodes.Count == 0)
                {
                    throw new InvalidOperationException("最小堆为空。");
                }

                HeapNode result = nodes[0];
                int lastIndex = nodes.Count - 1;
                HeapNode tail = nodes[lastIndex];
                nodes.RemoveAt(lastIndex);
                if (nodes.Count == 0)
                {
                    return result;
                }

                var index = 0;
                while (true)
                {
                    int left = (index * 2) + 1;
                    if (left >= nodes.Count)
                    {
                        break;
                    }

                    int right = left + 1;
                    int child = right < nodes.Count && Compare(nodes[right], nodes[left]) < 0
                        ? right
                        : left;
                    if (Compare(tail, nodes[child]) <= 0)
                    {
                        break;
                    }

                    nodes[index] = nodes[child];
                    index = child;
                }

                nodes[index] = tail;
                return result;
            }

            private static int Compare(HeapNode left, HeapNode right)
            {
                int priority = left.Priority.CompareTo(right.Priority);
                if (priority != 0)
                {
                    return priority;
                }

                int heuristic = left.Heuristic.CompareTo(right.Heuristic);
                return heuristic != 0 ? heuristic : left.Index.CompareTo(right.Index);
            }
        }

        private sealed class FlowFieldData
        {
            private readonly int width;
            private readonly int height;
            private readonly int[] integration;
            private readonly sbyte[] directionX;
            private readonly sbyte[] directionY;

            public FlowFieldData(
                int width,
                int height,
                int[] integration,
                sbyte[] directionX,
                sbyte[] directionY)
            {
                this.width = width;
                this.height = height;
                this.integration = integration;
                this.directionX = directionX;
                this.directionY = directionY;
            }

            public bool TrySample(GridPoint point, out FlowFieldSample sample)
            {
                if (point.X < 0 || point.X >= width || point.Y < 0 || point.Y >= height)
                {
                    sample = default;
                    return false;
                }

                int index = (point.Y * width) + point.X;
                bool reachable = integration[index] != int.MaxValue;
                sample = new FlowFieldSample(
                    reachable,
                    directionX[index],
                    directionY[index],
                    reachable ? integration[index] : 0);
                return true;
            }
        }
    }
}
