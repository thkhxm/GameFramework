// 此文件由 protoc-gen-go 生成，请勿手工修改。
// 生成器版本：
// protoc-gen-go 版本：v1.36.11
// protoc 版本：v7.36.0
// 协议源： framework_protocol.proto

package protocolpb

import (
	protoreflect "google.golang.org/protobuf/reflect/protoreflect"
	protoimpl "google.golang.org/protobuf/runtime/protoimpl"
	reflect "reflect"
	sync "sync"
	unsafe "unsafe"
)

const (
	// 校验生成代码版本不低于运行库要求。
	_ = protoimpl.EnforceVersion(20 - protoimpl.MinVersion)
	// 校验运行库版本不低于生成代码要求。
	_ = protoimpl.EnforceVersion(protoimpl.MaxVersion - 20)
)

// ErrorCode 定义业务协议错误码。TGF 框架错误码使用负数，本项目业务错误码使用正数。
type ErrorCode int32

const (
	ErrorCode_ERROR_CODE_OK                           ErrorCode = 0
	ErrorCode_ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED ErrorCode = 1001
	ErrorCode_ERROR_CODE_MANIFEST_MISMATCH            ErrorCode = 1002
	ErrorCode_ERROR_CODE_INVALID_ARGUMENT             ErrorCode = 1003
	ErrorCode_ERROR_CODE_AUTHENTICATION_FAILED        ErrorCode = 1101
	ErrorCode_ERROR_CODE_UNAUTHENTICATED              ErrorCode = 1102
	ErrorCode_ERROR_CODE_NOT_FOUND                    ErrorCode = 1404
	ErrorCode_ERROR_CODE_INTERNAL                     ErrorCode = 1500
)

// ErrorCode 的枚举值映射。
var (
	ErrorCode_name = map[int32]string{
		0:    "ERROR_CODE_OK",
		1001: "ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED",
		1002: "ERROR_CODE_MANIFEST_MISMATCH",
		1003: "ERROR_CODE_INVALID_ARGUMENT",
		1101: "ERROR_CODE_AUTHENTICATION_FAILED",
		1102: "ERROR_CODE_UNAUTHENTICATED",
		1404: "ERROR_CODE_NOT_FOUND",
		1500: "ERROR_CODE_INTERNAL",
	}
	ErrorCode_value = map[string]int32{
		"ERROR_CODE_OK": 0,
		"ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED": 1001,
		"ERROR_CODE_MANIFEST_MISMATCH":            1002,
		"ERROR_CODE_INVALID_ARGUMENT":             1003,
		"ERROR_CODE_AUTHENTICATION_FAILED":        1101,
		"ERROR_CODE_UNAUTHENTICATED":              1102,
		"ERROR_CODE_NOT_FOUND":                    1404,
		"ERROR_CODE_INTERNAL":                     1500,
	}
)

func (x ErrorCode) Enum() *ErrorCode {
	p := new(ErrorCode)
	*p = x
	return p
}

func (x ErrorCode) String() string {
	return protoimpl.X.EnumStringOf(x.Descriptor(), protoreflect.EnumNumber(x))
}

func (ErrorCode) Descriptor() protoreflect.EnumDescriptor {
	return file_framework_protocol_proto_enumTypes[0].Descriptor()
}

func (ErrorCode) Type() protoreflect.EnumType {
	return &file_framework_protocol_proto_enumTypes[0]
}

func (x ErrorCode) Number() protoreflect.EnumNumber {
	return protoreflect.EnumNumber(x)
}

// 已弃用：请改用 ErrorCode.Descriptor。
func (ErrorCode) EnumDescriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{0}
}

