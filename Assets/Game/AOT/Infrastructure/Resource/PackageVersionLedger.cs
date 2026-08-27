using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace TGF.Game.Resource
{
    [Serializable]
    public sealed class PackageVersionRecord
    {
        public string packageName = string.Empty;
        public string currentVersion = string.Empty;
        public string previousStableVersion = string.Empty;

        public PackageVersionRecord Clone()
        {
            return new PackageVersionRecord
            {
                packageName = packageName,
                currentVersion = currentVersion,
                previousStableVersion = previousStableVersion,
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
    /// 保存每个包的当前与上一稳定版本，批量提交时只产生一次持久化写入。
    /// </summary>
    public sealed class PackageVersionLedger
    {
        private readonly object gate = new object();
        private Dictionary<ResourcePackageId, PackageVersionRecord> records;
        private readonly string filePath;

        public PackageVersionLedger(string filePath = null)
        {
            this.filePath = filePath ?? string.Empty;
            records = CreateDefaultRecords();

            if (!string.IsNullOrWhiteSpace(this.filePath) && File.Exists(this.filePath))
            {
                LoadFromDisk();
            }
        }

        public PackageVersionRecord Get(ResourcePackageId id)
        {
            lock (gate)
            {
                return records[id].Clone();
            }
        }

        public IReadOnlyList<PackageVersionRecord> Snapshot()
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

        public void CommitStable(ResourcePackageId id, string version)
        {
            CommitAtomic(new Dictionary<ResourcePackageId, string> { { id, version } });
        }

        public void CommitAtomic(IReadOnlyDictionary<ResourcePackageId, string> versions)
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
                    if (string.Equals(record.currentVersion, pair.Value, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    record.previousStableVersion = record.currentVersion;
                    record.currentVersion = pair.Value;
                }

                SaveToDisk(nextRecords);
                records = nextRecords;
            }
        }

        public string RequireRollbackVersion(ResourcePackageId id)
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

        public void MarkRollback(ResourcePackageId id)
        {
            lock (gate)
            {
                var nextRecords = CloneRecordsUnsafe(records);
                var record = nextRecords[id];
                if (string.IsNullOrWhiteSpace(record.previousStableVersion))
                {
                    throw new InvalidOperationException($"资源包 {record.packageName} 没有可回滚版本。");
                }

                var failedVersion = record.currentVersion;
                record.currentVersion = record.previousStableVersion;
                record.previousStableVersion = failedVersion;
                SaveToDisk(nextRecords);
                records = nextRecords;
            }
        }

        public bool IsProtected(ResourcePackageId id, string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return false;
            }

            lock (gate)
            {
                var record = records[id];
                return string.Equals(record.currentVersion, version, StringComparison.Ordinal)
                    || string.Equals(record.previousStableVersion, version, StringComparison.Ordinal);
            }
        }

        private static void ValidateVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("资源版本不能为空。", nameof(version));
            }
        }

        private void LoadFromDisk()
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var document = JsonUtility.FromJson<PackageVersionLedgerDocument>(json);
            if (document == null || document.schemaVersion != 1 || document.packages == null)
            {
                throw new InvalidDataException("资源版本账本格式无效。");
            }

            for (var index = 0; index < document.packages.Length; index++)
            {
                var source = document.packages[index];
                var id = ResourcePackageCatalog.ParsePackageName(source.packageName);
                records[id] = source.Clone();
            }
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
