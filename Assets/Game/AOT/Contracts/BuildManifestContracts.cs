using System;
using System.IO;
using System.Net;

namespace TGF.Game.Contracts
{
    /// <summary>限定 Windows 开发 Host 使用的本机资源根与网关。</summary>
    public static class DevelopmentHostProfile
    {
        public const string Id = "development-windows-host";

        public static void ValidateEndpoints(string primary, string fallback, string server)
        {
            RequireResourceUrl(primary);
            if (!string.IsNullOrEmpty(fallback))
            {
                RequireResourceUrl(fallback);
            }
            if (!Uri.TryCreate(server, UriKind.Absolute, out var endpoint) || !IsServerEndpoint(endpoint))
            {
                throw new InvalidDataException("Windows 开发 Host 必须使用本机回环 ws/wss 服务端点。");
            }
        }

        public static void RequireResourceUrl(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https") || !IsLoopback(uri))
            {
                throw new InvalidDataException("Windows 开发 Host 必须使用本机回环 http/https 资源根。");
            }
        }

        public static bool IsServerEndpoint(Uri uri)
        {
            return (uri.Scheme == "ws" || uri.Scheme == "wss") && IsLoopback(uri);
        }

        private static bool IsLoopback(Uri uri)
        {
            return uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
                (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                 (IPAddress.TryParse(uri.IdnHost, out var address) && IPAddress.IsLoopback(address)));
        }
    }

    /// <summary>
    /// Player、资源包、代码包、配置与协议共同使用的发布身份清单。
    /// 字段顺序属于摘要协议，调整时必须提升 schemaVersion。
    /// </summary>
    [Serializable]
    public sealed class BuildManifestDocument
    {
        public int schemaVersion;
        public string appVersion = string.Empty;
        public string buildNumber = string.Empty;
        public string unityVersion = string.Empty;
        public string profileId = string.Empty;
        public string target = string.Empty;
        public string resourceMode = string.Empty;
        public string primaryResourceUrl = string.Empty;
        public string fallbackResourceUrl = string.Empty;
        public string serverEnvironment = string.Empty;
        public string serverEndpoint = string.Empty;
        public string logLevel = string.Empty;
        public string channel = string.Empty;
        public string sdkSelectionId = string.Empty;
        public string sdkGraphSha256 = string.Empty;
        public string packagesManifestSha256 = string.Empty;
        public string packagesLockSha256 = string.Empty;
        public string[] sdkCapabilityIds = Array.Empty<string>();
        public string[] sdkProviderIds = Array.Empty<string>();
        public string resourceVersion = string.Empty;
        public string codeVersion = string.Empty;
        public string configVersion = string.Empty;
        public string configContentSha256 = string.Empty;
        public int protocolVersion;
        public string protocolManifestSha256 = string.Empty;
        public string sourceRevision = string.Empty;
        public string generatedAtUtc = string.Empty;
        public string manifestSha256 = string.Empty;
    }
}
