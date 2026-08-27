using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Save
{
    /// <summary>
    /// 版本化文件存档服务的不可变配置。
    /// </summary>
    public sealed class VersionedFileSaveOptions
    {
        public VersionedFileSaveOptions(
            string rootDirectory,
            int currentSchemaVersion,
            int maximumFileBytes = 16 * 1024 * 1024)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("存档根目录不能为空。", nameof(rootDirectory));
            }

            if (currentSchemaVersion <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(currentSchemaVersion));
            }

            if (maximumFileBytes < 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFileBytes));
            }

            RootDirectory = Path.GetFullPath(rootDirectory);
            CurrentSchemaVersion = currentSchemaVersion;
            MaximumFileBytes = maximumFileBytes;
        }

        public string RootDirectory { get; }

        public int CurrentSchemaVersion { get; }

        public int MaximumFileBytes { get; }
    }

    /// <summary>
    /// 使用临时文件、回读校验、原子替换与单份备份保存 MessagePack 信封。
    /// </summary>
    public sealed class VersionedFileSaveService : ISaveService
    {
        private static readonly Regex SlotPattern = new Regex(
            "^[A-Za-z0-9._-]{1,64}$",
            RegexOptions.CultureInvariant);

        private readonly object gateLock = new object();
        private readonly Dictionary<string, SemaphoreSlim> slotGates =
            new Dictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private readonly VersionedFileSaveOptions options;
        private readonly SaveMigrationRegistry migrations;
        private readonly ILogService log;

        public VersionedFileSaveService(
            VersionedFileSaveOptions options,
            SaveMigrationRegistry migrations,
            ILogService log)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.migrations = migrations ?? throw new ArgumentNullException(nameof(migrations));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(options.RootDirectory);
                IsInitialized = true;
                return UniTask.CompletedTask;
            }
            catch (Exception exception)
            {
                throw new FrameworkOperationException(
                    "Save.Initialize",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Storage,
                        FrameworkErrorCode.SaveIoFailure,
                        "创建存档根目录失败。"),
                    exception);
            }
        }

        public async UniTask<bool> ExistsAsync(SaveSlotId slotId, CancellationToken token)
        {
            var paths = GetPaths(slotId, "Save.Exists");
            var gate = GetSlotGate(slotId.Value);
            await gate.WaitAsync(token);
            try
            {
                EnsureInitialized("Save.Exists");
                token.ThrowIfCancellationRequested();
                return File.Exists(paths.Primary) || File.Exists(paths.Backup);
            }
            finally
            {
                gate.Release();
            }
        }

        public async UniTask<byte[]> ReadAsync(SaveSlotId slotId, CancellationToken token)
        {
            var paths = GetPaths(slotId, "Save.Read");
            var gate = GetSlotGate(slotId.Value);
            await gate.WaitAsync(token);
            try
            {
                EnsureInitialized("Save.Read");
                token.ThrowIfCancellationRequested();

                var result = TryReadCandidate(paths.Primary, out var primaryFailure);
                if (result == null)
                {
                    result = TryReadCandidate(paths.Backup, out var backupFailure);
                    if (result == null)
                    {
                        if (!File.Exists(paths.Primary) && !File.Exists(paths.Backup))
                        {
                            throw CreateFailure(
                                "Save.Read",
                                FrameworkErrorCode.SaveSlotNotFound,
                                $"存档槽位 {slotId} 不存在。");
                        }

                        throw new FrameworkOperationException(
                            "Save.Read",
                            new FrameworkFailure(
                                FrameworkErrorCategory.Storage,
                                FrameworkErrorCode.SaveCorrupted,
                                $"存档槽位 {slotId} 的主文件与备份均无法通过校验。"),
                            backupFailure ?? primaryFailure);
                    }

                    RestorePrimaryFromBackup(paths);
                    log.Warning("Save", "Save.RestoreBackup", $"存档槽位 {slotId} 已从备份恢复。");
                }

                token.ThrowIfCancellationRequested();
                var payload = result.Envelope.Payload;
                if (result.Envelope.SchemaVersion < options.CurrentSchemaVersion)
                {
                    payload = migrations.Migrate(
                        result.Envelope.SchemaVersion,
                        options.CurrentSchemaVersion,
                        payload);
                    WriteEnvelopeAtomic(paths, CreateEnvelope(payload));
                    log.Information(
                        "Save",
                        "Save.Migrate",
                        $"存档槽位 {slotId} 已迁移到 schema v{options.CurrentSchemaVersion}。");
                }

                return (byte[])payload.Clone();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FrameworkOperationException(
                    "Save.Read",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Storage,
                        FrameworkErrorCode.SaveIoFailure,
                        $"读取存档槽位 {slotId} 失败。"),
                    exception);
            }
            finally
            {
                gate.Release();
            }
        }

        public async UniTask WriteAsync(SaveSlotId slotId, byte[] data, CancellationToken token)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            var paths = GetPaths(slotId, "Save.Write");
            var gate = GetSlotGate(slotId.Value);
            await gate.WaitAsync(token);
            try
            {
                EnsureInitialized("Save.Write");
                token.ThrowIfCancellationRequested();
                WriteEnvelopeAtomic(paths, CreateEnvelope((byte[])data.Clone()));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FrameworkOperationException(
                    "Save.Write",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Storage,
                        FrameworkErrorCode.SaveIoFailure,
                        $"写入存档槽位 {slotId} 失败。"),
                    exception);
            }
            finally
            {
                gate.Release();
            }
        }

        public async UniTask DeleteAsync(SaveSlotId slotId, CancellationToken token)
        {
            var paths = GetPaths(slotId, "Save.Delete");
            var gate = GetSlotGate(slotId.Value);
            await gate.WaitAsync(token);
            try
            {
                EnsureInitialized("Save.Delete");
                token.ThrowIfCancellationRequested();
                DeleteIfExists(paths.Temporary);
                DeleteIfExists(paths.Primary);
                DeleteIfExists(paths.Backup);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FrameworkOperationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FrameworkOperationException(
                    "Save.Delete",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Storage,
                        FrameworkErrorCode.SaveIoFailure,
                        $"删除存档槽位 {slotId} 失败。"),
                    exception);
            }
            finally
            {
                gate.Release();
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private SaveReadResult TryReadCandidate(
            string path,
            out Exception failure)
        {
            failure = null;
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return new SaveReadResult(ReadAndValidateEnvelope(path));
            }
            catch (Exception exception)
            {
                failure = exception;
                return null;
            }
        }

        private SaveEnvelope ReadAndValidateEnvelope(string path)
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length <= 0 || fileInfo.Length > options.MaximumFileBytes)
            {
                throw new InvalidDataException("存档文件大小超出允许范围。");
            }

            SaveEnvelope envelope;
            try
            {
                envelope = SaveEnvelopeSerializer.Deserialize(File.ReadAllBytes(path));
            }
            catch (Exception exception)
            {
                throw new InvalidDataException("存档 MessagePack 信封无法解析。", exception);
            }

            if (envelope == null
                || envelope.SchemaVersion <= 0
                || envelope.SchemaVersion > options.CurrentSchemaVersion
                || envelope.SavedAtUnixMs <= 0
                || envelope.Payload == null)
            {
                throw new InvalidDataException("存档信封字段不合法或版本高于当前客户端。");
            }

            if (SaveChecksum.Compute(envelope.Payload) != envelope.Checksum)
            {
                throw new InvalidDataException("存档载荷校验失败。");
            }

            return envelope;
        }

        private void WriteEnvelopeAtomic(SavePaths paths, SaveEnvelope envelope)
        {
            var bytes = SaveEnvelopeSerializer.Serialize(envelope);
            if (bytes.Length > options.MaximumFileBytes)
            {
                throw CreateFailure(
                    "Save.Write",
                    FrameworkErrorCode.SaveIoFailure,
                    $"存档信封超过 {options.MaximumFileBytes} 字节限制。");
            }

            DeleteIfExists(paths.Temporary);
            try
            {
                WriteTemporaryFile(paths.Temporary, bytes);

                ReadAndValidateEnvelope(paths.Temporary);
                ReplacePrimary(paths);
            }
            finally
            {
                DeleteIfExists(paths.Temporary);
            }
        }

        private static void WriteTemporaryFile(string path, byte[] bytes)
        {
            try
            {
                WriteTemporaryFile(path, bytes, FileOptions.WriteThrough, true);
            }
            catch (PlatformNotSupportedException)
            {
                DeleteIfExists(path);
                WriteTemporaryFile(path, bytes, FileOptions.None, false);
            }
            catch (NotSupportedException)
            {
                DeleteIfExists(path);
                WriteTemporaryFile(path, bytes, FileOptions.None, false);
            }
        }

        private static void WriteTemporaryFile(
            string path,
            byte[] bytes,
            FileOptions fileOptions,
            bool flushToDisk)
        {
            using (var stream = new FileStream(
                       path,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       4096,
                       fileOptions))
            {
                stream.Write(bytes, 0, bytes.Length);
                if (flushToDisk)
                {
                    stream.Flush(true);
                }
                else
                {
                    stream.Flush();
                }
            }
        }

        private static void ReplacePrimary(SavePaths paths)
        {
            if (!File.Exists(paths.Primary))
            {
                File.Move(paths.Temporary, paths.Primary);
                return;
            }

            try
            {
                File.Replace(paths.Temporary, paths.Primary, paths.Backup, true);
            }
            catch (PlatformNotSupportedException)
            {
                ReplacePrimaryWithRenameFallback(paths);
            }
            catch (IOException)
            {
                ReplacePrimaryWithRenameFallback(paths);
            }
        }

        private static void ReplacePrimaryWithRenameFallback(SavePaths paths)
        {
            DeleteIfExists(paths.Backup);
            File.Move(paths.Primary, paths.Backup);
            try
            {
                File.Move(paths.Temporary, paths.Primary);
            }
            catch
            {
                if (!File.Exists(paths.Primary) && File.Exists(paths.Backup))
                {
                    File.Copy(paths.Backup, paths.Primary, true);
                }

                throw;
            }
        }

        private void RestorePrimaryFromBackup(SavePaths paths)
        {
            DeleteIfExists(paths.Temporary);
            try
            {
                File.Copy(paths.Backup, paths.Temporary, true);
                ReadAndValidateEnvelope(paths.Temporary);
                if (File.Exists(paths.Primary))
                {
                    try
                    {
                        File.Replace(paths.Temporary, paths.Primary, null, true);
                        return;
                    }
                    catch (PlatformNotSupportedException)
                    {
                    }
                    catch (IOException)
                    {
                    }
                }

                DeleteIfExists(paths.Primary);
                File.Move(paths.Temporary, paths.Primary);
            }
            finally
            {
                DeleteIfExists(paths.Temporary);
            }
        }

        private SaveEnvelope CreateEnvelope(byte[] payload)
        {
            return new SaveEnvelope
            {
                SchemaVersion = options.CurrentSchemaVersion,
                SavedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Payload = payload,
                Checksum = SaveChecksum.Compute(payload),
            };
        }

        private SavePaths GetPaths(SaveSlotId slotId, string operation)
        {
            if (!slotId.IsValid || !SlotPattern.IsMatch(slotId.Value))
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Validation,
                        FrameworkErrorCode.InvalidArgument,
                        "存档槽位只能包含 1 到 64 个 ASCII 字母、数字、点、下划线或连字符。"));
            }

            var primary = Path.Combine(options.RootDirectory, $"{slotId.Value}.sav");
            return new SavePaths(primary, $"{primary}.bak", $"{primary}.tmp");
        }

        private SemaphoreSlim GetSlotGate(string slot)
        {
            lock (gateLock)
            {
                if (!slotGates.TryGetValue(slot, out var gate))
                {
                    gate = new SemaphoreSlim(1, 1);
                    slotGates.Add(slot, gate);
                }

                return gate;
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
                        "版本化文件存档服务尚未初始化。"));
            }
        }

        private static FrameworkOperationException CreateFailure(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(FrameworkErrorCategory.Storage, code, message));
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private sealed class SaveReadResult
        {
            public SaveReadResult(SaveEnvelope envelope)
            {
                Envelope = envelope;
            }

            public SaveEnvelope Envelope { get; }
        }

        private readonly struct SavePaths
        {
            public SavePaths(string primary, string backup, string temporary)
            {
                Primary = primary;
                Backup = backup;
                Temporary = temporary;
            }

            public string Primary { get; }

            public string Backup { get; }

            public string Temporary { get; }
        }
    }
}
