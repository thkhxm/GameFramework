using System;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 资源下载计划的稳定快照。
    /// </summary>
    public sealed class ResourceDownloadPlan
    {
        public ResourceDownloadPlan(string packageName, string version, int fileCount, long totalBytes)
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
        }

        public string PackageName { get; }

        public string Version { get; }

        public int FileCount { get; }

        public long TotalBytes { get; }

        public bool IsEmpty => FileCount == 0 && TotalBytes == 0;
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
