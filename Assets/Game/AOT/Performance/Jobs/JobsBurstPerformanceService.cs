using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TGF.Game.Performance.Jobs
{
    /// <summary>
    /// Jobs/Burst 性能服务的托管诊断快照，不暴露任何原生容器或 Job 句柄。
    /// </summary>
    public readonly struct JobsPerformanceDiagnostics
    {
        public JobsPerformanceDiagnostics(
            int persistentContainerCount,
            int pendingBatchCount,
            bool hasScheduledWork,
            long publishedSequence,
            long canceledWorkCount)
            : this(
                persistentContainerCount,
                pendingBatchCount,
                hasScheduledWork,
                publishedSequence,
                0,
                canceledWorkCount)
        {
        }

        public JobsPerformanceDiagnostics(
            int persistentContainerCount,
            int pendingBatchCount,
            bool hasScheduledWork,
            long publishedSequence,
            int publishedEntityCount,
            long canceledWorkCount)
        {
            PersistentContainerCount = persistentContainerCount;
            PendingBatchCount = pendingBatchCount;
            HasScheduledWork = hasScheduledWork;
            PublishedSequence = publishedSequence;
            PublishedEntityCount = publishedEntityCount;
            CanceledWorkCount = canceledWorkCount;
        }

        public int PersistentContainerCount { get; }

        public int PendingBatchCount { get; }

        public bool HasScheduledWork { get; }

        public long PublishedSequence { get; }

        public int PublishedEntityCount { get; }

        public long CanceledWorkCount { get; }
    }

    /// <summary>
    /// 默认的 AOT 性能实现。命令计算、快照复制和排序均由 Burst Job 执行。
    /// </summary>
    public sealed class JobsBurstPerformanceService : IPerformanceService, IDisposable
    {
        private const int InitialEntityCapacity = 16 * 1024;
        private const int ParallelBatchSize = 128;

        private readonly object syncRoot = new object();
        private readonly Queue<SimulationCommandBatch> pending = new Queue<SimulationCommandBatch>();
        private NativeParallelHashMap<int, float2> positions;
        private NativeList<NativeSimulationCommand> commandBuffer;
        private NativeList<NativeSimulationState> orderedStates;
        private JobHandle activeJobHandle;
        private SimulationSnapshot latest =
            new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());
        private bool hasActiveJob;
        private bool disposed;
        private long sequence;
        private int publishedEntityCount;
        private long canceledWorkCount;

        public bool EntitiesEnabled => false;

        public bool IsInitialized { get; private set; }

        public JobsPerformanceDiagnostics Diagnostics
        {
            get
            {
                lock (syncRoot)
                {
                    return new JobsPerformanceDiagnostics(
                        CountPersistentContainers(),
                        pending.Count,
                        hasActiveJob,
                        sequence,
                        publishedEntityCount,
                        canceledWorkCount);
                }
            }
        }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (syncRoot)
            {
                ThrowIfDisposed();
                if (IsInitialized)
                {
                    return UniTask.CompletedTask;
                }

                positions = new NativeParallelHashMap<int, float2>(InitialEntityCapacity, Allocator.Persistent);
                commandBuffer = new NativeList<NativeSimulationCommand>(InitialEntityCapacity, Allocator.Persistent);
                orderedStates = new NativeList<NativeSimulationState>(InitialEntityCapacity, Allocator.Persistent);
                IsInitialized = true;
            }

            return UniTask.CompletedTask;
        }

        public void Submit(SimulationCommandBatch commands)
        {
            if (commands == null)
            {
                throw new ArgumentNullException(nameof(commands));
            }

            ValidateCommands(commands);
            lock (syncRoot)
            {
                EnsureInitialized("Performance.Submit");
                pending.Enqueue(commands);
            }
        }

        public void Tick(float deltaTime)
        {
            Schedule(deltaTime);
            CompleteScheduledTick();
        }

        /// <summary>
        /// 调度一帧命令 Job，供需要跨帧安排的 AOT 主循环使用。
        /// </summary>
        public void Schedule(float deltaTime)
        {
            if (deltaTime < 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "帧间隔必须为有限的非负数。");
            }

            lock (syncRoot)
            {
                EnsureInitialized("Performance.Schedule");
                if (hasActiveJob)
                {
                    throw new InvalidOperationException("已有性能 Job 尚未完成，不能重复调度。");
                }

                FillCommandBuffer();
                EnsurePositionCapacity(commandBuffer.Length);
                activeJobHandle = new ApplySimulationCommandsJob
                {
                    Commands = commandBuffer.AsArray(),
                    Positions = positions,
                }.Schedule();
                hasActiveJob = true;
            }
        }

        /// <summary>
        /// 完成已调度工作并发布按 EntityId 排序的托管快照。
        /// </summary>
        public void CompleteScheduledTick()
        {
            lock (syncRoot)
            {
                EnsureInitialized("Performance.CompleteScheduledTick");
                if (!hasActiveJob)
                {
                    throw new InvalidOperationException("当前没有可完成的性能 Job。");
                }

                CompleteActiveJob();
                PublishDeterministicSnapshot();
            }
        }

        public SimulationSnapshot GetLatestSnapshot()
        {
            lock (syncRoot)
            {
                EnsureInitialized("Performance.GetLatestSnapshot");
                if (latest != null && latest.Sequence == sequence)
                {
                    return latest;
                }

                var entities = new SimulationEntitySnapshot[orderedStates.Length];
                for (var index = 0; index < orderedStates.Length; index++)
                {
                    NativeSimulationState state = orderedStates[index];
                    entities[index] = new SimulationEntitySnapshot(
                        state.EntityId,
                        state.Position.x,
                        state.Position.y);
                }

                latest = SimulationSnapshot.CreateFromOwnedArray(sequence, entities);
                return latest;
            }
        }

        public void Reset()
        {
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }

                CancelScheduledWork();
                pending.Clear();
                if (positions.IsCreated)
                {
                    positions.Clear();
                }

                if (commandBuffer.IsCreated)
                {
                    commandBuffer.Clear();
                }

                if (orderedStates.IsCreated)
                {
                    orderedStates.Clear();
                }

                sequence = 0;
                publishedEntityCount = 0;
                latest = new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            lock (syncRoot)
            {
                if (!disposed)
                {
                    ShutdownCore();
                }
            }

            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        public void Dispose()
        {
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }

                ShutdownCore();
                disposed = true;
            }
        }

        private void FillCommandBuffer()
        {
            commandBuffer.Clear();
            var totalCount = 0;
            foreach (SimulationCommandBatch batch in pending)
            {
                totalCount = checked(totalCount + batch.Count);
            }

            if (commandBuffer.Capacity < totalCount)
            {
                commandBuffer.Capacity = totalCount;
            }

            while (pending.Count > 0)
            {
                SimulationCommandBatch batch = pending.Dequeue();
                for (var index = 0; index < batch.Count; index++)
                {
                    SimulationCommand command = batch[index];
                    commandBuffer.Add(new NativeSimulationCommand
                    {
                        EntityId = command.EntityId,
                        Kind = (int)command.Kind,
                        Delta = new float2(command.X, command.Y),
                    });
                }
            }
        }

        private void EnsurePositionCapacity(int incomingCommandCount)
        {
            var required = Math.Max(positions.Count(), checked(positions.Count() + incomingCommandCount));
            if (required <= positions.Capacity)
            {
                return;
            }

            var doubled = positions.Capacity <= NativeParallelHashMap<int, float2>.MaxCapacity / 2
                ? positions.Capacity * 2
                : NativeParallelHashMap<int, float2>.MaxCapacity;
            positions.Capacity = Math.Max(required, doubled);
        }

        private void PublishDeterministicSnapshot()
        {
            NativeKeyValueArrays<int, float2> pairs = positions.GetKeyValueArrays(Allocator.TempJob);
            try
            {
                orderedStates.ResizeUninitialized(pairs.Length);
                activeJobHandle = new CopyHashMapToStatesJob
                {
                    EntityIds = pairs.Keys,
                    Positions = pairs.Values,
                    Output = orderedStates.AsArray(),
                }.Schedule(pairs.Length, ParallelBatchSize);
                hasActiveJob = true;
                CompleteActiveJob();

                activeJobHandle = orderedStates
                    .SortJob(new NativeSimulationStateComparer())
                    .Schedule();
                hasActiveJob = true;
                CompleteActiveJob();

                sequence++;
                publishedEntityCount = orderedStates.Length;
                latest = null;
            }
            finally
            {
                CompleteActiveJob();
                pairs.Dispose();
            }
        }

        private void CompleteActiveJob()
        {
            if (!hasActiveJob)
            {
                return;
            }

            activeJobHandle.Complete();
            activeJobHandle = default;
            hasActiveJob = false;
        }

        private void CancelScheduledWork()
        {
            if (!hasActiveJob)
            {
                return;
            }

            CompleteActiveJob();
            canceledWorkCount++;
        }

        private void ShutdownCore()
        {
            CancelScheduledWork();
            pending.Clear();
            if (orderedStates.IsCreated)
            {
                orderedStates.Dispose();
            }

            if (commandBuffer.IsCreated)
            {
                commandBuffer.Dispose();
            }

            if (positions.IsCreated)
            {
                positions.Dispose();
            }

            latest = new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());
            sequence = 0;
            publishedEntityCount = 0;
            IsInitialized = false;
        }

        private int CountPersistentContainers()
        {
            var count = 0;
            if (positions.IsCreated)
            {
                count++;
            }

            if (commandBuffer.IsCreated)
            {
                count++;
            }

            if (orderedStates.IsCreated)
            {
                count++;
            }

            return count;
        }

        private void EnsureInitialized(string operation)
        {
            ThrowIfDisposed();
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "Jobs/Burst 性能服务尚未初始化。"));
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(JobsBurstPerformanceService));
            }
        }

        private static void ValidateCommands(SimulationCommandBatch commands)
        {
            for (var index = 0; index < commands.Count; index++)
            {
                SimulationCommand command = commands[index];
                if (command.Kind != SimulationCommandKind.SetPosition &&
                    command.Kind != SimulationCommandKind.AddPosition &&
                    command.Kind != SimulationCommandKind.RemoveEntity)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(commands),
                        $"命令 {index} 包含未知类型：{command.Kind}。");
                }

                if (command.Kind != SimulationCommandKind.RemoveEntity &&
                    (float.IsNaN(command.X) || float.IsInfinity(command.X) ||
                     float.IsNaN(command.Y) || float.IsInfinity(command.Y)))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(commands),
                        $"命令 {index} 的坐标必须为有限数值。");
                }
            }
        }

        private struct NativeSimulationCommand
        {
            public int EntityId;
            public int Kind;
            public float2 Delta;
        }

        private struct NativeSimulationState
        {
            public int EntityId;
            public float2 Position;
        }

        private struct NativeSimulationStateComparer : IComparer<NativeSimulationState>
        {
            public int Compare(NativeSimulationState left, NativeSimulationState right) =>
                left.EntityId.CompareTo(right.EntityId);
        }

        [BurstCompile]
        private struct ApplySimulationCommandsJob : IJob
        {
            [ReadOnly]
            public NativeArray<NativeSimulationCommand> Commands;

            public NativeParallelHashMap<int, float2> Positions;

            public void Execute()
            {
                for (var index = 0; index < Commands.Length; index++)
                {
                    NativeSimulationCommand command = Commands[index];
                    switch (command.Kind)
                    {
                        case (int)SimulationCommandKind.SetPosition:
                            SetPosition(command.EntityId, command.Delta);
                            break;
                        case (int)SimulationCommandKind.AddPosition:
                            Positions.TryGetValue(command.EntityId, out float2 current);
                            SetPosition(command.EntityId, current + command.Delta);
                            break;
                        case (int)SimulationCommandKind.RemoveEntity:
                            Positions.Remove(command.EntityId);
                            break;
                    }
                }
            }

            private void SetPosition(int entityId, float2 value)
            {
                if (Positions.ContainsKey(entityId))
                {
                    Positions[entityId] = value;
                    return;
                }

                Positions.TryAdd(entityId, value);
            }
        }

        [BurstCompile]
        private struct CopyHashMapToStatesJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<int> EntityIds;

            [ReadOnly]
            public NativeArray<float2> Positions;

            [WriteOnly]
            public NativeArray<NativeSimulationState> Output;

            public void Execute(int index)
            {
                Output[index] = new NativeSimulationState
                {
                    EntityId = EntityIds[index],
                    Position = Positions[index],
                };
            }
        }
    }
}
