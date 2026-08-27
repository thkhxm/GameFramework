package service

import (
	"example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/thkhxm/tgf/v2/rpc"
	"google.golang.org/protobuf/reflect/protoreflect"
)

func newResult(code protocolpb.ErrorCode, message string) *protocolpb.Result {
	return &protocolpb.Result{Code: code, Message: message}
}

func setReply[T protoreflect.ProtoMessage](reply *rpc.Reply[T], payload T, code protocolpb.ErrorCode) error {
	reply.SetCode(int32(code))
	return reply.SetData(payload)
}