// Result 是响应负载中的结构化结果，code 必须与 TGF WSResponse.code 保持一致。
type Result struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	Code          ErrorCode              `protobuf:"varint,1,opt,name=code,proto3,enum=framework.protocol.v1.ErrorCode" json:"code,omitempty"`
	Message       string                 `protobuf:"bytes,2,opt,name=message,proto3" json:"message,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *Result) Reset() {
	*x = Result{}
	mi := &file_framework_protocol_proto_msgTypes[0]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *Result) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*Result) ProtoMessage() {}

func (x *Result) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[0]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 Result.ProtoReflect.Descriptor。
func (*Result) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{0}
}

func (x *Result) GetCode() ErrorCode {
	if x != nil {
		return x.Code
	}
	return ErrorCode_ERROR_CODE_OK
}

func (x *Result) GetMessage() string {
	if x != nil {
		return x.Message
	}
	return ""
}

// HandshakeRequest 协商协议版本并检查客户端清单摘要。
type HandshakeRequest struct {
	state           protoimpl.MessageState `protogen:"open.v1"`
	ProtocolVersion uint32                 `protobuf:"varint,1,opt,name=protocol_version,json=protocolVersion,proto3" json:"protocol_version,omitempty"`
	ClientBuild     string                 `protobuf:"bytes,2,opt,name=client_build,json=clientBuild,proto3" json:"client_build,omitempty"`
	Platform        string                 `protobuf:"bytes,3,opt,name=platform,proto3" json:"platform,omitempty"`
	ManifestSha256  string                 `protobuf:"bytes,4,opt,name=manifest_sha256,json=manifestSha256,proto3" json:"manifest_sha256,omitempty"`
	ClientNonce     []byte                 `protobuf:"bytes,5,opt,name=client_nonce,json=clientNonce,proto3" json:"client_nonce,omitempty"`
	unknownFields   protoimpl.UnknownFields
	sizeCache       protoimpl.SizeCache
}

func (x *HandshakeRequest) Reset() {
	*x = HandshakeRequest{}
	mi := &file_framework_protocol_proto_msgTypes[1]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *HandshakeRequest) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*HandshakeRequest) ProtoMessage() {}

func (x *HandshakeRequest) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[1]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 HandshakeRequest.ProtoReflect.Descriptor。
func (*HandshakeRequest) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{1}
}

func (x *HandshakeRequest) GetProtocolVersion() uint32 {
	if x != nil {
		return x.ProtocolVersion
	}
	return 0
}

func (x *HandshakeRequest) GetClientBuild() string {
	if x != nil {
		return x.ClientBuild
	}
	return ""
}

func (x *HandshakeRequest) GetPlatform() string {
	if x != nil {
		return x.Platform
	}
	return ""
}

func (x *HandshakeRequest) GetManifestSha256() string {
	if x != nil {
		return x.ManifestSha256
	}
	return ""
}

func (x *HandshakeRequest) GetClientNonce() []byte {
	if x != nil {
		return x.ClientNonce
	}
	return nil
}

// HandshakeResponse 返回服务器协议能力和时间基准。
type HandshakeResponse struct {
	state                            protoimpl.MessageState `protogen:"open.v1"`
	Result                           *Result                `protobuf:"bytes,1,opt,name=result,proto3" json:"result,omitempty"`
	NegotiatedProtocolVersion        uint32                 `protobuf:"varint,2,opt,name=negotiated_protocol_version,json=negotiatedProtocolVersion,proto3" json:"negotiated_protocol_version,omitempty"`
	MinimumCompatibleProtocolVersion uint32                 `protobuf:"varint,3,opt,name=minimum_compatible_protocol_version,json=minimumCompatibleProtocolVersion,proto3" json:"minimum_compatible_protocol_version,omitempty"`
	ManifestSha256                   string                 `protobuf:"bytes,4,opt,name=manifest_sha256,json=manifestSha256,proto3" json:"manifest_sha256,omitempty"`
	TgfVersion                       string                 `protobuf:"bytes,5,opt,name=tgf_version,json=tgfVersion,proto3" json:"tgf_version,omitempty"`
	ServerUnixMs                     int64                  `protobuf:"varint,6,opt,name=server_unix_ms,json=serverUnixMs,proto3" json:"server_unix_ms,omitempty"`
	HeartbeatIntervalMs              uint32                 `protobuf:"varint,7,opt,name=heartbeat_interval_ms,json=heartbeatIntervalMs,proto3" json:"heartbeat_interval_ms,omitempty"`
	HeartbeatTimeoutMs               uint32                 `protobuf:"varint,8,opt,name=heartbeat_timeout_ms,json=heartbeatTimeoutMs,proto3" json:"heartbeat_timeout_ms,omitempty"`
	ClientNonce                      []byte                 `protobuf:"bytes,9,opt,name=client_nonce,json=clientNonce,proto3" json:"client_nonce,omitempty"`
	unknownFields                    protoimpl.UnknownFields
	sizeCache                        protoimpl.SizeCache
}

func (x *HandshakeResponse) Reset() {
	*x = HandshakeResponse{}
	mi := &file_framework_protocol_proto_msgTypes[2]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *HandshakeResponse) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*HandshakeResponse) ProtoMessage() {}

func (x *HandshakeResponse) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[2]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 HandshakeResponse.ProtoReflect.Descriptor。
func (*HandshakeResponse) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{2}
}

func (x *HandshakeResponse) GetResult() *Result {
	if x != nil {
		return x.Result
	}
	return nil
}

func (x *HandshakeResponse) GetNegotiatedProtocolVersion() uint32 {
	if x != nil {
		return x.NegotiatedProtocolVersion
	}
	return 0
}

func (x *HandshakeResponse) GetMinimumCompatibleProtocolVersion() uint32 {
	if x != nil {
		return x.MinimumCompatibleProtocolVersion
	}
	return 0
}

func (x *HandshakeResponse) GetManifestSha256() string {
	if x != nil {
		return x.ManifestSha256
	}
	return ""
}

func (x *HandshakeResponse) GetTgfVersion() string {
	if x != nil {
		return x.TgfVersion
	}
	return ""
}

func (x *HandshakeResponse) GetServerUnixMs() int64 {
	if x != nil {
		return x.ServerUnixMs
	}
	return 0
}

func (x *HandshakeResponse) GetHeartbeatIntervalMs() uint32 {
	if x != nil {
		return x.HeartbeatIntervalMs
	}
	return 0
}

func (x *HandshakeResponse) GetHeartbeatTimeoutMs() uint32 {
	if x != nil {
		return x.HeartbeatTimeoutMs
	}
	return 0
}

func (x *HandshakeResponse) GetClientNonce() []byte {
	if x != nil {
		return x.ClientNonce
	}
	return nil
}

// AuthenticateRequest 携带外部认证系统预先签发的登录令牌。
type AuthenticateRequest struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	UserId        string                 `protobuf:"bytes,1,opt,name=user_id,json=userId,proto3" json:"user_id,omitempty"`
	LoginToken    string                 `protobuf:"bytes,2,opt,name=login_token,json=loginToken,proto3" json:"login_token,omitempty"`
	ResumeToken   string                 `protobuf:"bytes,3,opt,name=resume_token,json=resumeToken,proto3" json:"resume_token,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *AuthenticateRequest) Reset() {
	*x = AuthenticateRequest{}
	mi := &file_framework_protocol_proto_msgTypes[3]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *AuthenticateRequest) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*AuthenticateRequest) ProtoMessage() {}

