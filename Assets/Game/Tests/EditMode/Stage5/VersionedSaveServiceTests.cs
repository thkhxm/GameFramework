using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Save;

namespace TGF.Game.Tests.EditMode.Stage5
{
    /// <summary>
    /// 验证正式存档的源生成、原子替换、备份恢复和连续迁移。
    /// </summary>
    public sealed class VersionedSaveServiceTests
    {
        private string testRoot;
        private TestLogService log;

        [SetUp]
        public void SetUp()
        {
            testRoot = Path.Combine(
                Path.GetTempPath(),
                "TGF.Game.Save.Tests",
                Guid.NewGuid().ToString("N"));
            log = new TestLogService();
        }

        [TearDown]
        public void TearDown()
        {
            var safeBase = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "TGF.Game.Save.Tests"));
            var resolved = Path.GetFullPath(testRoot);
            if (resolved.StartsWith(safeBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(resolved))
            {
                Directory.Delete(resolved, true);
            }
        }

        [Test]
        public void GeneratedSerializerAndChecksumUseDeterministicAotPath()
        {
            Assert.That(
                SaveChecksum.Compute(Encoding.ASCII.GetBytes("123456789")),
                Is.EqualTo(0xcbf43926u));

            var source = new SaveEnvelope
            {
                SchemaVersion = 2,
                SavedAtUnixMs = 123456789L,
                Payload = new byte[] { 1, 2, 3 },
                Checksum = SaveChecksum.Compute(new byte[] { 1, 2, 3 }),
            };
            var restored = SaveEnvelopeSerializer.Deserialize(SaveEnvelopeSerializer.Serialize(source));
            Assert.That(restored.SchemaVersion, Is.EqualTo(source.SchemaVersion));
            Assert.That(restored.SavedAtUnixMs, Is.EqualTo(source.SavedAtUnixMs));
            Assert.That(restored.Payload, Is.EqualTo(source.Payload));
            Assert.That(restored.Checksum, Is.EqualTo(source.Checksum));
        }

        [Test]
        public void MessagePackAOT冒烟探针必须执行源生成泛型往返()
        {
            SaveMessagePackAotSmokeResult result =
                SaveMessagePackAotSmokeProbe.ValidateOrThrow();
            Assert.That(result.SerializedLength, Is.GreaterThan(0));
            Assert.That(result.Checksum, Is.EqualTo(0xcbf43926u));
        }

