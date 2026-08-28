using System;
using System.Collections.Generic;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// YooAsset 包版本会参与清单文件名和缓存路径，必须是单一、可移植且无路径语义的安全段。
    /// </summary>
    public static class ResourcePackageVersionContract
    {
        public const int MaximumLength = 128;

        public static string RequireSafe(string value, string parameterName = "version")
        {
            parameterName = string.IsNullOrWhiteSpace(parameterName)
                ? "version"
                : parameterName;
            if (string.IsNullOrEmpty(value)
                || value.Length > MaximumLength
                || !IsAsciiAlphaNumeric(value[0])
                || !IsAsciiAlphaNumeric(value[value.Length - 1]))
            {
                throw new ArgumentException(
                    "资源包版本必须为 1 至 128 位，且首尾必须是 ASCII 字母或数字。",
                    parameterName);
            }

            for (var index = 1; index < value.Length - 1; index++)
            {
                var character = value[index];
                if (!IsAsciiAlphaNumeric(character)
                    && character != '.'
                    && character != '_'
                    && character != '-')
                {
                    throw new ArgumentException(
                        "资源包版本只能包含 ASCII 字母、数字、点、下划线和连字符，禁止路径与空白字符。",
                        parameterName);
                }
            }

            if (IsWindowsReservedDeviceName(value))
            {
                throw new ArgumentException(
                    $"资源包版本不能使用 Windows 设备保留名：{value}。",
                    parameterName);
            }

            return value;
        }

        public static string NormalizeOptional(string value, string parameterName = "version")
        {
            return string.IsNullOrEmpty(value)
                ? string.Empty
                : RequireSafe(value, parameterName);
        }

        private static bool IsAsciiAlphaNumeric(char value)
        {
            return (value >= '0' && value <= '9')
                || (value >= 'A' && value <= 'Z')
                || (value >= 'a' && value <= 'z');
        }

        private static bool IsWindowsReservedDeviceName(string value)
        {
            var dotIndex = value.IndexOf('.');
            var stem = dotIndex < 0 ? value : value.Substring(0, dotIndex);
            if (string.Equals(stem, "CON", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stem, "PRN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stem, "AUX", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stem, "NUL", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return stem.Length == 4
                && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && stem[3] >= '1'
                && stem[3] <= '9';
        }
    }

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
            Version = ResourcePackageVersionContract.NormalizeOptional(
                version,
                nameof(version));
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
