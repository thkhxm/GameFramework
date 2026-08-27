// Package app 负责参考服务器的唯一装配入口。
package app

import (
	"example.com/tgf/framework-server/internal/api"
	"example.com/tgf/framework-server/internal/service"
	"github.com/thkhxm/tgf/v2"
	"github.com/thkhxm/tgf/v2/rpc"
)

// NewServer 创建单进程 WebSocket 参考服务器。
func NewServer() *rpc.Server {
	return rpc.NewRPCServer().
		WithSingleProcess().
		WithCache(tgf.CacheModuleClose).
		WithWhiteService(api.RouteSessionHandshake).
		WithWhiteService(api.RouteSessionAuthenticate).
		WithWhiteService(api.RouteSessionHeartbeat).
		WithGatewayOptions(rpc.GatewayOptions{
			TCPPort: api.GatewayWebSocketPort,
			WSPath:  api.GatewayWebSocketPath,
		}).
		WithService(service.NewSessionService()).
		WithService(service.NewGameService())
}
