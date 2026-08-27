using System;
using System.Collections;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Performance.Contracts;
using TGF.Game.Performance.Jobs;
using TGF.Game.Performance.Pathfinding;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage7
{
    public sealed class Stage7PerformancePlayModeTests
    {
        [UnityTest]
        public IEnumerator 一万对象Job可跨帧调度后确定性完成() => UniTask.ToCoroutine(async () =>
        {
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            var commands = new SimulationCommand[10_000];
            for (var index = 0; index < commands.Length; index++)
            {
                int entityId = commands.Length - index;
                commands[index] = new SimulationCommand(
                    entityId,
                    SimulationCommandKind.SetPosition,
                    entityId,
                    -entityId);
            }

            service.Submit(new SimulationCommandBatch(commands));
            service.Schedule(1f / 60f);
            Assert.That(service.Diagnostics.HasScheduledWork, Is.True);
            await UniTask.Yield();
            service.CompleteScheduledTick();

            SimulationSnapshot snapshot = service.GetLatestSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(10_000));
            Assert.That(snapshot[0].EntityId, Is.EqualTo(1));
            Assert.That(snapshot[snapshot.Count - 1].EntityId, Is.EqualTo(10_000));
            Assert.That(service.Diagnostics.HasScheduledWork, Is.False);
        });

        [UnityTest]
        public IEnumerator 大网格AStar跨帧计算应响应取消() => UniTask.ToCoroutine(async () =>
        {
            const int size = 256;
            byte[] costs = Enumerable.Repeat((byte)1, size * size).ToArray();
            using var service = new GridPathfindingService();
            using var cancellation = new CancellationTokenSource();
            UniTask<PathResult> pending = service.FindPathAsync(
                new PathRequest(
                    new GridMapData(size, size, costs),
                    new GridPoint(0, 0),
                    new GridPoint(size - 1, size - 1)),
                cancellation.Token);
            cancellation.Cancel();

            var canceled = false;
            try
            {
                await pending;
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }

            Assert.That(canceled, Is.True, "大网格寻路取消后不应返回成功结果。");
        });

        [UnityTest]
        public IEnumerator FlowField跨帧创建后可供大量单位共享并释放() => UniTask.ToCoroutine(async () =>
        {
            const int size = 64;
            var map = new GridMapData(
                size,
                size,
                Enumerable.Repeat((byte)1, size * size).ToArray());
            using var service = new GridPathfindingService();
            FlowFieldHandle handle = await service.CreateFlowFieldAsync(
                new FlowFieldRequest(map, new GridPoint(size - 1, size - 1), true),
                CancellationToken.None);

            for (var entity = 0; entity < 2_000; entity++)
            {
                var point = new GridPoint(entity % size, entity / size);
                Assert.That(service.TrySampleFlowField(handle, point, out FlowFieldSample sample), Is.True);
                Assert.That(sample.IsReachable, Is.True);
            }

            Assert.That(service.Release(handle), Is.True);
            Assert.That(service.ActiveFlowFieldCount, Is.Zero);
            await UniTask.Yield();
            Assert.That(service.TrySampleFlowField(handle, new GridPoint(0, 0), out _), Is.False);
        });
    }
}
