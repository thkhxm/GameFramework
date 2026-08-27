package service

import (
	"bytes"
	"context"
	"errors"
	"testing"
	"time"

	"example.com/tgf/framework-server/internal/api"
	"example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/thkhxm/tgf/v2/rpc"
	"google.golang.org/protobuf/proto"
	"google.golang.org/protobuf/reflect/protoreflect"
)

var fixedTestTime = time.UnixMilli(1_800_000_000_123)

func newArgs[T protoreflect.ProtoMessage](testingContext *testing.T, message T) *rpc.Args[T] {
	testingContext.Helper()
	data, err := proto.Marshal(message)
	if err != nil {
		testingContext.Fatalf("编码请求失败：%v", err)
	}
	return &rpc.Args[T]{ByteData: data}
}

func decodeReply[T protoreflect.ProtoMessage](testingContext *testing.T, reply *rpc.Reply[T], target T) {
	testingContext.Helper()
	if err := proto.Unmarshal(reply.ByteData, target); err != nil {
		testingContext.Fatalf("解码响应失败：%v", err)
	}
}

func TestSessionHandshakeSuccess(t *testing.T) {
	service := newSessionService(nil, func() time.Time { return fixedTestTime })
	service.login = func(context.Context, *rpc.LoginReq) (*rpc.LoginRes, error) {
		return nil, errors.New("本用例不应登录")
	}
	reply := &rpc.Reply[*protocolpb.HandshakeResponse]{}
	request := &protocolpb.HandshakeRequest{
		ProtocolVersion: api.ProtocolVersion,
		ClientBuild:     "stage6-test",
		Platform:        "windows",
		ManifestSha256:  api.ProtocolManifestSHA256,
		ClientNonce:     []byte("nonce"),
	}
	if err := service.Handshake(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("握手失败：%v", err)
	}
	response := &protocolpb.HandshakeResponse{}
	decodeReply(t, reply, response)
	if reply.Code != 0 || response.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK {
		t.Fatalf("握手错误码异常：reply=%d payload=%d", reply.Code, response.Result.GetCode())
	}
	if response.ManifestSha256 != api.ProtocolManifestSHA256 || response.ServerUnixMs != fixedTestTime.UnixMilli() {
		t.Fatalf("握手响应基线异常：%+v", response)
	}
	if !bytes.Equal(response.ClientNonce, request.ClientNonce) {
		t.Fatalf("握手随机数未原样返回：%q", response.ClientNonce)
	}
}

func TestSessionHandshakeRejectsManifestMismatch(t *testing.T) {
	service := newSessionService(func(context.Context, *rpc.LoginReq) (*rpc.LoginRes, error) { return nil, nil }, func() time.Time { return fixedTestTime })
	reply := &rpc.Reply[*protocolpb.HandshakeResponse]{}
	request := &protocolpb.HandshakeRequest{ProtocolVersion: api.ProtocolVersion, ManifestSha256: "deadbeef"}
	if err := service.Handshake(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("握手处理失败：%v", err)
	}
	response := &protocolpb.HandshakeResponse{}
	decodeReply(t, reply, response)
	want := int32(protocolpb.ErrorCode_ERROR_CODE_MANIFEST_MISMATCH)
	if reply.Code != want || int32(response.Result.GetCode()) != want {
		t.Fatalf("清单不一致错误码异常：reply=%d payload=%d", reply.Code, response.Result.GetCode())
	}
}

func TestSessionAuthenticateDoesNotExposeUpstreamError(t *testing.T) {
	service := newSessionService(
		func(context.Context, *rpc.LoginReq) (*rpc.LoginRes, error) {
			return nil, errors.New("上游敏感错误：token=禁止泄露")
		},
		func() time.Time { return fixedTestTime },
	)
	reply := &rpc.Reply[*protocolpb.AuthenticateResponse]{}
	request := &protocolpb.AuthenticateRequest{UserId: "user-1", LoginToken: "opaque-token"}
	if err := service.Authenticate(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("鉴权处理失败：%v", err)
	}
	response := &protocolpb.AuthenticateResponse{}
	decodeReply(t, reply, response)
	if response.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_AUTHENTICATION_FAILED {
		t.Fatalf("鉴权错误码异常：%d", response.Result.GetCode())
	}
	if response.Result.GetMessage() != "登录凭据无效或已过期" {
		t.Fatalf("鉴权响应泄露上游细节：%q", response.Result.GetMessage())
	}
}