func (x *AuthenticateRequest) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[3]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 AuthenticateRequest.ProtoReflect.Descriptor。
func (*AuthenticateRequest) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{3}
}

func (x *AuthenticateRequest) GetUserId() string {
	if x != nil {
		return x.UserId
	}
	return ""
}

func (x *AuthenticateRequest) GetLoginToken() string {
	if x != nil {
		return x.LoginToken
	}
	return ""
}

func (x *AuthenticateRequest) GetResumeToken() string {
	if x != nil {
		return x.ResumeToken
	}
	return ""
}

// AuthenticateResponse 返回本次会话的断线续联令牌。
type AuthenticateResponse struct {
	state               protoimpl.MessageState `protogen:"open.v1"`
	Result              *Result                `protobuf:"bytes,1,opt,name=result,proto3" json:"result,omitempty"`
	UserId              string                 `protobuf:"bytes,2,opt,name=user_id,json=userId,proto3" json:"user_id,omitempty"`
	ResumeToken         string                 `protobuf:"bytes,3,opt,name=resume_token,json=resumeToken,proto3" json:"resume_token,omitempty"`
	AuthenticatedUnixMs int64                  `protobuf:"varint,4,opt,name=authenticated_unix_ms,json=authenticatedUnixMs,proto3" json:"authenticated_unix_ms,omitempty"`
	unknownFields       protoimpl.UnknownFields
	sizeCache           protoimpl.SizeCache
}

func (x *AuthenticateResponse) Reset() {
	*x = AuthenticateResponse{}
	mi := &file_framework_protocol_proto_msgTypes[4]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *AuthenticateResponse) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*AuthenticateResponse) ProtoMessage() {}

