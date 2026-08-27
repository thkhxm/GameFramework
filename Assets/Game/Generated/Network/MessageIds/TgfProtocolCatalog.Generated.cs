// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。
// 唯一事实源：Server/TGFReference/protocol/ProtocolManifest.json。
namespace TGF.Game.Network.Contracts
{
    public static class TgfProtocolMessageIds
    {
        public const int SessionHandshakeRequest = 1001;
        public const int SessionHandshakeResponse = 1002;
        public const int SessionAuthenticateRequest = 1011;
        public const int SessionAuthenticateResponse = 1012;
        public const int SessionHeartbeatRequest = 1021;
        public const int SessionHeartbeatResponse = 1022;
        public const int GameEchoRequest = 2001;
        public const int GameEchoResponse = 2002;
        public const int GameRequestPushRequest = 2011;
        public const int GameRequestPushResponse = 2012;
        public const int GameNotificationPush = 3001;
    }

    public static class TgfProtocolCatalog
    {
        public static readonly TgfRequestRoute SessionHandshake = new TgfRequestRoute("session.Handshake", TgfProtocolMessageIds.SessionHandshakeRequest, TgfProtocolMessageIds.SessionHandshakeResponse, false);
        public static readonly TgfRequestRoute SessionAuthenticate = new TgfRequestRoute("session.Authenticate", TgfProtocolMessageIds.SessionAuthenticateRequest, TgfProtocolMessageIds.SessionAuthenticateResponse, false);
        public static readonly TgfRequestRoute SessionHeartbeat = new TgfRequestRoute("session.Heartbeat", TgfProtocolMessageIds.SessionHeartbeatRequest, TgfProtocolMessageIds.SessionHeartbeatResponse, false);
        public static readonly TgfRequestRoute GameEcho = new TgfRequestRoute("game.Echo", TgfProtocolMessageIds.GameEchoRequest, TgfProtocolMessageIds.GameEchoResponse, true);
        public static readonly TgfRequestRoute GameRequestPush = new TgfRequestRoute("game.RequestPush", TgfProtocolMessageIds.GameRequestPushRequest, TgfProtocolMessageIds.GameRequestPushResponse, true);
        public static readonly TgfPushRoute GameNotificationPush = new TgfPushRoute("game.NotificationPush", TgfProtocolMessageIds.GameNotificationPush, true);
    }
}
