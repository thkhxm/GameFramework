using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TGF.Game.Contracts;
using UnityEngine;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 面向程序集外部的只读资源包版本快照。
    /// 它不暴露账本提交或回滚能力，避免绕过资源服务的全局写门禁。
    /// </summary>
    public readonly struct PackageVersionSnapshot
    {
        public PackageVersionSnapshot(
            string packageName,
            string currentVersion,
            string previousStableVersion)
        {
            this.packageName = packageName ?? string.Empty;
            this.currentVersion = currentVersion ?? string.Empty;
            this.previousStableVersion = previousStableVersion ?? string.Empty;
        }

        public string packageName { get; }

        public string currentVersion { get; }

        public string previousStableVersion { get; }
    }

    /// <summary>
    /// 面向程序集外部的账本只读视图。
    /// 只有 Resource 程序集内的账本实现可以推进或回退版本指针。
    /// </summary>
    public interface IPackageVersionReader
    {
        PackageVersionSnapshot Get(ResourcePackageId id);

        bool IsProtected(ResourcePackageId id, string version);
    }

    [Serializable]
    public sealed class PackageVersionRecord
    {
        public string packageName = string.Empty;
        public string currentVersion = string.Empty;
        public string previousStableVersion = string.Empty;
        // 同一次版本切换前的六包快照。旧账本缺少此字段。
        public string previousGroupVersion = string.Empty;

        public PackageVersionRecord Clone()
        {
            return new PackageVersionRecord
            {
                packageName = packageName,
                currentVersion = currentVersion,
                previousStableVersion = previousStableVersion,
                previousGroupVersion = previousGroupVersion,
            };
        }
    }

    [Serializable]
    internal sealed class PackageVersionLedgerDocument
    {
        public int schemaVersion = 1;
        public PackageVersionRecord[] packages = Array.Empty<PackageVersionRecord>();
    }

    /// <summary>
    /// 仅供 Resource 程序集内长事务使用的账本还原点。
    /// 同时保留内存记录和原始磁盘字节，失败时不得通过再次提交伪造回滚历史。
    /// </summary>
    internal sealed class PackageVersionLedgerTransactionSnapshot
    {
        internal PackageVersionLedgerTransactionSnapshot(
            IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> records,
            bool fileExisted,
            byte[] fileBytes)
        {
            Records = records ?? throw new ArgumentNullException(nameof(records));
            FileExisted = fileExisted;
            FileBytes = fileBytes == null ? Array.Empty<byte>() : (byte[])fileBytes.Clone();
        }

        internal IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> Records { get; }

        internal bool FileExisted { get; }

        internal byte[] FileBytes { get; }
    }

    /// <summary>
    /// 保存每个包的当前与上一稳定版本，批量提交时只产生一次持久化写入。
    /// </summary>
    internal sealed class PackageVersionLedger : IPackageVersionReader
    {
        private readonly object gate = new object();
        private Dictionary<ResourcePackageId, PackageVersionRecord> records;
        private readonly string filePath;

        internal PackageVersionLedger(string filePath = null)
        {
            this.filePath = filePath ?? string.Empty;
            records = CreateDefaultRecords();

            if (!string.IsNullOrWhiteSpace(this.filePath) && File.Exists(this.filePath))
            {
                LoadFromDisk();
            }
        }

        internal PackageVersionRecord Get(ResourcePackageId id)
        {
            lock (gate)
            {
                return records[id].Clone();
            }
        }

        internal IReadOnlyList<PackageVersionRecord> Snapshot()
        {
            lock (gate)
            {
                var result = new PackageVersionRecord[ResourcePackageCatalog.OrderedIds.Count];
                for (var index = 0; index < result.Length; index++)
                {
                    result[index] = records[ResourcePackageCatalog.OrderedIds[index]].Clone();
                }

                return result;
            }
        }

        internal void CommitStable(ResourcePackageId id, string version)
        {
            CommitAtomic(new Dictionary<ResourcePackageId, string> { { id, version } });
        }

        internal void CommitAtomic(IReadOnlyDictionary<ResourcePackageId, string> versions)
        {
            if (versions == null)
            {
                throw new ArgumentNullException(nameof(versions));
            }

            lock (gate)
            {
                var nextRecords = CloneRecordsUnsafe(records);
                var changed = false;
                foreach (var pair in versions)
                {
                    ValidateVersion(pair.Value);
                    var record = nextRecords[pair.Key];
                    if (string.Equals(record.currentVersion, pair.Value, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    changed = true;
                    record.previousStableVersion = record.currentVersion;
                    record.currentVersion = pair.Value;
                }

                if (!changed)
                {
                    return;
                }

                RememberPreviousGroup(nextRecords);
                SaveToDisk(nextRecords);
                records = nextRecords;
            }
        }

        /// <summary>
        /// 用权威版本组合替换全部指针，并清除所有上一稳定版本。
        /// Offline Player 只具备本构建的内置文件系统，不能保留可再次激活的历史指针。
        /// </summary>
        internal void ReplaceAuthoritative(
            IReadOnlyDictionary<ResourcePackageId, string> versions)
        {
            if (versions == null)
            {
                throw new ArgumentNullException(nameof(versions));
            }

            lock (gate)
            {
                var nextRecords = CloneRecordsUnsafe(records);
                foreach (var pair in versions)
                {
                    ValidateVersion(pair.Value);
                    var record = nextRecords[pair.Key];
                    record.currentVersion = pair.Value;
                    record.previousStableVersion = string.Empty;
                    record.previousGroupVersion = string.Empty;
                }

                SaveToDisk(nextRecords);
                records = nextRecords;
            }
        }

        internal string RequireRollbackVersion(ResourcePackageId id)
        {
            lock (gate)
            {
                var version = records[id].previousStableVersion;
                if (string.IsNullOrWhiteSpace(version))
                {
                    throw new InvalidOperationException(
                        $"资源包 {ResourcePackageCatalog.GetPackageName(id)} 没有上一稳定版本。");
                }

                return version;
            }
        }

        internal void MarkRollback(ResourcePackageId id)
        {
            lock (gate)
            {
                var nextRecords = CloneRecordsUnsafe(records);
                var record = nextRecords[id];
                if (string.IsNullOrWhiteSpace(record.previousStableVersion))
                {
                    throw new InvalidOperationException($"资源包 {record.packageName} 没有可回滚版本。");
                }

                RememberPreviousGroup(nextRecords);
                var failedVersion = record.currentVersion;
                record.currentVersion = record.previousStableVersion;
                record.previousStableVersion = failedVersion;
                SaveToDisk(nextRecords);
                records = nextRecords;
            }
        }

        internal bool IsProtected(ResourcePackageId id, string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return false;
            }

            lock (gate)
            {
                var record = records[id];
                return string.Equals(record.currentVersion, version, StringComparison.Ordinal)
                    || string.Equals(record.previousStableVersion, version, StringComparison.Ordinal)
                    || string.Equals(record.previousGroupVersion, version, StringComparison.Ordinal);
            }
        }

        PackageVersionSnapshot IPackageVersionReader.Get(ResourcePackageId id)
        {
            PackageVersionRecord record = Get(id);
            return new PackageVersionSnapshot(
                record.packageName,
                record.currentVersion,
                record.previousStableVersion);
        }

        bool IPackageVersionReader.IsProtected(ResourcePackageId id, string version)
        {
            return IsProtected(id, version);
        }

        internal PackageVersionLedgerTransactionSnapshot CaptureTransactionSnapshot()
        {
            lock (gate)
            {
                bool exists = !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath);
                byte[] bytes = exists ? File.ReadAllBytes(filePath) : Array.Empty<byte>();
                return new PackageVersionLedgerTransactionSnapshot(
                    CloneRecordsUnsafe(records),
                    exists,
                    bytes);
            }
        }

        internal void RestoreTransactionSnapshot(
            PackageVersionLedgerTransactionSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            lock (gate)
            {
                records = CloneRecordsUnsafe(snapshot.Records);
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    return;
                }

                if (snapshot.FileExisted)
                {
                    string directory = Path.GetDirectoryName(filePath);
                    if (string.IsNullOrWhiteSpace(directory))
                    {
                        throw new InvalidOperationException("资源版本账本缺少父目录，不能精确恢复。");
                    }

                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(filePath, snapshot.FileBytes);
                    return;
                }

                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
        }

        private void RememberPreviousGroup(Dictionary<ResourcePackageId, PackageVersionRecord> nextRecords)
        {
            foreach (var pair in records)
            {
                nextRecords[pair.Key].previousGroupVersion = pair.Value.currentVersion;
            }
        }

        private static void ValidateVersion(string version)
        {
            ResourcePackageVersionContract.RequireSafe(version, nameof(version));
        }

        private void LoadFromDisk()
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var document = JsonUtility.FromJson<PackageVersionLedgerDocument>(json);
            if (document == null
                || document.schemaVersion != 1
                || document.packages == null
                || document.packages.Length != ResourcePackageCatalog.OrderedIds.Count)
            {
                throw new InvalidDataException("资源版本账本格式无效。");
            }

            var loaded = CreateDefaultRecords();
            var found = new HashSet<ResourcePackageId>();
            try
            {
                for (var index = 0; index < document.packages.Length; index++)
                {
                    var source = document.packages[index]
                        ?? throw new InvalidDataException("资源版本账本包含空包记录。");
                    var id = ResourcePackageCatalog.ParsePackageName(source.packageName);
                    if (!found.Add(id))
                    {
                        throw new InvalidDataException(
                            $"资源版本账本包含重复资源包：{source.packageName}。");
                    }

                    loaded[id] = new PackageVersionRecord
                    {
                        packageName = ResourcePackageCatalog.GetPackageName(id),
                        currentVersion = ResourcePackageVersionContract.NormalizeOptional(
                            source.currentVersion,
                            nameof(source.currentVersion)),
                        previousStableVersion = ResourcePackageVersionContract.NormalizeOptional(
                            source.previousStableVersion,
                            nameof(source.previousStableVersion)),
                        previousGroupVersion = ResourcePackageVersionContract.NormalizeOptional(
                            source.previousGroupVersion,
                            nameof(source.previousGroupVersion)),
                    };
                }
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("资源版本账本包含不安全的包名或版本。", exception);
            }

            if (found.Count != ResourcePackageCatalog.OrderedIds.Count)
            {
                throw new InvalidDataException("资源版本账本没有完整包含六个资源包。");
            }

            records = loaded;
        }

        private void SaveToDisk(
            IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> sourceRecords)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            var directory = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("资源版本账本必须位于明确目录中。");
            }

            Directory.CreateDirectory(directory);
            var document = new PackageVersionLedgerDocument
            {
                packages = SnapshotUnsafe(sourceRecords),
            };
            var json = JsonUtility.ToJson(document, true) + Environment.NewLine;
            var temporaryPath = filePath + ".tmp";
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));

            if (File.Exists(filePath))
            {
                var backupPath = filePath + ".bak";
                File.Replace(temporaryPath, filePath, backupPath, true);
                if (File.Exists(backupPath))
                {
                    TryDeleteBackup(backupPath);
                }
            }
            else
            {
                File.Move(temporaryPath, filePath);
            }
        }

        private static Dictionary<ResourcePackageId, PackageVersionRecord> CreateDefaultRecords()
        {
            var result = new Dictionary<ResourcePackageId, PackageVersionRecord>();
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                result[id] = new PackageVersionRecord
                {
                    packageName = ResourcePackageCatalog.GetPackageName(id),
                };
            }

            return result;
        }

        private static Dictionary<ResourcePackageId, PackageVersionRecord> CloneRecordsUnsafe(
            IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> sourceRecords)
        {
            var result = new Dictionary<ResourcePackageId, PackageVersionRecord>(
                ResourcePackageCatalog.OrderedIds.Count);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                result[id] = sourceRecords[id].Clone();
            }

            return result;
        }

        private static PackageVersionRecord[] SnapshotUnsafe(
            IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> sourceRecords)
        {
            var result = new PackageVersionRecord[ResourcePackageCatalog.OrderedIds.Count];
            for (var index = 0; index < result.Length; index++)
            {
                result[index] = sourceRecords[ResourcePackageCatalog.OrderedIds[index]].Clone();
            }

            return result;
        }

        private static void TryDeleteBackup(string backupPath)
        {
            try
            {
                File.Delete(backupPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
