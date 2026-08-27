// protocol-smoke 对本机参考服务器执行真实 WebSocket 协议冒烟。
package main

import (
	"context"
	"errors"
	"fmt"
	"os"
	"strings"
	"sync/atomic"
	"time"

	"example.com/tgf/framework-server/internal/api"
	"example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/gorilla/websocket"
	"github.com/thkhxm/tgf/v2/config"
	"github.com/thkhxm/tgf/v2/rpc"
	"google.golang.org/protobuf/proto"
)

const (
	smokeAddress = "ws://127.0.0.1:8082/ws"
	smokeUserID  = "stage6-smoke-user"
)

type smokeClient struct {
	connection *websocket.Conn
	responses  chan *rpc.WSResponse
	errors     chan error
	pongs      chan string
	nextID     atomic.Int32
	pending    []*rpc.WSResponse
}

func main() {
	if _, err := config.Load(); err != nil {
		fmt.Fprintln(os.Stderr, "加载本地开发配置失败：", err)
		os.Exit(1)
	}
	if err := runSmoke(); err != nil {
		fmt.Fprintln(os.Stderr, "TGF WebSocket 协议冒烟失败：", err)
		os.Exit(1)
	}
	fmt.Println("[TGF_PROTOCOL_SMOKE_READY] Ping/Pong、握手、鉴权、心跳、请求响应和推送均已通过。")
}

func runSmoke() error {
	ctx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
	defer cancel()

	client, err := connectSmokeClient(ctx)
	if err != nil {
		return err
	}
	defer client.connection.Close()

	if err := client.verifyPingPong(ctx); err != nil {
		return err
	}
	mismatchResponse := &protocolpb.HandshakeResponse{}
	if err := client.call(ctx, api.RouteSessionHandshake, &protocolpb.HandshakeRequest{
		ProtocolVersion: api.ProtocolVersion,
		ClientBuild:     "stage6-local-smoke",
		Platform:        "windows",
		ManifestSha256:  "deadbeef",
	}, mismatchResponse); err != nil {
		return fmt.Errorf("清单不一致握手调用失败: %w", err)
	}
	if mismatchResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_MANIFEST_MISMATCH {
		return fmt.Errorf("清单不一致没有被拒绝：%+v", mismatchResponse)
	}
	handshakeResponse := &protocolpb.HandshakeResponse{}
	if err := client.call(ctx, api.RouteSessionHandshake, &protocolpb.HandshakeRequest{
		ProtocolVersion: api.ProtocolVersion,
		ClientBuild:     "stage6-local-smoke",
		Platform:        "windows",
		ManifestSha256:  api.ProtocolManifestSHA256,
		ClientNonce:     []byte("stage6-nonce"),
	}, handshakeResponse); err != nil {
		return fmt.Errorf("握手调用失败: %w", err)
	}
	if handshakeResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK || handshakeResponse.ManifestSha256 != api.ProtocolManifestSHA256 {
		return fmt.Errorf("握手响应不符合清单：%+v", handshakeResponse)
	}

	heartbeatResponse := &protocolpb.HeartbeatResponse{}
	if err := client.call(ctx, api.RouteSessionHeartbeat, &protocolpb.HeartbeatRequest{
		Sequence:     1,
		ClientUnixMs: time.Now().UnixMilli(),
	}, heartbeatResponse); err != nil {
		return fmt.Errorf("应用心跳失败: %w", err)
	}
	if heartbeatResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK || heartbeatResponse.Sequence != 1 {
		return fmt.Errorf("应用心跳响应异常：%+v", heartbeatResponse)
	}

	loginToken, err := rpc.GenerateLoginToken(smokeUserID, 5*time.Minute)
	if err != nil {
		return fmt.Errorf("签发本地短期登录令牌失败: %w", err)
	}
	rejectedAuthentication := &protocolpb.AuthenticateResponse{}
	if err := client.call(ctx, api.RouteSessionAuthenticate, &protocolpb.AuthenticateRequest{
		UserId:     smokeUserID,
		LoginToken: "invalid-local-token",
	}, rejectedAuthentication); err != nil {
		return fmt.Errorf("无效令牌鉴权调用失败: %w", err)
	}
	if rejectedAuthentication.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_AUTHENTICATION_FAILED {
		return fmt.Errorf("无效令牌没有被拒绝：%+v", rejectedAuthentication)
	}
	authenticateResponse := &protocolpb.AuthenticateResponse{}
	if err := client.call(ctx, api.RouteSessionAuthenticate, &protocolpb.AuthenticateRequest{
		UserId:     smokeUserID,
		LoginToken: loginToken,
	}, authenticateResponse); err != nil {
		return fmt.Errorf("鉴权调用失败: %w", err)
	}
	if authenticateResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK || authenticateResponse.UserId != smokeUserID || authenticateResponse.ResumeToken == "" {
		return fmt.Errorf("鉴权响应异常：code=%d user=%q resumeTokenEmpty=%v",
			authenticateResponse.Result.GetCode(), authenticateResponse.UserId, authenticateResponse.ResumeToken == "")
	}

	echoResponse := &protocolpb.EchoResponse{}
	echoPayload := []byte("stage6-echo-payload")
	if err := client.call(ctx, api.RouteGameEcho, &protocolpb.EchoRequest{RequestId: "echo-1", Payload: echoPayload}, echoResponse); err != nil {
		return fmt.Errorf("回显调用失败: %w", err)
	}
	if echoResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK || echoResponse.RequestId != "echo-1" || string(echoResponse.Payload) != string(echoPayload) {
		return fmt.Errorf("回显响应异常：%+v", echoResponse)
	}

	pushResponse := &protocolpb.RequestPushResponse{}
	if err := client.call(ctx, api.RouteGameRequestPush, &protocolpb.RequestPushRequest{
		ClientRequestId: "push-1",
		Content:         "stage6-push-content",
	}, pushResponse); err != nil {
		return fmt.Errorf("推送请求失败: %w", err)
	}
	if pushResponse.Result.GetCode() != protocolpb.ErrorCode_ERROR_CODE_OK || pushResponse.PushSequence == 0 {
		return fmt.Errorf("推送确认异常：%+v", pushResponse)
	}
	notification := &protocolpb.NotificationPush{}
	if err := client.waitPush(ctx, api.RouteGameNotificationPush, notification); err != nil {
		return err
	}
	if notification.Sequence != pushResponse.PushSequence || notification.Content != "stage6-push-content" {
		return fmt.Errorf("主动推送内容异常：%+v", notification)
	}
	return nil
}

