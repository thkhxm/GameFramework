namespace TGF.Game.Network.Transport
{
    public static class TgfWebSocketTransportFactory
    {
        public static ITgfWebSocketTransport CreateDefault()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebGlWebSocketTransport();
#else
            return new ClientWebSocketTransport();
#endif
        }
    }
}
