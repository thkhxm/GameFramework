using System;

namespace TGF.Game.Contracts
{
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