func connectSmokeClient(ctx context.Context) (*smokeClient, error) {
	dialer := *websocket.DefaultDialer
	connection, _, err := dialer.DialContext(ctx, smokeAddress, nil)
	if err != nil {
		return nil, fmt.Errorf("连接 %s 失败: %w", smokeAddress, err)
	}
	client := &smokeClient{
		connection: connection,
		responses:  make(chan *rpc.WSResponse, 16),
		errors:     make(chan error, 1),
		pongs:      make(chan string, 1),
		pending:    make([]*rpc.WSResponse, 0, 4),
	}
	connection.SetPongHandler(func(data string) error {
		select {
		case client.pongs <- data:
		default:
		}
		return nil
	})
	go client.readLoop()
	return client, nil
}

func (client *smokeClient) readLoop() {
	for {
		messageType, data, err := client.connection.ReadMessage()
		if err != nil {
			select {
			case client.errors <- err:
			default:
			}
			return
		}
		if messageType != websocket.BinaryMessage {
			continue
		}
		response := &rpc.WSResponse{}
		if err := proto.Unmarshal(data, response); err != nil {
			select {
			case client.errors <- fmt.Errorf("解码 WSResponse 失败: %w", err):
			default:
			}
			return
		}
		client.responses <- response
	}
}

func (client *smokeClient) verifyPingPong(ctx context.Context) error {
	payload := "stage6-ping"
	if err := client.connection.WriteControl(websocket.PingMessage, []byte(payload), time.Now().Add(2*time.Second)); err != nil {
		return fmt.Errorf("发送 WebSocket Ping 失败: %w", err)
	}
	select {
	case pong := <-client.pongs:
		if pong != payload {
			return fmt.Errorf("WebSocket Pong 载荷异常：%q", pong)
		}
		return nil
	case err := <-client.errors:
		return fmt.Errorf("等待 WebSocket Pong 时连接失败: %w", err)
	case <-ctx.Done():
		return fmt.Errorf("等待 WebSocket Pong 超时: %w", ctx.Err())
	}
}