        [Test]
        public async Task WriteReadBackupRecoveryAndDeletePreserveOwnership()
        {
            var service = CreateService(1, new SaveMigrationRegistry());
            await service.InitializeAsync(CancellationToken.None);
            var slot = new SaveSlotId("profile.main");
            var first = new byte[] { 1, 2, 3 };
            await service.WriteAsync(slot, first, CancellationToken.None);
            first[0] = 99;

            var second = new byte[] { 4, 5, 6 };
            await service.WriteAsync(slot, second, CancellationToken.None);
            second[0] = 88;
            Assert.That(await service.ReadAsync(slot, CancellationToken.None), Is.EqualTo(new byte[] { 4, 5, 6 }));

            var primary = Path.Combine(testRoot, "profile.main.sav");
            var backup = $"{primary}.bak";
            Assert.That(File.Exists(primary), Is.True);
            Assert.That(File.Exists(backup), Is.True);
            Assert.That(File.Exists($"{primary}.tmp"), Is.False);

            File.WriteAllBytes(primary, new byte[] { 0xc1 });
            Assert.That(await service.ReadAsync(slot, CancellationToken.None), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(log.WarningCount, Is.EqualTo(1));
            Assert.That(await service.ReadAsync(slot, CancellationToken.None), Is.EqualTo(new byte[] { 1, 2, 3 }));

            await service.DeleteAsync(slot, CancellationToken.None);
            Assert.That(await service.ExistsAsync(slot, CancellationToken.None), Is.False);
            Assert.That(File.Exists(primary), Is.False);
            Assert.That(File.Exists(backup), Is.False);
            await service.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task SequentialMigrationsRewriteCurrentEnvelopeAndKeepBackup()
        {
            var slot = new SaveSlotId("migration");
            var versionOne = CreateService(1, new SaveMigrationRegistry());
            await versionOne.InitializeAsync(CancellationToken.None);
            await versionOne.WriteAsync(slot, new byte[] { 1 }, CancellationToken.None);
            await versionOne.ShutdownAsync(CancellationToken.None);

            var registry = new SaveMigrationRegistry();
            registry.Register(new AppendByteMigration(1, 2));
            registry.Register(new AppendByteMigration(2, 3));
            var versionThree = CreateService(3, registry);
            await versionThree.InitializeAsync(CancellationToken.None);
            Assert.That(
                await versionThree.ReadAsync(slot, CancellationToken.None),
                Is.EqualTo(new byte[] { 1, 2, 3 }));

            var primary = Path.Combine(testRoot, "migration.sav");
            var envelope = SaveEnvelopeSerializer.Deserialize(File.ReadAllBytes(primary));
            Assert.That(envelope.SchemaVersion, Is.EqualTo(3));
            Assert.That(envelope.Payload, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(File.Exists($"{primary}.bak"), Is.True);
            await versionThree.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task MissingMigrationAndDoubleCorruptionReturnStableErrors()
        {
            var slot = new SaveSlotId("failure");
            var versionOne = CreateService(1, new SaveMigrationRegistry());
            await versionOne.InitializeAsync(CancellationToken.None);
            await versionOne.WriteAsync(slot, new byte[] { 1 }, CancellationToken.None);
            await versionOne.ShutdownAsync(CancellationToken.None);

            var versionThree = CreateService(3, new SaveMigrationRegistry());
            await versionThree.InitializeAsync(CancellationToken.None);
            var migrationError = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await versionThree.ReadAsync(slot, CancellationToken.None));
            Assert.That(migrationError.Failure.Code, Is.EqualTo(FrameworkErrorCode.SaveMigrationMissing));
            await versionThree.ShutdownAsync(CancellationToken.None);

            var versionOneAgain = CreateService(1, new SaveMigrationRegistry());
            await versionOneAgain.InitializeAsync(CancellationToken.None);
            await versionOneAgain.WriteAsync(slot, new byte[] { 2 }, CancellationToken.None);
            var primary = Path.Combine(testRoot, "failure.sav");
            File.WriteAllBytes(primary, new byte[] { 0xc1 });
            File.WriteAllBytes($"{primary}.bak", new byte[] { 0xc1 });
            var corruptError = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await versionOneAgain.ReadAsync(slot, CancellationToken.None));
            Assert.That(corruptError.Failure.Code, Is.EqualTo(FrameworkErrorCode.SaveCorrupted));
            await versionOneAgain.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task InvalidSlotAndCancellationCannotEscapeSaveRoot()
        {
            var service = CreateService(1, new SaveMigrationRegistry());
            await service.InitializeAsync(CancellationToken.None);
            var invalidError = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await service.WriteAsync(
                    new SaveSlotId("../outside"),
                    new byte[] { 1 },
                    CancellationToken.None));
            Assert.That(invalidError.Failure.Code, Is.EqualTo(FrameworkErrorCode.InvalidArgument));

            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                Assert.CatchAsync<OperationCanceledException>(
                    async () => await service.WriteAsync(
                        new SaveSlotId("cancelled"),
                        new byte[] { 1 },
                        cancellation.Token));
            }

            Assert.That(File.Exists(Path.Combine(testRoot, "cancelled.sav")), Is.False);
            await service.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public void InitializeIoFailureUsesStableStorageError()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(testRoot));
            File.WriteAllBytes(testRoot, new byte[] { 1 });
            try
            {
                var service = CreateService(1, new SaveMigrationRegistry());
                var error = Assert.ThrowsAsync<FrameworkOperationException>(
                    async () => await service.InitializeAsync(CancellationToken.None));
                Assert.That(error.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Storage));
                Assert.That(error.Failure.Code, Is.EqualTo(FrameworkErrorCode.SaveIoFailure));
                Assert.That(service.IsInitialized, Is.False);
            }
            finally
            {
                File.Delete(testRoot);
            }
        }

        private VersionedFileSaveService CreateService(
            int schemaVersion,
            SaveMigrationRegistry registry)
        {
            return new VersionedFileSaveService(
                new VersionedFileSaveOptions(testRoot, schemaVersion),
                registry,
                log);
        }

        private sealed class AppendByteMigration : ISaveMigration
        {
            public AppendByteMigration(int fromVersion, byte appendedValue)
            {
                FromVersion = fromVersion;
                ToVersion = fromVersion + 1;
                this.appendedValue = appendedValue;
            }

            private readonly byte appendedValue;

            public int FromVersion { get; }

            public int ToVersion { get; }

            public byte[] Migrate(byte[] payload)
            {
                var result = new byte[payload.Length + 1];
                Buffer.BlockCopy(payload, 0, result, 0, payload.Length);
                result[result.Length - 1] = appendedValue;
                return result;
            }
        }

        private sealed class TestLogService : ILogService
        {
            public BuildIdentity Identity { get; } =
                new BuildIdentity("test", "test", "test", "test");

            public int WarningCount { get; private set; }

            public void Write(StructuredLogEvent logEvent)
            {
            }

            public void Trace(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Information(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Warning(string category, string operation, string message, string correlationId = "")
            {
                WarningCount++;
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }
    }
}
