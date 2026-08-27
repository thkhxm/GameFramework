using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Performance.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TGF.Game.Performance.Jobs
{
    /// <summary>
    /// Burst 并行圆形范围查询。每次查询的原生内存和 Job 句柄均由内部操作对象独占并释放。
    /// </summary>
    public sealed class BurstSpatialQueryService : ISpatialQueryService
    {
        private const int ParallelBatchSize = 128;

        private readonly object syncRoot = new object();
        private readonly Dictionary<long, SpatialQueryOperation> activeOperations =
            new Dictionary<long, SpatialQueryOperation>();
        private readonly CancellationTokenSource lifetimeSource = new CancellationTokenSource();
        private long nextOperationId;
        private bool disposed;

        public int ActiveOperationCount
        {
            get
            {
                lock (syncRoot)
                {
                    return activeOperations.Count;
                }
            }
        }

        public async UniTask<SpatialQueryResult> QueryAsync(
            SpatialQueryRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            token.ThrowIfCancellationRequested();
            if (request.Count == 0)
            {
                ThrowIfDisposed();
                return new SpatialQueryResult(0, Array.Empty<SpatialQueryCandidate>());
            }

            SpatialQueryOperation operation;
            long operationId;
            lock (syncRoot)
            {
                ThrowIfDisposed();
                operationId = checked(++nextOperationId);
                operation = new SpatialQueryOperation(request);
                activeOperations.Add(operationId, operation);
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetimeSource.Token);
            try
            {
                while (!operation.IsCompleted)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    await UniTask.Yield(PlayerLoopTiming.Update, linked.Token);
                }

                operation.Complete();
                linked.Token.ThrowIfCancellationRequested();
                return operation.CreateManagedResult(request.MaximumResultCount);
            }
            finally
            {
                operation.CompleteAndDispose();
                lock (syncRoot)
                {
                    activeOperations.Remove(operationId);
                }
            }
        }

        public void Dispose()
        {
            SpatialQueryOperation[] operations;
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                lifetimeSource.Cancel();
                operations = new SpatialQueryOperation[activeOperations.Count];
                activeOperations.Values.CopyTo(operations, 0);
                activeOperations.Clear();
            }

            foreach (SpatialQueryOperation operation in operations)
            {
                operation.CompleteAndDispose();
            }

            lifetimeSource.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(BurstSpatialQueryService));
            }
        }

        private sealed class SpatialQueryOperation
        {
            private readonly object syncRoot = new object();
            private NativeArray<NativeSpatialPoint> points;
            private NativeArray<byte> matches;
            private NativeArray<float> squaredDistances;
            private JobHandle handle;
            private bool disposed;

            public SpatialQueryOperation(SpatialQueryRequest request)
            {
                try
                {
                    SpatialQueryPoint[] source = request.CopyPoints();
                    points = new NativeArray<NativeSpatialPoint>(
                        source.Length,
                        Allocator.TempJob,
                        NativeArrayOptions.UninitializedMemory);
                    matches = new NativeArray<byte>(
                        source.Length,
                        Allocator.TempJob,
                        NativeArrayOptions.UninitializedMemory);
                    squaredDistances = new NativeArray<float>(
                        source.Length,
                        Allocator.TempJob,
                        NativeArrayOptions.UninitializedMemory);
                    for (var index = 0; index < source.Length; index++)
                    {
                        points[index] = new NativeSpatialPoint
                        {
                            EntityId = source[index].EntityId,
                            Position = new float2(source[index].X, source[index].Y),
                        };
                    }

                    handle = new RadiusCandidateJob
                    {
                        Points = points,
                        Center = new float2(request.CenterX, request.CenterY),
                        RadiusSquared = request.Radius * request.Radius,
                        Matches = matches,
                        SquaredDistances = squaredDistances,
                    }.Schedule(source.Length, ParallelBatchSize);
                }
                catch
                {
                    if (squaredDistances.IsCreated)
                    {
                        squaredDistances.Dispose();
                    }

                    if (matches.IsCreated)
                    {
                        matches.Dispose();
                    }

                    if (points.IsCreated)
                    {
                        points.Dispose();
                    }

                    throw;
                }
            }

            public bool IsCompleted
            {
                get
                {
                    lock (syncRoot)
                    {
                        return disposed || handle.IsCompleted;
                    }
                }
            }

            public void Complete()
            {
                lock (syncRoot)
                {
                    if (!disposed)
                    {
                        handle.Complete();
                    }
                }
            }

            public SpatialQueryResult CreateManagedResult(int maximumResultCount)
            {
                lock (syncRoot)
                {
                    if (disposed)
                    {
                        throw new ObjectDisposedException(nameof(SpatialQueryOperation));
                    }

                    handle.Complete();
                    var candidates = new List<SpatialQueryCandidate>();
                    for (var index = 0; index < points.Length; index++)
                    {
                        if (matches[index] == 0)
                        {
                            continue;
                        }

                        NativeSpatialPoint point = points[index];
                        candidates.Add(new SpatialQueryCandidate(
                            point.EntityId,
                            point.Position.x,
                            point.Position.y,
                            squaredDistances[index]));
                    }

                    candidates.Sort(SpatialCandidateComparer.Instance);
                    if (candidates.Count > maximumResultCount)
                    {
                        candidates.RemoveRange(maximumResultCount, candidates.Count - maximumResultCount);
                    }

                    return new SpatialQueryResult(points.Length, candidates.ToArray());
                }
            }

            public void CompleteAndDispose()
            {
                lock (syncRoot)
                {
                    if (disposed)
                    {
                        return;
                    }

                    handle.Complete();
                    if (squaredDistances.IsCreated)
                    {
                        squaredDistances.Dispose();
                    }

                    if (matches.IsCreated)
                    {
                        matches.Dispose();
                    }

                    if (points.IsCreated)
                    {
                        points.Dispose();
                    }

                    handle = default;
                    disposed = true;
                }
            }
        }

        private sealed class SpatialCandidateComparer : IComparer<SpatialQueryCandidate>
        {
            public static readonly SpatialCandidateComparer Instance = new SpatialCandidateComparer();

            public int Compare(SpatialQueryCandidate left, SpatialQueryCandidate right)
            {
                int distance = left.SquaredDistance.CompareTo(right.SquaredDistance);
                return distance != 0 ? distance : left.EntityId.CompareTo(right.EntityId);
            }
        }

        private struct NativeSpatialPoint
        {
            public int EntityId;
            public float2 Position;
        }

        [BurstCompile]
        private struct RadiusCandidateJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<NativeSpatialPoint> Points;

            public float2 Center;

            public float RadiusSquared;

            [WriteOnly]
            public NativeArray<byte> Matches;

            [WriteOnly]
            public NativeArray<float> SquaredDistances;

            public void Execute(int index)
            {
                float squaredDistance = math.lengthsq(Points[index].Position - Center);
                SquaredDistances[index] = squaredDistance;
                Matches[index] = squaredDistance <= RadiusSquared ? (byte)1 : (byte)0;
            }
        }
    }
}
