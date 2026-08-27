package service

import (
	"context"
	"strings"
	"time"

	"example.com/tgf/framework-server/internal/api"
	"example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/thkhxm/tgf/v2/rpc"
)

const (
	sessionModuleVersion = "1.0.0"
	maxClientBuildLength = 128
	maxPlatformLength    = 64
	maxNonceLength       = 64
	maxUserIDLength      = 128
	maxLoginTokenLength  = 4096
	maxResumeTokenLength = 512
)

type gatewayLoginFunc func(context.Context, *rpc.LoginReq) (*rpc.LoginRes, error)
type clockFunc func() time.Time

// SessionService 实现握手、鉴权和应用层心跳。
type SessionService struct {
	rpc.Module
	login gatewayLoginFunc
	now   clockFunc
}

// NewSessionService 创建生产用会话服务。
func NewSessionService() *SessionService {
	return newSessionService(loginThroughGateway, time.Now)
}

func newSessionService(login gatewayLoginFunc, now clockFunc) *SessionService {
	return &SessionService{
		Module: rpc.Module{Name: "session", Version: sessionModuleVersion},
		login:  login,
		now:    now,
	}
}

func loginThroughGateway(ctx context.Context, request *rpc.LoginReq) (*rpc.LoginRes, error) {
	return rpc.SendRPCMessage(ctx, rpc.Login.New(request, &rpc.LoginRes{}))
}

// Startup 仅在服务依赖完整时声明可服务。
func (service *SessionService) Startup() (bool, error) {
	return service.login != nil && service.now != nil, nil
}

// Handshake 协商协议版本并校验协议清单摘要。
func (service *SessionService) Handshake(
	_ context.Context,
	args *rpc.Args[*protocolpb.HandshakeRequest],
	reply *rpc.Reply[*protocolpb.HandshakeResponse],
) error {
	request := args.GetData()
	response := &protocolpb.HandshakeResponse{
		NegotiatedProtocolVersion:        api.ProtocolVersion,
		MinimumCompatibleProtocolVersion: api.MinimumCompatibleProtocolVersion,
		ManifestSha256:                   api.ProtocolManifestSHA256,
		TgfVersion:                       api.TGFVersion,
		ServerUnixMs:                     service.now().UnixMilli(),
		HeartbeatIntervalMs:              api.HeartbeatIntervalMilliseconds,
		HeartbeatTimeoutMs:               api.HeartbeatTimeoutMilliseconds,
	}
	if request == nil || len(request.ClientBuild) > maxClientBuildLength || len(request.Platform) > maxPlatformLength || len(request.ClientNonce) > maxNonceLength {
		response.Result = newResult(protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT, "握手参数不合法")
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT)
	}
	response.ClientNonce = append([]byte(nil), request.ClientNonce...)
	if request.ProtocolVersion < api.MinimumCompatibleProtocolVersion || request.ProtocolVersion > api.ProtocolVersion {
		response.Result = newResult(protocolpb.ErrorCode_ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED, "客户端协议版本不受支持")
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED)
	}
	if request.ManifestSha256 != "" && !strings.EqualFold(request.ManifestSha256, api.ProtocolManifestSHA256) {
		response.Result = newResult(protocolpb.ErrorCode_ERROR_CODE_MANIFEST_MISMATCH, "客户端协议清单与服务器不一致")
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_MANIFEST_MISMATCH)
	}
	response.Result = newResult(protocolpb.ErrorCode_ERROR_CODE_OK, "")
	return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_OK)
}

// Authenticate 验证预签发登录令牌，并把当前连接绑定到用户身份。
func (service *SessionService) Authenticate(
	ctx context.Context,
	args *rpc.Args[*protocolpb.AuthenticateRequest],
	reply *rpc.Reply[*protocolpb.AuthenticateResponse],
) error {
	request := args.GetData()
	if request == nil || request.UserId == "" || request.LoginToken == "" ||
		len(request.UserId) > maxUserIDLength || len(request.LoginToken) > maxLoginTokenLength ||
		len(request.ResumeToken) > maxResumeTokenLength {
		response := &protocolpb.AuthenticateResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT, "鉴权参数不合法")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT)
	}

	loginResponse, err := service.login(ctx, &rpc.LoginReq{
		UserId:         request.UserId,
		TemplateUserId: rpc.GetTemplateUserId(ctx),
		Token:          request.LoginToken,
		ResumeToken:    request.ResumeToken,
	})
	if err != nil || loginResponse == nil || loginResponse.ErrorCode != 0 {
		response := &protocolpb.AuthenticateResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_AUTHENTICATION_FAILED, "登录凭据无效或已过期")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_AUTHENTICATION_FAILED)
	}

	response := &protocolpb.AuthenticateResponse{
		Result:              newResult(protocolpb.ErrorCode_ERROR_CODE_OK, ""),
		UserId:              request.UserId,
		ResumeToken:         loginResponse.ResumeToken,
		AuthenticatedUnixMs: service.now().UnixMilli(),
	}
	return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_OK)
}

// Heartbeat 提供应用层时钟对齐；连接保活由 WebSocket Ping/Pong 完成。
func (service *SessionService) Heartbeat(
	_ context.Context,
	args *rpc.Args[*protocolpb.HeartbeatRequest],
	reply *rpc.Reply[*protocolpb.HeartbeatResponse],
) error {
	request := args.GetData()
	if request == nil {
		response := &protocolpb.HeartbeatResponse{Result: newResult(protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT, "心跳参数不合法")}
		return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_INVALID_ARGUMENT)
	}
	response := &protocolpb.HeartbeatResponse{
		Result:       newResult(protocolpb.ErrorCode_ERROR_CODE_OK, ""),
		Sequence:     request.Sequence,
		ClientUnixMs: request.ClientUnixMs,
		ServerUnixMs: service.now().UnixMilli(),
	}
	return setReply(reply, response, protocolpb.ErrorCode_ERROR_CODE_OK)
}