func (x *AuthenticateResponse) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[4]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 AuthenticateResponse.ProtoReflect.Descriptor。
func (*AuthenticateResponse) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{4}
}

func (x *AuthenticateResponse) GetResult() *Result {
	if x != nil {
		return x.Result
	}
	return nil
}

func (x *AuthenticateResponse) GetUserId() string {
	if x != nil {
		return x.UserId
	}
	return ""
}

func (x *AuthenticateResponse) GetResumeToken() string {
	if x != nil {
		return x.ResumeToken
	}
	return ""
}

func (x *AuthenticateResponse) GetAuthenticatedUnixMs() int64 {
	if x != nil {
		return x.AuthenticatedUnixMs
	}
	return 0
}

// HeartbeatRequest 是应用层时间同步请求；传输保活仍使用 WebSocket Ping/Pong。
type HeartbeatRequest struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	Sequence      uint64                 `protobuf:"varint,1,opt,name=sequence,proto3" json:"sequence,omitempty"`
	ClientUnixMs  int64                  `protobuf:"varint,2,opt,name=client_unix_ms,json=clientUnixMs,proto3" json:"client_unix_ms,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *HeartbeatRequest) Reset() {
	*x = HeartbeatRequest{}
	mi := &file_framework_protocol_proto_msgTypes[5]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *HeartbeatRequest) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*HeartbeatRequest) ProtoMessage() {}

func (x *HeartbeatRequest) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[5]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 HeartbeatRequest.ProtoReflect.Descriptor。
func (*HeartbeatRequest) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{5}
}

func (x *HeartbeatRequest) GetSequence() uint64 {
	if x != nil {
		return x.Sequence
	}
	return 0
}

func (x *HeartbeatRequest) GetClientUnixMs() int64 {
	if x != nil {
		return x.ClientUnixMs
	}
	return 0
}

// HeartbeatResponse 返回服务器收到请求时的时间。
type HeartbeatResponse struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	Result        *Result                `protobuf:"bytes,1,opt,name=result,proto3" json:"result,omitempty"`
	Sequence      uint64                 `protobuf:"varint,2,opt,name=sequence,proto3" json:"sequence,omitempty"`
	ClientUnixMs  int64                  `protobuf:"varint,3,opt,name=client_unix_ms,json=clientUnixMs,proto3" json:"client_unix_ms,omitempty"`
	ServerUnixMs  int64                  `protobuf:"varint,4,opt,name=server_unix_ms,json=serverUnixMs,proto3" json:"server_unix_ms,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *HeartbeatResponse) Reset() {
	*x = HeartbeatResponse{}
	mi := &file_framework_protocol_proto_msgTypes[6]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *HeartbeatResponse) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*HeartbeatResponse) ProtoMessage() {}

func (x *HeartbeatResponse) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[6]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 HeartbeatResponse.ProtoReflect.Descriptor。
func (*HeartbeatResponse) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{6}
}

func (x *HeartbeatResponse) GetResult() *Result {
	if x != nil {
		return x.Result
	}
	return nil
}

func (x *HeartbeatResponse) GetSequence() uint64 {
	if x != nil {
		return x.Sequence
	}
	return 0
}

func (x *HeartbeatResponse) GetClientUnixMs() int64 {
	if x != nil {
		return x.ClientUnixMs
	}
	return 0
}

func (x *HeartbeatResponse) GetServerUnixMs() int64 {
	if x != nil {
		return x.ServerUnixMs
	}
	return 0
}

