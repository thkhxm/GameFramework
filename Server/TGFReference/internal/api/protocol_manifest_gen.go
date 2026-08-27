// 由协议生成器生成，请勿手工修改。
package api

const (
	ProtocolVersion                      uint32 = 1
	MinimumCompatibleProtocolVersion     uint32 = 1
	TGFVersion                                  = "v2.2.0"
	ProtocolSchemaSHA256                        = "66af892ebadb8c1179fdae801e2d1bb2147620c3c8255e974689451e002a964b"
	ProtocolDescriptorSHA256                    = "7ecd86a418d3431564965d8797c1dbcf5a5d3143d9190ee9d737b73168374062"
	ProtocolManifestSHA256                      = "0636218a08a20b71f3c492e6e9b867458a986268a1bc04f30853fe1dda09113a"
	GatewayWebSocketPort                        = "8082"
	GatewayWebSocketPath                        = "/ws"
	HeartbeatIntervalMilliseconds        uint32 = 5000
	HeartbeatTimeoutMilliseconds         uint32 = 15000
	RouteSessionHandshake                       = "session.Handshake"
	MessageIDSessionHandshakeRequest     uint32 = 1001
	MessageIDSessionHandshakeResponse    uint32 = 1002
	RouteSessionAuthenticate                    = "session.Authenticate"
	MessageIDSessionAuthenticateRequest  uint32 = 1011
	MessageIDSessionAuthenticateResponse uint32 = 1012
	RouteSessionHeartbeat                       = "session.Heartbeat"
	MessageIDSessionHeartbeatRequest     uint32 = 1021
	MessageIDSessionHeartbeatResponse    uint32 = 1022
	RouteGameEcho                               = "game.Echo"
	MessageIDGameEchoRequest             uint32 = 2001
	MessageIDGameEchoResponse            uint32 = 2002
	RouteGameRequestPush                        = "game.RequestPush"
	MessageIDGameRequestPushRequest      uint32 = 2011
	MessageIDGameRequestPushResponse     uint32 = 2012
	RouteGameNotificationPush                   = "game.NotificationPush"
	MessageIDGameNotificationPush        uint32 = 3001
)
