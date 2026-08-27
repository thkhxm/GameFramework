using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Editor.Stage7;
using TGF.Game.Performance.Contracts;
using TGF.Game.Performance.Jobs;
using TGF.Game.Performance.Pathfinding;

namespace TGF.Game.Tests.EditMode.Stage7
{
    public sealed class Stage7PerformanceEditModeTests
    {
        [Test]
        public async Task Jobs服务应独占原生容器并在Reset和Shutdown释放工作()
        {
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            Assert.That(service.Diagnostics.PersistentContainerCount, Is.EqualTo(3));
            service.Submit(CreateSetPositionBatch(10_000, descending: true));
            service.Schedule(1f / 60f);
            Assert.That(service.Diagnostics.HasScheduledWork, Is.True);

            service.Reset();
            Assert.That(service.Diagnostics.HasScheduledWork, Is.False);
            Assert.That(service.Diagnostics.CanceledWorkCount, Is.EqualTo(1));
            Assert.That(service.GetLatestSnapshot().Count, Is.Zero);

            await service.ShutdownAsync(CancellationToken.None);
            Assert.That(service.IsInitialized, Is.False);
            Assert.That(service.Diagnostics.PersistentContainerCount, Is.Zero);
        }

        [Test]
        public async Task 一万对象批次应计算正确并按EntityId确定性排序()
        {
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            service.Submit(CreateSetPositionBatch(10_000, descending: true));
            service.Tick(1f / 60f);

            SimulationSnapshot snapshot = service.GetLatestSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(10_000));
            Assert.That(snapshot.Sequence, Is.EqualTo(1));
            for (var index = 0; index < snapshot.Count; index++)
            {
                int expectedId = index + 1;
                Assert.That(snapshot[index].EntityId, Is.EqualTo(expectedId));
                Assert.That(snapshot[index].X, Is.EqualTo(expectedId % 100));
                Assert.That(snapshot[index].Y, Is.EqualTo(expectedId / 100));
            }
        }

        [Test]
        public async Task Jobs默认实现应与无Entities托管Fallback保持同一协议语义()
        {
            var commands = new SimulationCommandBatch(new[]
            {
                new SimulationCommand(9, SimulationCommandKind.SetPosition, 10f, 20f),
                new SimulationCommand(2, SimulationCommandKind.SetPosition, 1f, 2f),
                new SimulationCommand(9, SimulationCommandKind.AddPosition, -3f, 4f),
                new SimulationCommand(7, SimulationCommandKind.AddPosition, 5f, 6f),
                new SimulationCommand(2, SimulationCommandKind.RemoveEntity, 0f, 0f),
            });

            using var jobs = new JobsBurstPerformanceService();
            var managed = new ManagedPerformanceService();
            await jobs.InitializeAsync(CancellationToken.None);
            await managed.InitializeAsync(CancellationToken.None);
            jobs.Submit(commands);
            managed.Submit(commands);
            jobs.Tick(0.016f);
            managed.Tick(0.016f);

            SimulationSnapshot actual = jobs.GetLatestSnapshot();
            SimulationSnapshot expected = managed.GetLatestSnapshot();
            Assert.That(jobs.EntitiesEnabled, Is.False);
            Assert.That(managed.EntitiesEnabled, Is.False);
            Assert.That(actual.Count, Is.EqualTo(expected.Count));
            for (var index = 0; index < actual.Count; index++)
            {
                Assert.That(actual[index].EntityId, Is.EqualTo(expected[index].EntityId));
                Assert.That(actual[index].X, Is.EqualTo(expected[index].X));
                Assert.That(actual[index].Y, Is.EqualTo(expected[index].Y));
            }

            await managed.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task Burst空间查询应在一万对象中返回确定性正确候选()
        {
            SpatialQueryPoint[] points = Enumerable.Range(1, 10_000)
                .Select(id => new SpatialQueryPoint(id, id % 100, id / 100))
                .Reverse()
                .ToArray();
            var request = new SpatialQueryRequest(points, 50f, 50f, 3.5f, 32);
            using var service = new BurstSpatialQueryService();
            SpatialQueryResult result = await service.QueryAsync(request, CancellationToken.None);

            SpatialQueryPoint[] expected = points
                .Select(point => new
                {
                    Point = point,
                    Distance = ((point.X - 50f) * (point.X - 50f)) +
                               ((point.Y - 50f) * (point.Y - 50f)),
                })
                .Where(item => item.Distance <= 3.5f * 3.5f)
                .OrderBy(item => item.Distance)
                .ThenBy(item => item.Point.EntityId)
                .Take(32)
                .Select(item => item.Point)
                .ToArray();
            Assert.That(result.ScannedCount, Is.EqualTo(10_000));
            Assert.That(result.Count, Is.EqualTo(expected.Length));
            for (var index = 0; index < result.Count; index++)
            {
                Assert.That(result[index].EntityId, Is.EqualTo(expected[index].EntityId));
            }

            Assert.That(service.ActiveOperationCount, Is.Zero);
        }

        [Test]
        public void 空间查询预取消不得分配或遗留原生操作()
        {
            using var service = new BurstSpatialQueryService();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var request = new SpatialQueryRequest(
                new[] { new SpatialQueryPoint(1, 0f, 0f) },
                0f,
                0f,
                1f,
                1);

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await service.QueryAsync(request, cancellation.Token));
            Assert.That(service.ActiveOperationCount, Is.Zero);
        }