// EchoRequest 是确定性的请求响应联调载荷。
type EchoRequest struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	RequestId     string                 `protobuf:"bytes,1,opt,name=request_id,json=requestId,proto3" json:"request_id,omitempty"`
	Payload       []byte                 `protobuf:"bytes,2,opt,name=payload,proto3" json:"payload,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *EchoRequest) Reset() {
	*x = EchoRequest{}
	mi := &file_framework_protocol_proto_msgTypes[7]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *EchoRequest) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*EchoRequest) ProtoMessage() {}

func (x *EchoRequest) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[7]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 EchoRequest.ProtoReflect.Descriptor。
func (*EchoRequest) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{7}
}

func (x *EchoRequest) GetRequestId() string {
	if x != nil {
		return x.RequestId
	}
	return ""
}

func (x *EchoRequest) GetPayload() []byte {
	if x != nil {
		return x.Payload
	}
	return nil
}

// EchoResponse 原样返回请求标识和载荷。
type EchoResponse struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	Result        *Result                `protobuf:"bytes,1,opt,name=result,proto3" json:"result,omitempty"`
	RequestId     string                 `protobuf:"bytes,2,opt,name=request_id,json=requestId,proto3" json:"request_id,omitempty"`
	Payload       []byte                 `protobuf:"bytes,3,opt,name=payload,proto3" json:"payload,omitempty"`
	ServerUnixMs  int64                  `protobuf:"varint,4,opt,name=server_unix_ms,json=serverUnixMs,proto3" json:"server_unix_ms,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *EchoResponse) Reset() {
	*x = EchoResponse{}
	mi := &file_framework_protocol_proto_msgTypes[8]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *EchoResponse) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*EchoResponse) ProtoMessage() {}

func (x *EchoResponse) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[8]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 EchoResponse.ProtoReflect.Descriptor。
func (*EchoResponse) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{8}
}

func (x *EchoResponse) GetResult() *Result {
	if x != nil {
		return x.Result
	}
	return nil
}

func (x *EchoResponse) GetRequestId() string {
	if x != nil {
		return x.RequestId
	}
	return ""
}

func (x *EchoResponse) GetPayload() []byte {
	if x != nil {
		return x.Payload
	}
	return nil
}

func (x *EchoResponse) GetServerUnixMs() int64 {
	if x != nil {
		return x.ServerUnixMs
	}
	return 0
}

// RequestPushRequest 请求服务器向当前已登录用户发送一次推送。
type RequestPushRequest struct {
	state           protoimpl.MessageState `protogen:"open.v1"`
	ClientRequestId string                 `protobuf:"bytes,1,opt,name=client_request_id,json=clientRequestId,proto3" json:"client_request_id,omitempty"`
	Content         string                 `protobuf:"bytes,2,opt,name=content,proto3" json:"content,omitempty"`
	unknownFields   protoimpl.UnknownFields
	sizeCache       protoimpl.SizeCache
}

func (x *RequestPushRequest) Reset() {
	*x = RequestPushRequest{}
	mi := &file_framework_protocol_proto_msgTypes[9]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *RequestPushRequest) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*RequestPushRequest) ProtoMessage() {}

func (x *RequestPushRequest) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[9]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 RequestPushRequest.ProtoReflect.Descriptor。
func (*RequestPushRequest) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{9}
}

func (x *RequestPushRequest) GetClientRequestId() string {
	if x != nil {
		return x.ClientRequestId
	}
	return ""
}

func (x *RequestPushRequest) GetContent() string {
	if x != nil {
		return x.Content
	}
	return ""
}

// RequestPushResponse 确认推送已进入当前用户的发送链路。
type RequestPushResponse struct {
	state           protoimpl.MessageState `protogen:"open.v1"`
	Result          *Result                `protobuf:"bytes,1,opt,name=result,proto3" json:"result,omitempty"`
	ClientRequestId string                 `protobuf:"bytes,2,opt,name=client_request_id,json=clientRequestId,proto3" json:"client_request_id,omitempty"`
	PushSequence    uint64                 `protobuf:"varint,3,opt,name=push_sequence,json=pushSequence,proto3" json:"push_sequence,omitempty"`
	unknownFields   protoimpl.UnknownFields
	sizeCache       protoimpl.SizeCache
}

func (x *RequestPushResponse) Reset() {
	*x = RequestPushResponse{}
	mi := &file_framework_protocol_proto_msgTypes[10]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *RequestPushResponse) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*RequestPushResponse) ProtoMessage() {}

func (x *RequestPushResponse) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[10]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 RequestPushResponse.ProtoReflect.Descriptor。
func (*RequestPushResponse) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{10}
}

func (x *RequestPushResponse) GetResult() *Result {
	if x != nil {
		return x.Result
	}
	return nil
}

func (x *RequestPushResponse) GetClientRequestId() string {
	if x != nil {
		return x.ClientRequestId
	}
	return ""
}

func (x *RequestPushResponse) GetPushSequence() uint64 {
	if x != nil {
		return x.PushSequence
	}
	return 0
}

