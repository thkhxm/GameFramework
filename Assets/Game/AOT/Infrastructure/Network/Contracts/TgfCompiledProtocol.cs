namespace TGF.Game.Network.Contracts
{
    /// <summary>
    /// 构建和握手共用的编译期协议身份。产品同步时在同一 AOT 程序集中生成选择方法。
    /// </summary>
    public sealed partial class TgfCompiledProtocol
    {
        public static TgfCompiledProtocol Current { get; } = Select();
        public int ProtocolVersion { get; }
        public int MinimumCompatibleProtocolVersion { get; }
        public string ManifestSha256 { get; }
        public string TgfVersion { get; }
        public int HeartbeatIntervalMilliseconds { get; }
        public int HeartbeatTimeoutMilliseconds { get; }
        public string ManifestPath { get; }
        public bool IsProduct { get; }

        private TgfCompiledProtocol(
            int protocolVersion, int minimumCompatibleProtocolVersion, string manifestSha256, string tgfVersion,
            int heartbeatIntervalMilliseconds, int heartbeatTimeoutMilliseconds,
            string manifestPath, bool isProduct)
        {
            ProtocolVersion = protocolVersion;
            MinimumCompatibleProtocolVersion = minimumCompatibleProtocolVersion;
            ManifestSha256 = manifestSha256;
            TgfVersion = tgfVersion;
            HeartbeatIntervalMilliseconds = heartbeatIntervalMilliseconds;
            HeartbeatTimeoutMilliseconds = heartbeatTimeoutMilliseconds;
            ManifestPath = manifestPath;
            IsProduct = isProduct;
        }

        private static TgfCompiledProtocol Select()
        {
            TgfCompiledProtocol product = null;
            SelectProduct(ref product);
            return product ?? new TgfCompiledProtocol(
                TgfProtocolFacts.ProtocolVersion, TgfProtocolFacts.MinimumCompatibleProtocolVersion,
                TgfProtocolFacts.ManifestSha256,
                TgfProtocolFacts.TgfVersion, TgfProtocolFacts.HeartbeatIntervalMilliseconds,
                TgfProtocolFacts.HeartbeatTimeoutMilliseconds,
                "Server/TGFReference/protocol/ProtocolManifest.json", false);
        }

        static partial void SelectProduct(ref TgfCompiledProtocol active);
    }
}
