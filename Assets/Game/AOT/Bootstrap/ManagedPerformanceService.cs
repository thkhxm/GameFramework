using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// Entities 关闭时始终可用的托管确定性回退，阶段七由 Jobs/Burst 门面替换。
    /// </summary>
    public sealed class ManagedPerformanceService : IPerformanceService
    {
        private readonly object syncRoot = new object();
        private readonly Dictionary<int, Position> positions = new Dictionary<int, Position>();
        private readonly Queue<SimulationCommandBatch> pending = new Queue<SimulationCommandBatch>();
        private SimulationSnapshot latest = new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());
        private long sequence;

        public bool EntitiesEnabled => false;

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public void Submit(SimulationCommandBatch commands)
        {
            EnsureInitialized("Performance.Submit");
            if (commands == null)
            {
                throw new ArgumentNullException(nameof(commands));
            }

            lock (syncRoot)
            {
                pending.Enqueue(new SimulationCommandBatch(commands.CopyCommands()));
            }
        }

        public void Tick(float deltaTime)
        {
            EnsureInitialized("Performance.Tick");
            if (deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            lock (syncRoot)
            {
                while (pending.Count > 0)
                {
                    Apply(pending.Dequeue());
                }

                var ids = new List<int>(positions.Keys);
                ids.Sort();
                var entities = new SimulationEntitySnapshot[ids.Count];
                for (var index = 0; index < ids.Count; index++)
                {
                    var id = ids[index];
                    var position = positions[id];
                    entities[index] = new SimulationEntitySnapshot(id, position.X, position.Y);
                }

                latest = new SimulationSnapshot(++sequence, entities);
            }
        }

        public SimulationSnapshot GetLatestSnapshot()
        {
            EnsureInitialized("Performance.GetLatestSnapshot");
            lock (syncRoot)
            {
                return new SimulationSnapshot(latest.Sequence, latest.CopyEntities());
            }
        }

        public void Reset()
        {
            lock (syncRoot)
            {
                positions.Clear();
                pending.Clear();
                sequence = 0;
                latest = new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Reset();
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private void Apply(SimulationCommandBatch batch)
        {
            for (var index = 0; index < batch.Count; index++)
            {
                var command = batch[index];
                switch (command.Kind)
                {
                    case SimulationCommandKind.SetPosition:
                        positions[command.EntityId] = new Position(command.X, command.Y);
                        break;
                    case SimulationCommandKind.AddPosition:
                        positions.TryGetValue(command.EntityId, out var position);
                        positions[command.EntityId] = new Position(
                            position.X + command.X,
                            position.Y + command.Y);
                        break;
                    case SimulationCommandKind.RemoveEntity:
                        positions.Remove(command.EntityId);
                        break;
                    default:
                        throw new FrameworkOperationException(
                            "Performance.Tick",
                            new FrameworkFailure(
                                FrameworkErrorCategory.Performance,
                                FrameworkErrorCode.InvalidArgument,
                                $"未知性能命令：{command.Kind}。"));
                }
            }
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "性能服务尚未初始化。"));
            }
        }

        private readonly struct Position
        {
            public Position(float x, float y)
            {
                X = x;
                Y = y;
            }

            public float X { get; }

            public float Y { get; }
        }
    }
}