// NotificationPush 是服务端主动推送载荷。
type NotificationPush struct {
	state         protoimpl.MessageState `protogen:"open.v1"`
	Sequence      uint64                 `protobuf:"varint,1,opt,name=sequence,proto3" json:"sequence,omitempty"`
	Content       string                 `protobuf:"bytes,2,opt,name=content,proto3" json:"content,omitempty"`
	ServerUnixMs  int64                  `protobuf:"varint,3,opt,name=server_unix_ms,json=serverUnixMs,proto3" json:"server_unix_ms,omitempty"`
	unknownFields protoimpl.UnknownFields
	sizeCache     protoimpl.SizeCache
}

func (x *NotificationPush) Reset() {
	*x = NotificationPush{}
	mi := &file_framework_protocol_proto_msgTypes[11]
	ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
	ms.StoreMessageInfo(mi)
}

func (x *NotificationPush) String() string {
	return protoimpl.X.MessageStringOf(x)
}

func (*NotificationPush) ProtoMessage() {}

func (x *NotificationPush) ProtoReflect() protoreflect.Message {
	mi := &file_framework_protocol_proto_msgTypes[11]
	if x != nil {
		ms := protoimpl.X.MessageStateOf(protoimpl.Pointer(x))
		if ms.LoadMessageInfo() == nil {
			ms.StoreMessageInfo(mi)
		}
		return ms
	}
	return mi.MessageOf(x)
}

// 已弃用：请改用 NotificationPush.ProtoReflect.Descriptor。
func (*NotificationPush) Descriptor() ([]byte, []int) {
	return file_framework_protocol_proto_rawDescGZIP(), []int{11}
}

func (x *NotificationPush) GetSequence() uint64 {
	if x != nil {
		return x.Sequence
	}
	return 0
}

func (x *NotificationPush) GetContent() string {
	if x != nil {
		return x.Content
	}
	return ""
}

func (x *NotificationPush) GetServerUnixMs() int64 {
	if x != nil {
		return x.ServerUnixMs
	}
	return 0
}

var File_framework_protocol_proto protoreflect.FileDescriptor

