package api_test

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"example.com/tgf/framework-server/internal/api"
	_ "example.com/tgf/framework-server/internal/api/protocolpb"
	"github.com/thkhxm/tgf/v2/rpc"
	"google.golang.org/protobuf/reflect/protoreflect"
	"google.golang.org/protobuf/reflect/protoregistry"
)

type manifestRoute struct {
	Route             string `json:"route"`
	Direction         string `json:"direction"`
	RequestMessageID  uint32 `json:"requestMessageId"`
	ResponseMessageID uint32 `json:"responseMessageId"`
	MessageID         uint32 `json:"messageId"`
	RequestType       string `json:"requestType"`
	ResponseType      string `json:"responseType"`
	MessageType       string `json:"messageType"`
}

type protocolManifest struct {
	ProtocolVersion uint32 `json:"protocolVersion"`
	TGFVersion      string `json:"tgfVersion"`
	Schema          struct {
		DescriptorSHA256 string `json:"descriptorSha256"`
	} `json:"schema"`
	FrameworkErrorCodes []struct {
		Name  string `json:"name"`
		Value int32  `json:"value"`
	} `json:"frameworkErrorCodes"`
	Routes []manifestRoute `json:"routes"`
}

func TestProtocolManifestMatchesGeneratedConstants(t *testing.T) {
	protocolRoot := filepath.Join("..", "..", "protocol")
	manifestPath := filepath.Join(protocolRoot, "ProtocolManifest.json")
	manifestBytes, err := os.ReadFile(manifestPath)
	if err != nil {
		t.Fatalf("读取协议清单失败：%v", err)
	}
	digest := sha256.Sum256(manifestBytes)
	if actual := hex.EncodeToString(digest[:]); actual != api.ProtocolManifestSHA256 {
		t.Fatalf("协议清单摘要不一致：actual=%s want=%s", actual, api.ProtocolManifestSHA256)
	}
	digestFile, err := os.ReadFile(filepath.Join(protocolRoot, "ProtocolManifest.sha256"))
	if err != nil {
		t.Fatalf("读取协议摘要文件失败：%v", err)
	}
	if strings.TrimSpace(string(digestFile)) != api.ProtocolManifestSHA256 {
		t.Fatalf("摘要文件不一致：%q", strings.TrimSpace(string(digestFile)))
	}

	var manifest protocolManifest
	if err := json.Unmarshal(manifestBytes, &manifest); err != nil {
		t.Fatalf("解析协议清单失败：%v", err)
	}
	if manifest.ProtocolVersion != api.ProtocolVersion || manifest.TGFVersion != api.TGFVersion {
		t.Fatalf("协议版本不一致：protocol=%d tgf=%s", manifest.ProtocolVersion, manifest.TGFVersion)
	}
	descriptorBytes, err := os.ReadFile(filepath.Join(protocolRoot, "generated", "framework_protocol.pb"))
	if err != nil {
		t.Fatalf("读取协议描述符失败：%v", err)
	}
	descriptorDigest := sha256.Sum256(descriptorBytes)
	if actual := hex.EncodeToString(descriptorDigest[:]); actual != manifest.Schema.DescriptorSHA256 || actual != api.ProtocolDescriptorSHA256 {
		t.Fatalf("描述符摘要不一致：actual=%s manifest=%s generated=%s", actual, manifest.Schema.DescriptorSHA256, api.ProtocolDescriptorSHA256)
	}
}

func TestProtocolManifestRoutesAndMessageIDsAreResolvable(t *testing.T) {
	manifestBytes, err := os.ReadFile(filepath.Join("..", "..", "protocol", "ProtocolManifest.json"))
	if err != nil {
		t.Fatalf("读取协议清单失败：%v", err)
	}
	var manifest protocolManifest
	if err := json.Unmarshal(manifestBytes, &manifest); err != nil {
		t.Fatalf("解析协议清单失败：%v", err)
	}

	ids := make(map[uint32]string)
	for _, route := range manifest.Routes {
		switch route.Direction {
		case "request_response":
			assertUniqueMessageID(t, ids, route.RequestMessageID, route.Route+" request")
			assertUniqueMessageID(t, ids, route.ResponseMessageID, route.Route+" response")
			assertMessageType(t, route.RequestType)
			assertMessageType(t, route.ResponseType)
		case "push":
			assertUniqueMessageID(t, ids, route.MessageID, route.Route)
			assertMessageType(t, route.MessageType)
		default:
			t.Fatalf("未知协议方向：%s", route.Direction)
		}
	}
}

func TestProtocolManifestPinsTGFGateBusyCode(t *testing.T) {
	manifestBytes, err := os.ReadFile(filepath.Join("..", "..", "protocol", "ProtocolManifest.json"))
	if err != nil {
		t.Fatalf("读取协议清单失败：%v", err)
	}
	var manifest protocolManifest
	if err := json.Unmarshal(manifestBytes, &manifest); err != nil {
		t.Fatalf("解析协议清单失败：%v", err)
	}
	for _, item := range manifest.FrameworkErrorCodes {
		if item.Name == "TGF_GATE_BUSY" {
			if item.Value != rpc.CodeGateBusy {
				t.Fatalf("TGF_GATE_BUSY 与框架源码不一致：manifest=%d framework=%d", item.Value, rpc.CodeGateBusy)
			}
			return
		}
	}
	t.Fatal("协议清单缺少 TGF_GATE_BUSY")
}

func assertUniqueMessageID(t *testing.T, ids map[uint32]string, id uint32, owner string) {
	t.Helper()
	if id == 0 {
		t.Fatalf("%s 的消息号为零", owner)
	}
	if previous, exists := ids[id]; exists {
		t.Fatalf("消息号 %d 同时分配给 %s 和 %s", id, previous, owner)
	}
	ids[id] = owner
}

func assertMessageType(t *testing.T, name string) {
	t.Helper()
	messageType, err := protoregistry.GlobalTypes.FindMessageByName(protoreflect.FullName(name))
	if err != nil || messageType == nil {
		t.Fatalf("协议消息类型不可解析：%s err=%v", name, err)
	}
}
