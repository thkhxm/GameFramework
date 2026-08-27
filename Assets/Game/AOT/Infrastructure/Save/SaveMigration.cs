using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Save
{
    /// <summary>
    /// 描述相邻两个存档 schema 之间的确定性迁移。
    /// </summary>
    public interface ISaveMigration
    {
        int FromVersion { get; }

        int ToVersion { get; }

        byte[] Migrate(byte[] payload);
    }

    /// <summary>
    /// 保存并执行连续、无分叉的存档迁移链。
    /// </summary>
    public sealed class SaveMigrationRegistry
    {
        private readonly Dictionary<int, ISaveMigration> migrations =
            new Dictionary<int, ISaveMigration>();

        public int Count => migrations.Count;

        public void Register(ISaveMigration migration)
        {
            if (migration == null)
            {
                throw new ArgumentNullException(nameof(migration));
            }

            if (migration.FromVersion <= 0 || migration.ToVersion != migration.FromVersion + 1)
            {
                throw new ArgumentException("存档迁移必须连接两个相邻的正数 schema 版本。", nameof(migration));
            }

            if (migrations.ContainsKey(migration.FromVersion))
            {
                throw new ArgumentException(
                    $"schema v{migration.FromVersion} 已注册迁移器。",
                    nameof(migration));
            }

            migrations.Add(migration.FromVersion, migration);
        }

        public byte[] Migrate(int fromVersion, int toVersion, byte[] payload)
        {
            if (fromVersion <= 0 || toVersion <= 0 || fromVersion > toVersion)
            {
                throw new ArgumentOutOfRangeException(nameof(fromVersion));
            }

            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            var currentVersion = fromVersion;
            var currentPayload = (byte[])payload.Clone();
            while (currentVersion < toVersion)
            {
                if (!migrations.TryGetValue(currentVersion, out var migration))
                {
                    throw new FrameworkOperationException(
                        "Save.Migrate",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Storage,
                            FrameworkErrorCode.SaveMigrationMissing,
                            $"缺少 schema v{currentVersion} 到 v{currentVersion + 1} 的存档迁移器。"));
                }

                currentPayload = migration.Migrate((byte[])currentPayload.Clone());
                if (currentPayload == null)
                {
                    throw new FrameworkOperationException(
                        "Save.Migrate",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Storage,
                            FrameworkErrorCode.SaveCorrupted,
                            $"schema v{currentVersion} 迁移器返回了空载荷。"));
                }

                currentVersion = migration.ToVersion;
            }

            return (byte[])currentPayload.Clone();
        }
    }
}