const file_framework_protocol_proto_rawDesc = "" +
	"\n" +
	"\x18framework_protocol.proto\x12\x15framework.protocol.v1\"X\n" +
	"\x06Result\x124\n" +
	"\x04code\x18\x01 \x01(\x0e2 .framework.protocol.v1.ErrorCodeR\x04code\x12\x18\n" +
	"\amessage\x18\x02 \x01(\tR\amessage\"\xc8\x01\n" +
	"\x10HandshakeRequest\x12)\n" +
	"\x10protocol_version\x18\x01 \x01(\rR\x0fprotocolVersion\x12!\n" +
	"\fclient_build\x18\x02 \x01(\tR\vclientBuild\x12\x1a\n" +
	"\bplatform\x18\x03 \x01(\tR\bplatform\x12'\n" +
	"\x0fmanifest_sha256\x18\x04 \x01(\tR\x0emanifestSha256\x12!\n" +
	"\fclient_nonce\x18\x05 \x01(\fR\vclientNonce\"\xd2\x03\n" +
	"\x11HandshakeResponse\x125\n" +
	"\x06result\x18\x01 \x01(\v2\x1d.framework.protocol.v1.ResultR\x06result\x12>\n" +
	"\x1bnegotiated_protocol_version\x18\x02 \x01(\rR\x19negotiatedProtocolVersion\x12M\n" +
	"#minimum_compatible_protocol_version\x18\x03 \x01(\rR minimumCompatibleProtocolVersion\x12'\n" +
	"\x0fmanifest_sha256\x18\x04 \x01(\tR\x0emanifestSha256\x12\x1f\n" +
	"\vtgf_version\x18\x05 \x01(\tR\n" +
	"tgfVersion\x12$\n" +
	"\x0eserver_unix_ms\x18\x06 \x01(\x03R\fserverUnixMs\x122\n" +
	"\x15heartbeat_interval_ms\x18\a \x01(\rR\x13heartbeatIntervalMs\x120\n" +
	"\x14heartbeat_timeout_ms\x18\b \x01(\rR\x12heartbeatTimeoutMs\x12!\n" +
	"\fclient_nonce\x18\t \x01(\fR\vclientNonce\"r\n" +
	"\x13AuthenticateRequest\x12\x17\n" +
	"\auser_id\x18\x01 \x01(\tR\x06userId\x12\x1f\n" +
	"\vlogin_token\x18\x02 \x01(\tR\n" +
	"loginToken\x12!\n" +
	"\fresume_token\x18\x03 \x01(\tR\vresumeToken\"\xbd\x01\n" +
	"\x14AuthenticateResponse\x125\n" +
	"\x06result\x18\x01 \x01(\v2\x1d.framework.protocol.v1.ResultR\x06result\x12\x17\n" +
	"\auser_id\x18\x02 \x01(\tR\x06userId\x12!\n" +
	"\fresume_token\x18\x03 \x01(\tR\vresumeToken\x122\n" +
	"\x15authenticated_unix_ms\x18\x04 \x01(\x03R\x13authenticatedUnixMs\"T\n" +
	"\x10HeartbeatRequest\x12\x1a\n" +
	"\bsequence\x18\x01 \x01(\x04R\bsequence\x12$\n" +
	"\x0eclient_unix_ms\x18\x02 \x01(\x03R\fclientUnixMs\"\xb2\x01\n" +
	"\x11HeartbeatResponse\x125\n" +
	"\x06result\x18\x01 \x01(\v2\x1d.framework.protocol.v1.ResultR\x06result\x12\x1a\n" +
	"\bsequence\x18\x02 \x01(\x04R\bsequence\x12$\n" +
	"\x0eclient_unix_ms\x18\x03 \x01(\x03R\fclientUnixMs\x12$\n" +
	"\x0eserver_unix_ms\x18\x04 \x01(\x03R\fserverUnixMs\"F\n" +
	"\vEchoRequest\x12\x1d\n" +
	"\n" +
	"request_id\x18\x01 \x01(\tR\trequestId\x12\x18\n" +
	"\apayload\x18\x02 \x01(\fR\apayload\"\xa4\x01\n" +
	"\fEchoResponse\x125\n" +
	"\x06result\x18\x01 \x01(\v2\x1d.framework.protocol.v1.ResultR\x06result\x12\x1d\n" +
	"\n" +
	"request_id\x18\x02 \x01(\tR\trequestId\x12\x18\n" +
	"\apayload\x18\x03 \x01(\fR\apayload\x12$\n" +
	"\x0eserver_unix_ms\x18\x04 \x01(\x03R\fserverUnixMs\"Z\n" +
	"\x12RequestPushRequest\x12*\n" +
	"\x11client_request_id\x18\x01 \x01(\tR\x0fclientRequestId\x12\x18\n" +
	"\acontent\x18\x02 \x01(\tR\acontent\"\x9d\x01\n" +
	"\x13RequestPushResponse\x125\n" +
	"\x06result\x18\x01 \x01(\v2\x1d.framework.protocol.v1.ResultR\x06result\x12*\n" +
	"\x11client_request_id\x18\x02 \x01(\tR\x0fclientRequestId\x12#\n" +
	"\rpush_sequence\x18\x03 \x01(\x04R\fpushSequence\"n\n" +
	"\x10NotificationPush\x12\x1a\n" +
	"\bsequence\x18\x01 \x01(\x04R\bsequence\x12\x18\n" +
	"\acontent\x18\x02 \x01(\tR\acontent\x12$\n" +
	"\x0eserver_unix_ms\x18\x03 \x01(\x03R\fserverUnixMs*\x8e\x02\n" +
	"\tErrorCode\x12\x11\n" +
	"\rERROR_CODE_OK\x10\x00\x12,\n" +
	"'ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED\x10\xe9\a\x12!\n" +
	"\x1cERROR_CODE_MANIFEST_MISMATCH\x10\xea\a\x12 \n" +
	"\x1bERROR_CODE_INVALID_ARGUMENT\x10\xeb\a\x12%\n" +
	" ERROR_CODE_AUTHENTICATION_FAILED\x10\xcd\b\x12\x1f\n" +
	"\x1aERROR_CODE_UNAUTHENTICATED\x10\xce\b\x12\x19\n" +
	"\x14ERROR_CODE_NOT_FOUND\x10\xfc\n" +
	"\x12\x18\n" +
	"\x13ERROR_CODE_INTERNAL\x10\xdc\vBlZCexample.com/tgf/framework-server/internal/api/protocolpb;protocolpb\xaa\x02$Framework.Network.Protocol.Generatedb\x06proto3"

