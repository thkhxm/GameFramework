using System;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TGF.Game.Performance.Jobs.AOT")]

namespace TGF.Game.Contracts
{
    public enum SimulationCommandKind
    {
        SetPosition = 0,
        AddPosition = 1,
        RemoveEntity = 2,
    }

    public readonly struct SimulationCommand
    {
        public SimulationCommand(int entityId, SimulationCommandKind kind, float x, float y)
        {
            EntityId = entityId;
            Kind = kind;
            X = x;
            Y = y;
        }

        public int EntityId { get; }

        public SimulationCommandKind Kind { get; }

        public float X { get; }

        public float Y { get; }
    }

    /// <summary>
    /// 仅由托管 DTO 组成的性能层命令批次。
    /// </summary>
    public sealed class SimulationCommandBatch
    {
        private readonly SimulationCommand[] commands;

        public SimulationCommandBatch(SimulationCommand[] commands)
        {
            this.commands = commands == null
                ? Array.Empty<SimulationCommand>()
                : (SimulationCommand[])commands.Clone();
        }

        public int Count => commands.Length;

        public SimulationCommand this[int index] => commands[index];

        public SimulationCommand[] CopyCommands() => (SimulationCommand[])commands.Clone();
    }

    public readonly struct SimulationEntitySnapshot
    {
        public SimulationEntitySnapshot(int entityId, float x, float y)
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
    /// 性能层输出的不可变托管快照。
    /// </summary>
    public sealed class SimulationSnapshot
    {
        private readonly SimulationEntitySnapshot[] entities;

        public SimulationSnapshot(long sequence, SimulationEntitySnapshot[] entities)
            : this(sequence, entities, false)
        {
        }

        private SimulationSnapshot(
            long sequence,
            SimulationEntitySnapshot[] entities,
            bool takeOwnership)
        {
            Sequence = sequence;
            this.entities = entities == null
                ? Array.Empty<SimulationEntitySnapshot>()
                : takeOwnership
                    ? entities
                    : (SimulationEntitySnapshot[])entities.Clone();
        }

        public long Sequence { get; }

        public int Count => entities.Length;

        public SimulationEntitySnapshot this[int index] => entities[index];

        public SimulationEntitySnapshot[] CopyEntities() => (SimulationEntitySnapshot[])entities.Clone();

        /// <summary>
        /// 仅供受信任的 AOT 性能实现接管刚创建且不再外泄的数组，避免重复复制。
        /// </summary>
        internal static SimulationSnapshot CreateFromOwnedArray(
            long sequence,
            SimulationEntitySnapshot[] entities) =>
            new SimulationSnapshot(sequence, entities, true);
    }
}