        [Test]
        public async Task GridAStar应穿过唯一缺口并保持路径确定性()
        {
            GridMapData map = CreateWallWithGapMap(7, 5, 3, 2);
            using var service = new GridPathfindingService();
            var request = new PathRequest(map, new GridPoint(0, 2), new GridPoint(6, 2));
            PathResult first = await service.FindPathAsync(request, CancellationToken.None);
            PathResult second = await service.FindPathAsync(request, CancellationToken.None);

            Assert.That(first.Status, Is.EqualTo(PathResultStatus.Success));
            Assert.That(first.TotalCost, Is.EqualTo(60));
            Assert.That(first.CopyPoints(), Is.EqualTo(second.CopyPoints()));
            Assert.That(first.CopyPoints(), Does.Contain(new GridPoint(3, 2)));
        }

        [Test]
        public async Task FlowField应供大量单位共享并在Release后拒绝采样()
        {
            GridMapData map = CreateOpenMap(40, 40);
            using var service = new GridPathfindingService();
            FlowFieldHandle handle = await service.CreateFlowFieldAsync(
                new FlowFieldRequest(map, new GridPoint(39, 39)),
                CancellationToken.None);
            Assert.That(handle.IsValid, Is.True);
            Assert.That(service.ActiveFlowFieldCount, Is.EqualTo(1));

            for (var index = 0; index < 1_000; index++)
            {
                var point = new GridPoint(index % 40, index / 40);
                Assert.That(service.TrySampleFlowField(handle, point, out FlowFieldSample sample), Is.True);
                Assert.That(sample.IsReachable, Is.True);
                if (point != new GridPoint(39, 39))
                {
                    var next = new GridPoint(
                        point.X + sample.DirectionX,
                        point.Y + sample.DirectionY);
                    Assert.That(service.TrySampleFlowField(handle, next, out FlowFieldSample nextSample), Is.True);
                    Assert.That(nextSample.RemainingCost, Is.LessThan(sample.RemainingCost));
                }
            }

            Assert.That(service.Release(handle), Is.True);
            Assert.That(service.ActiveFlowFieldCount, Is.Zero);
            Assert.That(service.TrySampleFlowField(handle, new GridPoint(0, 0), out _), Is.False);
            Assert.That(service.Release(handle), Is.False);
        }

        [Test]
        public void 寻路预取消不得创建FlowField句柄()
        {
            using var service = new GridPathfindingService();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await service.CreateFlowFieldAsync(
                    new FlowFieldRequest(CreateOpenMap(8, 8), new GridPoint(7, 7)),
                    cancellation.Token));
            Assert.That(service.ActiveFlowFieldCount, Is.Zero);
        }

        [Test]
        public void 商业AStar缺失时应明确不可用且内置Fallback仍存在()
        {
            var gate = new AstarProAdapterGate();
            Assert.That(gate.Availability.IsAvailable, Is.False);
            Assert.That(gate.Availability.RequiredVersion, Is.EqualTo("5.4.6"));
            Assert.That(gate.Availability.Diagnostic, Does.Contain("Grid A*"));
            Assert.DoesNotThrow(() => new GridPathfindingService().Dispose());
        }

        [Test]
        public void 一万对象编辑器基准应输出正确哈希并通过宽松相对门禁()
        {
            Stage7BenchmarkOutcome outcome = Stage7BenchmarkRunner.Run(10_000, false);
            Assert.That(outcome.EntityCount, Is.EqualTo(10_000));
            Assert.That(outcome.SnapshotSha256, Has.Length.EqualTo(64));
            Assert.That(outcome.JobsMedianMilliseconds, Is.LessThanOrEqualTo(outcome.AllowedJobsMilliseconds));
            Assert.That(outcome.Passed, Is.True);
        }

        [Test]
        public void HotUpdate和公共API静态门禁应通过()
        {
            Assert.DoesNotThrow(Stage7StaticValidator.ValidateOrThrow);
        }

        private static SimulationCommandBatch CreateSetPositionBatch(int count, bool descending)
        {
            var commands = new SimulationCommand[count];
            for (var index = 0; index < count; index++)
            {
                int entityId = descending ? count - index : index + 1;
                commands[index] = new SimulationCommand(
                    entityId,
                    SimulationCommandKind.SetPosition,
                    entityId % 100,
                    entityId / 100);
            }

            return new SimulationCommandBatch(commands);
        }

        private static GridMapData CreateOpenMap(int width, int height) =>
            new GridMapData(width, height, Enumerable.Repeat((byte)1, width * height).ToArray());

        private static GridMapData CreateWallWithGapMap(
            int width,
            int height,
            int wallX,
            int gapY)
        {
            byte[] costs = Enumerable.Repeat((byte)1, width * height).ToArray();
            for (var y = 0; y < height; y++)
            {
                if (y != gapY)
                {
                    costs[(y * width) + wallX] = 0;
                }
            }

            return new GridMapData(width, height, costs);
        }
    }
}
