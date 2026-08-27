// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。
// 唯一事实源：Server/TGFReference/protocol/ProtocolManifest.json。
namespace TGF.Game.Network.Contracts
{
    public static class TgfProtocolErrorCodes
    {
        public const int Ok = 0;
        public const int ProtocolVersionUnsupported = 1001;
        public const int ManifestMismatch = 1002;
        public const int InvalidArgument = 1003;
        public const int AuthenticationFailed = 1101;
        public const int Unauthenticated = 1102;
        public const int NotFound = 1404;
        public const int Internal = 1500;
        public const int TgfGateBusy = -429;
    }
}
