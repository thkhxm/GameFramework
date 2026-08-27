using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 六个 YooAsset 包的强类型标识；枚举值顺序也是确定性构建顺序。
    /// </summary>
    public enum ResourcePackageId
    {
        Bootstrap = 0,
        Code = 1,
        Config = 2,
        Localization = 3,
        Content = 4,
        Platform = 5,
    }

    public readonly struct ResourceLocation : IEquatable<ResourceLocation>
    {
        public ResourceLocation(ResourcePackageId packageId, string address)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("资源地址不能为空。", nameof(address));
            }

            PackageId = packageId;
            Address = address;
        }

        public ResourcePackageId PackageId { get; }

        public string Address { get; }

        public bool Equals(ResourceLocation other)
        {
            return PackageId == other.PackageId
                && string.Equals(Address, other.Address, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => obj is ResourceLocation other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)PackageId * 397) ^ StringComparer.Ordinal.GetHashCode(Address);
            }
        }

        public override string ToString() => $"{ResourcePackageCatalog.GetPrefix(PackageId)}:{Address}";
    }

    public static class ResourcePackageCatalog
    {
        public const string BootstrapPackageName = "BootstrapPackage";
        public const string CodePackageName = "CodePackage";
        public const string ConfigPackageName = "ConfigPackage";
        public const string LocalizationPackageName = "LocalizationPackage";
        public const string ContentPackageName = "ContentPackage";
        public const string PlatformPackageName = "PlatformPackage";

        private static readonly ResourcePackageId[] orderedIds =
        {
            ResourcePackageId.Bootstrap,
            ResourcePackageId.Code,
            ResourcePackageId.Config,
            ResourcePackageId.Localization,
            ResourcePackageId.Content,
            ResourcePackageId.Platform,
        };

        public static IReadOnlyList<ResourcePackageId> OrderedIds => orderedIds;

        public static string GetPackageName(ResourcePackageId id)
        {
            switch (id)
            {
                case ResourcePackageId.Bootstrap:
                    return BootstrapPackageName;
                case ResourcePackageId.Code:
                    return CodePackageName;
                case ResourcePackageId.Config:
                    return ConfigPackageName;
                case ResourcePackageId.Localization:
                    return LocalizationPackageName;
                case ResourcePackageId.Content:
                    return ContentPackageName;
                case ResourcePackageId.Platform:
                    return PlatformPackageName;
                default:
                    throw new ArgumentOutOfRangeException(nameof(id), id, "未知的资源包标识。");
            }
        }

        public static string GetContentDirectory(ResourcePackageId id)
        {
            return $"Assets/Game/Content/{GetPackageName(id)}";
        }

        public static string GetPrefix(ResourcePackageId id)
        {
            switch (id)
            {
                case ResourcePackageId.Bootstrap:
                    return "bootstrap";
                case ResourcePackageId.Code:
                    return "code";
                case ResourcePackageId.Config:
                    return "config";
                case ResourcePackageId.Localization:
                    return "localization";
                case ResourcePackageId.Content:
                    return "content";
                case ResourcePackageId.Platform:
                    return "platform";
                default:
                    throw new ArgumentOutOfRangeException(nameof(id), id, "未知的资源包标识。");
            }
        }

        public static ResourcePackageId ParsePackageName(string packageName)
        {
            for (var index = 0; index < orderedIds.Length; index++)
            {
                var id = orderedIds[index];
                if (string.Equals(GetPackageName(id), packageName, StringComparison.Ordinal))
                {
                    return id;
                }
            }

            throw new ArgumentException($"资源包名称不在六包清单中：{packageName}。", nameof(packageName));
        }

        public static ResourceLocation Route(AssetId id)
        {
            return RouteValue(id.Value, nameof(id));
        }

        public static ResourceLocation Route(SceneId id)
        {
            return RouteValue(id.Value, nameof(id));
        }

        private static ResourceLocation RouteValue(string value, string argumentName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("资源标识不能为空。", argumentName);
            }

            var separator = value.IndexOf(':');
            if (separator <= 0 || separator == value.Length - 1)
            {
                throw new ArgumentException(
                    $"资源标识必须使用“包前缀:地址”格式：{value}。",
                    argumentName);
            }

            var prefix = value.Substring(0, separator);
            var address = value.Substring(separator + 1);
            for (var index = 0; index < orderedIds.Length; index++)
            {
                var id = orderedIds[index];
                if (string.Equals(GetPrefix(id), prefix, StringComparison.Ordinal))
                {
                    return new ResourceLocation(id, address);
                }
            }

            throw new ArgumentException($"未知的资源包前缀：{prefix}。", argumentName);
        }
    }
}