var (
	file_framework_protocol_proto_rawDescOnce sync.Once
	file_framework_protocol_proto_rawDescData []byte
)

func file_framework_protocol_proto_rawDescGZIP() []byte {
	file_framework_protocol_proto_rawDescOnce.Do(func() {
		file_framework_protocol_proto_rawDescData = protoimpl.X.CompressGZIP(unsafe.Slice(unsafe.StringData(file_framework_protocol_proto_rawDesc), len(file_framework_protocol_proto_rawDesc)))
	})
	return file_framework_protocol_proto_rawDescData
}

var file_framework_protocol_proto_enumTypes = make([]protoimpl.EnumInfo, 1)
var file_framework_protocol_proto_msgTypes = make([]protoimpl.MessageInfo, 12)
var file_framework_protocol_proto_goTypes = []any{
	(ErrorCode)(0),               // 0: framework.protocol.v1.ErrorCode
	(*Result)(nil),               // 1: framework.protocol.v1.Result
	(*HandshakeRequest)(nil),     // 2: framework.protocol.v1.HandshakeRequest
	(*HandshakeResponse)(nil),    // 3: framework.protocol.v1.HandshakeResponse
	(*AuthenticateRequest)(nil),  // 4: framework.protocol.v1.AuthenticateRequest
	(*AuthenticateResponse)(nil), // 5: framework.protocol.v1.AuthenticateResponse
	(*HeartbeatRequest)(nil),     // 6: framework.protocol.v1.HeartbeatRequest
	(*HeartbeatResponse)(nil),    // 7: framework.protocol.v1.HeartbeatResponse
	(*EchoRequest)(nil),          // 8: framework.protocol.v1.EchoRequest
	(*EchoResponse)(nil),         // 9: framework.protocol.v1.EchoResponse
	(*RequestPushRequest)(nil),   // 10: framework.protocol.v1.RequestPushRequest
	(*RequestPushResponse)(nil),  // 11: framework.protocol.v1.RequestPushResponse
	(*NotificationPush)(nil),     // 12: framework.protocol.v1.NotificationPush
}
var file_framework_protocol_proto_depIdxs = []int32{
	0, // 0: framework.protocol.v1.Result.code:type_name -> framework.protocol.v1.ErrorCode
	1, // 1: framework.protocol.v1.HandshakeResponse.result:type_name -> framework.protocol.v1.Result
	1, // 2: framework.protocol.v1.AuthenticateResponse.result:type_name -> framework.protocol.v1.Result
	1, // 3: framework.protocol.v1.HeartbeatResponse.result:type_name -> framework.protocol.v1.Result
	1, // 4: framework.protocol.v1.EchoResponse.result:type_name -> framework.protocol.v1.Result
	1, // 5: framework.protocol.v1.RequestPushResponse.result:type_name -> framework.protocol.v1.Result
	6, // [6:6] is the sub-list for method output_type
	6, // [6:6] is the sub-list for method input_type
	6, // [6:6] is the sub-list for extension type_name
	6, // [6:6] is the sub-list for extension extendee
	0, // [0:6] is the sub-list for field type_name
}

func init() { file_framework_protocol_proto_init() }
func file_framework_protocol_proto_init() {
	if File_framework_protocol_proto != nil {
		return
	}
	type x struct{}
	out := protoimpl.TypeBuilder{
		File: protoimpl.DescBuilder{
			GoPackagePath: reflect.TypeOf(x{}).PkgPath(),
			RawDescriptor: unsafe.Slice(unsafe.StringData(file_framework_protocol_proto_rawDesc), len(file_framework_protocol_proto_rawDesc)),
			NumEnums:      1,
			NumMessages:   12,
			NumExtensions: 0,
			NumServices:   0,
		},
		GoTypes:           file_framework_protocol_proto_goTypes,
		DependencyIndexes: file_framework_protocol_proto_depIdxs,
		EnumInfos:         file_framework_protocol_proto_enumTypes,
		MessageInfos:      file_framework_protocol_proto_msgTypes,
	}.Build()
	File_framework_protocol_proto = out.File
	file_framework_protocol_proto_goTypes = nil
	file_framework_protocol_proto_depIdxs = nil
}
