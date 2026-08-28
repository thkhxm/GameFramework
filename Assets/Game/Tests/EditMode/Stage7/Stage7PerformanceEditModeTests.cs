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
        public void 快照回调只能由下一Player循环取得()
        {
            var latch = new Stage7SnapshotCompletionLatch();
            DateTimeOffset callbackUtc = DateTimeOffset.Parse("2026-08-28T08:00:00+00:00");
            latch.Begin(101L);

            Stage7SnapshotCallbackResult result = latch.RecordCallback(
                101L,
                7,
                2,
                "memory-peak.snap",
                "memory-peak.tmpsnap",
                "memory-peak.tmpsnap",
                true,
                400L,
                callbackUtc);

            Assert.That(result, Is.EqualTo(Stage7SnapshotCallbackResult.Accepted));
            Assert.That(latch.TryTake(400L, out Stage7SnapshotCompletion sameLoop), Is.False);
            Assert.That(sameLoop, Is.Null);
            Assert.That(latch.TryTake(401L, out Stage7SnapshotCompletion completion), Is.True);
            Assert.That(completion.RequestId, Is.EqualTo(101L));
            Assert.That(completion.RequestedPhase, Is.EqualTo(7));
            Assert.That(completion.RequestedSequence, Is.EqualTo(2));
            Assert.That(completion.FinalPath, Is.EqualTo("memory-peak.snap"));
            Assert.That(completion.TemporaryPath, Is.EqualTo("memory-peak.tmpsnap"));
            Assert.That(completion.ReportedPath, Is.EqualTo("memory-peak.tmpsnap"));
            Assert.That(completion.Succeeded, Is.True);
            Assert.That(completion.CallbackLoopSequence, Is.EqualTo(400L));
            Assert.That(completion.CallbackUtc, Is.EqualTo(callbackUtc));
            Assert.That(latch.TryTake(402L, out _), Is.False);
        }

        [Test]
        public void 重复回调不得覆盖首个完成结果()
        {
            var latch = new Stage7SnapshotCompletionLatch();
            DateTimeOffset firstUtc = DateTimeOffset.Parse("2026-08-28T08:01:00+00:00");
            latch.Begin(102L);

            Stage7SnapshotCallbackResult first = latch.RecordCallback(
                102L,
                1,
                1,
                "first.snap",
                "first.tmpsnap",
                "first.tmpsnap",
                true,
                10L,
                firstUtc);
            Stage7SnapshotCallbackResult duplicate = latch.RecordCallback(
                102L,
                99,
                99,
                "overwritten.snap",
                "overwritten.tmpsnap",
                "unexpected.tmpsnap",
                false,
                20L,
                firstUtc.AddMinutes(1));

            Assert.That(first, Is.EqualTo(Stage7SnapshotCallbackResult.Accepted));
            Assert.That(duplicate, Is.EqualTo(Stage7SnapshotCallbackResult.Duplicate));
            Assert.That(latch.TryTake(21L, out Stage7SnapshotCompletion completion), Is.True);
            Assert.That(completion.RequestedPhase, Is.EqualTo(1));
            Assert.That(completion.RequestedSequence, Is.EqualTo(1));
            Assert.That(completion.FinalPath, Is.EqualTo("first.snap"));
            Assert.That(completion.Succeeded, Is.True);
            Assert.That(completion.CallbackLoopSequence, Is.EqualTo(10L));
            Assert.That(completion.CallbackUtc, Is.EqualTo(firstUtc));
        }

        [Test]
        public void 过期请求回调应被拒绝且不妨碍当前请求()
        {
            var latch = new Stage7SnapshotCompletionLatch();
            DateTimeOffset callbackUtc = DateTimeOffset.Parse("2026-08-28T08:02:00+00:00");
            latch.Begin(103L);

            Stage7SnapshotCallbackResult stale = latch.RecordCallback(
                102L,
                1,
                1,
                "stale.snap",
                "stale.tmpsnap",
                "stale.tmpsnap",
                true,
                30L,
                callbackUtc);
            Stage7SnapshotCallbackResult current = latch.RecordCallback(
                103L,
                7,
                2,
                "current.snap",
                "current.tmpsnap",
                "current.tmpsnap",
                true,
                31L,
                callbackUtc.AddSeconds(1));

            Assert.That(stale, Is.EqualTo(Stage7SnapshotCallbackResult.Stale));
            Assert.That(current, Is.EqualTo(Stage7SnapshotCallbackResult.Accepted));
            Assert.That(latch.TryTake(32L, out Stage7SnapshotCompletion completion), Is.True);
            Assert.That(completion.RequestId, Is.EqualTo(103L));
            Assert.That(completion.FinalPath, Is.EqualTo("current.snap"));
        }

        [Test]
        public void 失败回调也必须延迟到下一Player循环交付()
        {
            var latch = new Stage7SnapshotCompletionLatch();
            latch.Begin(104L);
            Assert.That(
                latch.RecordCallback(
                    104L,
                    11,
                    3,
                    "memory-after-shutdown.snap",
                    "memory-after-shutdown.tmpsnap",
                    string.Empty,
                    false,
                    90L,
                    DateTimeOffset.Parse("2026-08-28T08:03:00+00:00")),
                Is.EqualTo(Stage7SnapshotCallbackResult.Accepted));

            Assert.That(latch.TryTake(90L, out _), Is.False);
            Assert.That(latch.TryTake(91L, out Stage7SnapshotCompletion completion), Is.True);
            Assert.That(completion.Succeeded, Is.False);
            Assert.That(completion.RequestedPhase, Is.EqualTo(11));
            Assert.That(completion.RequestedSequence, Is.EqualTo(3));
            Assert.That(completion.ReportedPath, Is.Empty);
        }

        [Test]
        public void Close应幂等清空状态且迟到回调返回Closed()
        {
            var latch = new Stage7SnapshotCompletionLatch();
            latch.Begin(105L);
            Assert.That(
                latch.RecordCallback(
                    105L,
                    1,
                    1,
                    "pending.snap",
                    "pending.tmpsnap",
                    "pending.tmpsnap",
                    true,
                    120L,
                    DateTimeOffset.Parse("2026-08-28T08:04:00+00:00")),
                Is.EqualTo(Stage7SnapshotCallbackResult.Accepted));

            Assert.DoesNotThrow(latch.Close);
            Assert.DoesNotThrow(latch.Close);
            Assert.That(latch.TryTake(121L, out Stage7SnapshotCompletion completion), Is.False);
            Assert.That(completion, Is.Null);
            Assert.That(
                latch.RecordCallback(
                    105L,
                    1,
                    1,
                    "late.snap",
                    "late.tmpsnap",
                    "late.tmpsnap",
                    true,
                    121L,
                    DateTimeOffset.Parse("2026-08-28T08:05:00+00:00")),
                Is.EqualTo(Stage7SnapshotCallbackResult.Closed));
            Assert.Throws<ObjectDisposedException>(() => latch.Begin(106L));
        }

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
        public async Task 已发布快照不得被后续帧或副本修改()
        {
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            service.Submit(new SimulationCommandBatch(new[]
            {
                new SimulationCommand(1, SimulationCommandKind.SetPosition, 10f, 20f),
            }));
            service.Tick(1f / 60f);
            SimulationSnapshot first = service.GetLatestSnapshot();

            service.Submit(new SimulationCommandBatch(new[]
            {
                new SimulationCommand(1, SimulationCommandKind.AddPosition, 3f, 4f),
            }));
            service.Tick(1f / 60f);
            SimulationSnapshot second = service.GetLatestSnapshot();
            SimulationEntitySnapshot[] copied = first.CopyEntities();
            copied[0] = new SimulationEntitySnapshot(99, 99f, 99f);

            Assert.That(first.Sequence, Is.EqualTo(1));
            Assert.That(first[0].EntityId, Is.EqualTo(1));
            Assert.That(first[0].X, Is.EqualTo(10f));
            Assert.That(first[0].Y, Is.EqualTo(20f));
            Assert.That(second.Sequence, Is.EqualTo(2));
            Assert.That(second[0].X, Is.EqualTo(13f));
            Assert.That(second[0].Y, Is.EqualTo(24f));
        }

        [Test]
        public async Task 同一发布序列重复读取应复用不可变快照且不分配()
        {
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            service.Submit(CreateSetPositionBatch(10_000, descending: true));
            service.Tick(1f / 60f);
            SimulationSnapshot expected = service.GetLatestSnapshot();
            Assert.That(service.GetLatestSnapshot(), Is.SameAs(expected));

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            SimulationSnapshot actual = null;
            for (var index = 0; index < 1_000; index++)
            {
                actual = service.GetLatestSnapshot();
            }

            long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.Out.WriteLine(
                $"[FRAMEWORK_STAGE7_SNAPSHOT_CACHE_ALLOCATION] 一千次重复读取分配 {allocatedBytes} 字节。");
            Assert.That(actual, Is.SameAs(expected));
            Assert.That(allocatedBytes, Is.LessThanOrEqualTo(256L));
        }

        [Test]
        public async Task 三百帧真实热路径不得产生大规模托管分配()
        {
            const int measurementFrames = 300;
            const long maximumAllocatedBytes = 32L * 1024L;
            using var service = new JobsBurstPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            SimulationCommandBatch workload = CreateSetPositionBatch(10_000, descending: true);
            for (var index = 0; index < 16; index++)
            {
                service.Submit(workload);
                service.Tick(1f / 60f);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            JobsPerformanceDiagnostics diagnostics = default;
            for (var index = 0; index < measurementFrames; index++)
            {
                service.Submit(workload);
                service.Tick(1f / 60f);
                diagnostics = service.Diagnostics;
            }

            long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.Out.WriteLine(
                $"[FRAMEWORK_STAGE7_HOT_PATH_ALLOCATION] 三百帧热路径分配 {allocatedBytes} 字节。");
            Assert.That(diagnostics.PublishedSequence, Is.EqualTo(16 + measurementFrames));
            Assert.That(diagnostics.PublishedEntityCount, Is.EqualTo(10_000));
            Assert.That(
                allocatedBytes,
                Is.LessThanOrEqualTo(maximumAllocatedBytes),
                $"三百帧热路径分配 {allocatedBytes} 字节，超过严格门槛 {maximumAllocatedBytes} 字节。");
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
        public void WindowsPlayer采集控制器应公开稳定命令行与完成标记()
        {
            Assert.That(Stage7PlayerCaptureController.CaptureSwitch, Is.EqualTo("-tgfStage7Capture"));
            Assert.That(Stage7PlayerCaptureController.OutputSwitch, Is.EqualTo("-tgfStage7Output"));
            Assert.That(
                Stage7PlayerCaptureController.AutoconnectProfilerSwitch,
                Is.EqualTo("-tgfStage7AutoconnectProfiler"));
            Assert.That(
                Stage7PlayerCaptureController.ReadyLogMarker,
                Is.EqualTo("[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY]"));
            Assert.That(
                Stage7PlayerCaptureController.SnapshotProgressFileName,
                Is.EqualTo("snapshot-progress.json"));
            Assert.That(
                Stage7PlayerCaptureController.CaptureMetadataSchemaVersion,
                Is.EqualTo("4"));
            Assert.That(
                Stage7PlayerCaptureController.SnapshotProgressSchemaVersion,
                Is.EqualTo("4"));
            Assert.That(
                Stage7PlayerCaptureController.DiagnosticModeReadyLogMarker,
                Is.EqualTo("[FRAMEWORK_STAGE7_DIAGNOSTIC_MODE_READY]"));
            Assert.That(
                Stage7PlayerCaptureController.DiagnosticModeSwitch,
                Is.EqualTo("-tgfStage7DiagnosticMode"));
            Assert.That(
                Stage7PlayerCaptureController.ProductionCaptureMode,
                Is.EqualTo("production"));
            Assert.That(
                Stage7PlayerCaptureController.ProductionBaselineDiagnosticMode,
                Is.EqualTo("production-baseline"));
            Assert.That(
                Stage7PlayerCaptureController.ThreeWithoutShutdownCaptureMode,
                Is.EqualTo("three-no-shutdown"));
            Assert.That(
                Stage7PlayerCaptureController.SingleAfterShutdownCaptureMode,
                Is.EqualTo("single-after-shutdown"));
            Assert.That(
                Stage7PlayerCaptureController.DiagnosticReadyLogMarker,
                Is.EqualTo("[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY]"));
            Assert.That(
                Stage7PlayerCaptureController.AfterPeakSettleFrames,
                Is.GreaterThanOrEqualTo(1));
            Assert.That(
                Stage7PlayerCaptureController.AfterShutdownSettleFrames,
                Is.GreaterThanOrEqualTo(60));
            Assert.That(
                Stage7PlayerCaptureController.AfterShutdownSettleSeconds,
                Is.GreaterThanOrEqualTo(2.0));
            Assert.That(
                Stage7PlayerCaptureController.SnapshotCaptureFlags,
                Is.EqualTo(
                    Unity.Profiling.Memory.CaptureFlags.ManagedObjects |
                    Unity.Profiling.Memory.CaptureFlags.NativeObjects |
                    Unity.Profiling.Memory.CaptureFlags.NativeAllocations));
            Assert.That(
                Stage7BenchmarkRunner.SourceRevisionEnvironmentVariable,
                Is.EqualTo("TGF_SOURCE_REVISION"));
        }

        [Test]
        public void WindowsPlayer原始Profiler协议应固定身份与帧标签()
        {
            Assert.That(Stage7ProfilerCaptureProtocol.SchemaVersion, Is.EqualTo(1));
            Assert.That(Stage7ProfilerCaptureProtocol.SessionTag, Is.EqualTo(7101));
            Assert.That(Stage7ProfilerCaptureProtocol.FrameTag, Is.EqualTo(7102));
            Assert.That(Stage7ProfilerCaptureProtocol.StreamId, Is.Not.EqualTo(Guid.Empty));
        }

        [Test]
        public void WindowsPlayer编辑器导入器应锁定内部API契约()
        {
            Assert.DoesNotThrow(Stage7PlayerEvidenceImporter.ValidateApiContract);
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