func TestSessionAuthenticateForwardsResumeToken(t *testing.T) {
	var captured *rpc.LoginReq
	service := newSessionService(
		func(_ context.Context, request *rpc.LoginReq) (*rpc.LoginRes, error) {
			captured = request
			return &rpc.LoginRes{ResumeToken: "next-resume-token"}, nil
		},
		func() time.Time { return fixedTestTime },
	)
	reply := &rpc.Reply[*protocolpb.AuthenticateResponse]{}
	request := &protocolpb.AuthenticateRequest{UserId: "user-1", LoginToken: "login-token", ResumeToken: "old-resume-token"}
	if err := service.Authenticate(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("鉴权处理失败：%v", err)
	}
	response := &protocolpb.AuthenticateResponse{}
	decodeReply(t, reply, response)
	if reply.Code != 0 || response.ResumeToken != "next-resume-token" {
		t.Fatalf("鉴权成功响应异常：reply=%d response=%+v", reply.Code, response)
	}
	if captured == nil || captured.UserId != request.UserId || captured.Token != request.LoginToken || captured.ResumeToken != request.ResumeToken {
		t.Fatalf("网关登录参数未完整转发：%+v", captured)
	}
}

func TestSessionHeartbeatRoundTrip(t *testing.T) {
	service := newSessionService(func(context.Context, *rpc.LoginReq) (*rpc.LoginRes, error) { return nil, nil }, func() time.Time { return fixedTestTime })
	reply := &rpc.Reply[*protocolpb.HeartbeatResponse]{}
	request := &protocolpb.HeartbeatRequest{Sequence: 7, ClientUnixMs: 1234}
	if err := service.Heartbeat(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("心跳处理失败：%v", err)
	}
	response := &protocolpb.HeartbeatResponse{}
	decodeReply(t, reply, response)
	if response.Sequence != request.Sequence || response.ClientUnixMs != request.ClientUnixMs || response.ServerUnixMs != fixedTestTime.UnixMilli() {
		t.Fatalf("心跳响应异常：%+v", response)
	}
}

func TestGameEchoRoundTrip(t *testing.T) {
	service := newGameService(func() time.Time { return fixedTestTime }, func(context.Context, string, proto.Message) error { return nil })
	reply := &rpc.Reply[*protocolpb.EchoResponse]{}
	request := &protocolpb.EchoRequest{RequestId: "echo-1", Payload: []byte("payload")}
	if err := service.Echo(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("回显处理失败：%v", err)
	}
	response := &protocolpb.EchoResponse{}
	decodeReply(t, reply, response)
	if reply.Code != 0 || response.RequestId != request.RequestId || !bytes.Equal(response.Payload, request.Payload) {
		t.Fatalf("回显响应异常：reply=%d response=%+v", reply.Code, response)
	}
}

func TestGameRequestPushUsesCurrentUserRoute(t *testing.T) {
	var capturedRoute string
	var capturedPush *protocolpb.NotificationPush
	service := newGameService(
		func() time.Time { return fixedTestTime },
		func(_ context.Context, route string, message proto.Message) error {
			capturedRoute = route
			capturedPush = message.(*protocolpb.NotificationPush)
			return nil
		},
	)
	reply := &rpc.Reply[*protocolpb.RequestPushResponse]{}
	request := &protocolpb.RequestPushRequest{ClientRequestId: "push-1", Content: "通知内容"}
	if err := service.RequestPush(rpc.NewUserRPCContext("user-1"), newArgs(t, request), reply); err != nil {
		t.Fatalf("推送请求处理失败：%v", err)
	}
	response := &protocolpb.RequestPushResponse{}
	decodeReply(t, reply, response)
	if reply.Code != 0 || response.PushSequence != 1 || capturedRoute != api.RouteGameNotificationPush {
		t.Fatalf("推送响应或路由异常：reply=%d response=%+v route=%q", reply.Code, response, capturedRoute)
	}
	if capturedPush == nil || capturedPush.Sequence != response.PushSequence || capturedPush.Content != request.Content {
		t.Fatalf("推送载荷异常：%+v", capturedPush)
	}
}

func TestGameRequestPushRejectsAnonymousContext(t *testing.T) {
	service := newGameService(func() time.Time { return fixedTestTime }, func(context.Context, string, proto.Message) error { return nil })
	reply := &rpc.Reply[*protocolpb.RequestPushResponse]{}
	request := &protocolpb.RequestPushRequest{ClientRequestId: "push-1", Content: "通知内容"}
	if err := service.RequestPush(context.Background(), newArgs(t, request), reply); err != nil {
		t.Fatalf("匿名推送请求处理失败：%v", err)
	}
	if reply.Code != int32(protocolpb.ErrorCode_ERROR_CODE_UNAUTHENTICATED) {
		t.Fatalf("匿名推送错误码异常：%d", reply.Code)
	}
}
