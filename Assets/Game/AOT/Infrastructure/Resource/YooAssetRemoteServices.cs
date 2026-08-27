using System;
using YooAsset;

namespace TGF.Game.Resource
{
    public sealed class YooAssetRemoteServices : IRemoteServices
    {
        private readonly string primaryRoot;
        private readonly string fallbackRoot;
        private readonly string builtInRoot;
        private readonly string builtInHashFileName;
        private readonly string builtInManifestFileName;

        public YooAssetRemoteServices(
            string primaryRoot,
            string fallbackRoot,
            string packageName = "",
            string builtInVersion = "",
            string builtInRoot = "")
        {
            if (string.IsNullOrWhiteSpace(primaryRoot))
            {
                throw new ArgumentException("主远端资源地址不能为空。", nameof(primaryRoot));
            }

            this.primaryRoot = primaryRoot.TrimEnd('/');
            this.fallbackRoot = string.IsNullOrWhiteSpace(fallbackRoot)
                ? this.primaryRoot
                : fallbackRoot.TrimEnd('/');

            var hasBuiltInMapping = !string.IsNullOrWhiteSpace(packageName)
                || !string.IsNullOrWhiteSpace(builtInVersion)
                || !string.IsNullOrWhiteSpace(builtInRoot);
            if (!hasBuiltInMapping)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(packageName)
                || string.IsNullOrWhiteSpace(builtInVersion)
                || string.IsNullOrWhiteSpace(builtInRoot))
            {
                throw new ArgumentException("Web 内置清单映射必须同时提供包名、版本和根地址。");
            }

            this.builtInRoot = builtInRoot.TrimEnd('/');
            builtInHashFileName = YooAssetSettingsData.GetPackageHashFileName(
                packageName,
                builtInVersion);
            builtInManifestFileName = YooAssetSettingsData.GetManifestBinaryFileName(
                packageName,
                builtInVersion);
        }

        string IRemoteServices.GetRemoteMainURL(string fileName) =>
            ResolveUrl(primaryRoot, fileName);

        string IRemoteServices.GetRemoteFallbackURL(string fileName) =>
            ResolveUrl(fallbackRoot, fileName);

        private string ResolveUrl(string remoteRoot, string fileName)
        {
            var normalized = fileName.TrimStart('/');
            if (!string.IsNullOrWhiteSpace(builtInRoot)
                && (string.Equals(
                        normalized,
                        builtInHashFileName,
                        StringComparison.Ordinal)
                    || string.Equals(
                        normalized,
                        builtInManifestFileName,
                        StringComparison.Ordinal)))
            {
                return $"{builtInRoot}/{normalized}";
            }

            return $"{remoteRoot}/{normalized}";
        }
    }
}
