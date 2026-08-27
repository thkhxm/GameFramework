using System;
using System.Collections.Generic;
using System.IO;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 仅清理显式版本目录，并强制保留当前与上一稳定版本。
    /// </summary>
    public sealed class PackageCacheRetentionPolicy
    {
        private readonly IPackageVersionReader ledger;

        public PackageCacheRetentionPolicy(IPackageVersionReader ledger)
        {
            this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        }

        public IReadOnlyList<string> GetDeletableVersions(
            ResourcePackageId id,
            IEnumerable<string> cachedVersions)
        {
            if (cachedVersions == null)
            {
                throw new ArgumentNullException(nameof(cachedVersions));
            }

            var result = new List<string>();
            foreach (var version in cachedVersions)
            {
                if (!string.IsNullOrWhiteSpace(version) && !ledger.IsProtected(id, version))
                {
                    result.Add(version);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        public IReadOnlyList<string> PruneVersionDirectories(
            ResourcePackageId id,
            string packageCacheRoot)
        {
            if (string.IsNullOrWhiteSpace(packageCacheRoot))
            {
                throw new ArgumentException("包缓存根目录不能为空。", nameof(packageCacheRoot));
            }

            var root = Path.GetFullPath(packageCacheRoot);
            if (!Directory.Exists(root))
            {
                return Array.Empty<string>();
            }

            var directories = Directory.GetDirectories(root);
            var versions = new List<string>(directories.Length);
            for (var index = 0; index < directories.Length; index++)
            {
                versions.Add(Path.GetFileName(directories[index]));
            }

            var deletable = GetDeletableVersions(id, versions);
            var deleted = new List<string>(deletable.Count);
            for (var index = 0; index < deletable.Count; index++)
            {
                var target = Path.GetFullPath(Path.Combine(root, deletable[index]));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"拒绝清理包缓存根目录之外的路径：{target}。");
                }

                Directory.Delete(target, true);
                deleted.Add(deletable[index]);
            }

            return deleted;
        }
    }
}
