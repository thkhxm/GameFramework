using System;
using System.Collections.Generic;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 资源下载计划的稳定快照。
    /// </summary>
    public sealed class ResourceDownloadPlan
    {
        public ResourceDownloadPlan(
            string packageName,
            string version,
            int fileCount,
            long totalBytes,
            IEnumerable<string> tags = null)
        {
            if (fileCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(fileCount));
            }

            if (totalBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(totalBytes));
            }

            PackageName = packageName ?? string.Empty;
            Version = version ?? string.Empty;
            FileCount = fileCount;
            TotalBytes = totalBytes;
            Tags = NormalizeTags(tags);
        }

        public string PackageName { get; }

        public string Version { get; }

        public int FileCount { get; }

        public long TotalBytes { get; }

        /// <summary>
        /// 可选 YooAsset 标签筛选；空集合表示下载当前清单的全部缺失文件。
        /// </summary>
        public IReadOnlyList<string> Tags { get; }

        public bool IsEmpty => FileCount == 0 && TotalBytes == 0;

        /// <summary>
        /// 创建仅按标签补齐当前清单缺失文件的下载计划。
        /// 文件数与字节数由 YooAsset 下载器在运行时计算，因此保持为零。
        /// </summary>
        public static ResourceDownloadPlan ForTags(
            string packageName,
            IEnumerable<string> tags,
            string version = "")
        {
            return new ResourceDownloadPlan(packageName, version, 0, 0, tags);
        }

        private static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags)
        {
            if (tags == null)
            {
                return Array.Empty<string>();
            }

            var result = new List<string>();
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                if (string.IsNullOrWhiteSpace(tag) || tag.IndexOf(';') >= 0)
                {
                    throw new ArgumentException("资源下载标签不能为空且不能包含分号。", nameof(tags));
                }

                if (found.Add(tag))
                {
                    result.Add(tag);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }
    }

    /// <summary>
    /// 不向调用方暴露内部存储所有权的配置快照。
    /// </summary>
    public sealed class ConfigSnapshot
    {
        private readonly byte[] data;

        public ConfigSnapshot(ConfigId id, string version, byte[] data)
        {
            Id = id;
            Version = version ?? string.Empty;
            this.data = data == null ? Array.Empty<byte>() : (byte[])data.Clone();
        }

        public ConfigId Id { get; }

        public string Version { get; }

        public byte[] CopyData() => (byte[])data.Clone();
    }
}
