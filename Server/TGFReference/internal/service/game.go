package service

import (
	"context"
	"sync/atomic"
	"time"

	"example.com/tgf/framework-server/internal/api"
	"example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/thkhxm/tgf/v2/rpc"
	"google.golang.org/protobuf/proto"
)

const (
	gameModuleVersion      = "1.0.0"
	maxEchoRequestIDLength = 128
	maxEchoPayloadLength   = 64 * 1024
	maxPushRequestIDLength = 128
	maxPushContentLength   = 1024
)

type pushToCurrentUserFunc func(context.Context, string, proto.Message) error

// GameService 实现已鉴权请求响应与服务器推送基线。
type GameService struct {
	rpc.Module
	now          clockFunc
	push         pushToCurrentUserFunc
	pushSequence atomic.Uint64
}

// NewGameService 创建生产用游戏协议服务。
func NewGameService() *GameService {
	return newGameService(time.Now, rpc.SendToGateSync)
}

func newGameService(now clockFunc, push pushToCurrentUserFunc) *GameService {
	return &GameService{
		Module: rpc.Module{Name: "game", Version: gameModuleVersion},
		now:    now,
		push:   push,
	}
}

// Startup 仅在服务依赖完整时声明可服务。
func (service *GameService) Startup() (bool, error) {
	return service.now != nil && service.push != nil, nil
}

// Echo 原样返回受限大小的请求载荷。
func (service *GameService) Echo(
	_ context.Context,
	args *rpc.Args[*protocolpb.EchoRequest],
	reply *rpc.Reply[*protocolpb.EchoResponse],
) error {
	request := args.GetData()
	if request == nil || request.RequestId == "" || len(request.RequestId) > maxEchoRequestIDLength || len(request.Payload) > maxEchoPayloadLength {
		response := &protocolpb.EchoResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT, "回显参数不合法")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT)
	}
	response := &protocolpb.EchoResponse{
		Result:       newResult(protocolpb.ErrorCode_ERROR_CODE_OK, ""),
		RequestId:    request.RequestId,
		Payload:      append([]byte(nil), request.Payload...),
		ServerUnixMs: service.now().UnixMilli(),
	}
	return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_OK)
}

// RequestPush 向当前已登录用户发送一次可验证推送。
func (service *GameService) RequestPush(
	ctx context.Context,
	args *rpc.Args[*protocolpb.RequestPushRequest],
	reply *rpc.Reply[*protocolpb.RequestPushResponse],
) error {
	request := args.GetData()
	if request == nil || request.ClientRequestId == "" || len(request.ClientRequestId) > maxPushRequestIDLength ||
		request.Content == "" || len(request.Content) > maxPushContentLength {
		response := &protocolpb.RequestPushResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT, "推送参数不合法")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT)
	}
	if rpc.GetUserId(ctx) == "" {
		response := &protocolpb.RequestPushResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_UNAUTHENTICATED, "当前连接尚未登录")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_UNAUTHENTICATED)
	}

	sequence := service.pushSequence.Add(1)
	push := &protocolpb.NotificationPush{
		Sequence:     sequence,
		Content:      request.Content,
		ServerUnixMs: service.now().UnixMilli(),
	}
	if err := service.push(ctx, api.RouteGameNotificationPush, push); err != nil {
		response := &protocolpb.RequestPushResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_INTERNAL, "推送发送失败")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INTERNAL)
	}

	response := &protocolpb.RequestPushResponse{
		Result:          newResult(protocolpb.ErrorCode_ERROR_CODE_OK, ""),
		ClientRequestId: request.ClientRequestId,
		PushSequence:    sequence,
	}
	return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_OK)
}