func (client *smokeClient) call(ctx context.Context, route string, request, response proto.Message) error {
	parts := strings.Split(route, ".")
	if len(parts) != 2 || parts[0] == "" || parts[1] == "" {
		return fmt.Errorf("非法调用路由：%s", route)
	}
	payload, err := proto.Marshal(request)
	if err != nil {
		return fmt.Errorf("编码请求 %s 失败: %w", route, err)
	}
	requestID := client.nextID.Add(1)
	envelope, err := proto.Marshal(&rpc.WSMessage{
		Module:      parts[0],
		ServiceName: parts[1],
		Data:        payload,
		ReqId:       requestID,
	})
	if err != nil {
		return fmt.Errorf("编码 WSMessage 失败: %w", err)
	}
	if err := client.connection.WriteMessage(websocket.BinaryMessage, envelope); err != nil {
		return fmt.Errorf("发送 %s 失败: %w", route, err)
	}

	frame, err := client.waitResponse(ctx, func(item *rpc.WSResponse) bool {
		return item.MessageType == route && item.ReqId == requestID
	})
	if err != nil {
		return err
	}
	if frame.Zip {
		return errors.New("冒烟响应意外启用压缩，当前小载荷不应达到压缩阈值")
	}
	if err := proto.Unmarshal(frame.Data, response); err != nil {
		return fmt.Errorf("解码 %s 响应失败: %w", route, err)
	}
	if frame.Code != extractResultCode(response) {
		return fmt.Errorf("%s 的 WSResponse.code=%d 与负载 Result.code=%d 不一致", route, frame.Code, extractResultCode(response))
	}
	return nil
}

func (client *smokeClient) waitPush(ctx context.Context, route string, target proto.Message) error {
	frame, err := client.waitResponse(ctx, func(item *rpc.WSResponse) bool {
		return item.MessageType == route
	})
	if err != nil {
		return fmt.Errorf("等待主动推送失败: %w", err)
	}
	if frame.Code != 0 || frame.Zip {
		return fmt.Errorf("主动推送帧异常：code=%d zip=%v", frame.Code, frame.Zip)
	}
	if err := proto.Unmarshal(frame.Data, target); err != nil {
		return fmt.Errorf("解码主动推送失败: %w", err)
	}
	return nil
}

func (client *smokeClient) waitResponse(ctx context.Context, matches func(*rpc.WSResponse) bool) (*rpc.WSResponse, error) {
	for index, item := range client.pending {
		if matches(item) {
			client.pending = append(client.pending[:index], client.pending[index+1:]...)
			return item, nil
		}
	}
	for {
		select {
		case item := <-client.responses:
			if matches(item) {
				return item, nil
			}
			client.pending = append(client.pending, item)
		case err := <-client.errors:
			return nil, err
		case <-ctx.Done():
			return nil, ctx.Err()
		}
	}
}

func extractResultCode(response proto.Message) int32 {
	switch value := response.(type) {
	case *protocolpb.HandshakeResponse:
		return int32(value.Result.GetCode())
	case *protocolpb.AuthenticateResponse:
		return int32(value.Result.GetCode())
	case *protocolpb.HeartbeatResponse:
		return int32(value.Result.GetCode())
	case *protocolpb.EchoResponse:
		return int32(value.Result.GetCode())
	case *protocolpb.RequestPushResponse:
		return int32(value.Result.GetCode())
	default:
		return int32(protocolpb.ErrorCode_ERROR_CODE_INTERNAL)
	}
}
