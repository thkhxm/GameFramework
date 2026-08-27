// protocolgen 根据协议事实源生成规范化清单和 Go 常量。
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"go/format"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"

	"google.golang.org/protobuf/proto"
	"google.golang.org/protobuf/reflect/protodesc"
	"google.golang.org/protobuf/reflect/protoreflect"
	"google.golang.org/protobuf/reflect/protoregistry"
	"google.golang.org/protobuf/types/descriptorpb"
)

const (
	directionRequestResponse = "request_response"
	directionPush            = "push"
)

var symbolPattern = regexp.MustCompile(`^[A-Z][A-Za-z0-9]*$`)

type transportSource struct {
	Kind                string `json:"kind"`
	Port                int    `json:"port"`
	Path                string `json:"path"`
	RequestEnvelope     string `json:"requestEnvelope"`
	ResponseEnvelope    string `json:"responseEnvelope"`
	HeartbeatMode       string `json:"heartbeatMode"`
	HeartbeatIntervalMS uint32 `json:"heartbeatIntervalMs"`
	HeartbeatTimeoutMS  uint32 `json:"heartbeatTimeoutMs"`
}

type schemaSource struct {
	Files           []string `json:"files"`
	ErrorEnum       string   `json:"errorEnum"`
	GoPackage       string   `json:"goPackage"`
	CSharpNamespace string   `json:"csharpNamespace"`
}

type frameworkErrorCode struct {
	Name   string `json:"name"`
	Value  int32  `json:"value"`
	Source string `json:"source"`
}

type routeSource struct {
	Symbol                 string `json:"symbol"`
	Route                  string `json:"route"`
	Direction              string `json:"direction"`
	RequestMessageID       uint32 `json:"requestMessageId,omitempty"`
	ResponseMessageID      uint32 `json:"responseMessageId,omitempty"`
	MessageID              uint32 `json:"messageId,omitempty"`
	RequestType            string `json:"requestType,omitempty"`
	ResponseType           string `json:"responseType,omitempty"`
	MessageType            string `json:"messageType,omitempty"`
	RequiresAuthentication bool   `json:"requiresAuthentication"`
}

type sourceDocument struct {
	SchemaVersion                    uint32               `json:"schemaVersion"`
	ProtocolVersion                  uint32               `json:"protocolVersion"`
	MinimumCompatibleProtocolVersion uint32               `json:"minimumCompatibleProtocolVersion"`
	TGFVersion                       string               `json:"tgfVersion"`
	Transport                        transportSource      `json:"transport"`
	Schema                           schemaSource         `json:"schema"`
	FrameworkErrorCodes              []frameworkErrorCode `json:"frameworkErrorCodes"`
	Routes                           []routeSource        `json:"routes"`
}

type schemaManifest struct {
	Files            []string `json:"files"`
	SourceSHA256     string   `json:"sourceSha256"`
	DescriptorSHA256 string   `json:"descriptorSha256"`
	ErrorEnum        string   `json:"errorEnum"`
	GoPackage        string   `json:"goPackage"`
	CSharpNamespace  string   `json:"csharpNamespace"`
}

type protocolErrorCode struct {
	Name  string `json:"name"`
	Value int32  `json:"value"`
}

type manifestDocument struct {
	SchemaVersion                    uint32               `json:"schemaVersion"`
	ProtocolVersion                  uint32               `json:"protocolVersion"`
	MinimumCompatibleProtocolVersion uint32               `json:"minimumCompatibleProtocolVersion"`
	TGFVersion                       string               `json:"tgfVersion"`
	Transport                        transportSource      `json:"transport"`
	Schema                           schemaManifest       `json:"schema"`
	ErrorCodes                       []protocolErrorCode  `json:"errorCodes"`
	FrameworkErrorCodes              []frameworkErrorCode `json:"frameworkErrorCodes"`
	Routes                           []routeSource        `json:"routes"`
}

func main() {
	var sourcePath string
	var descriptorPath string
	var manifestOutput string
	var digestOutput string
	var goOutput string
	flag.StringVar(&sourcePath, "source", "", "协议清单源文件")
	flag.StringVar(&descriptorPath, "descriptor", "", "protobuf 描述符文件")
	flag.StringVar(&manifestOutput, "manifest-out", "", "规范化清单输出")
	flag.StringVar(&digestOutput, "digest-out", "", "清单摘要输出")
	flag.StringVar(&goOutput, "go-out", "", "Go 常量输出")
	flag.Parse()

	if err := run(sourcePath, descriptorPath, manifestOutput, digestOutput, goOutput); err != nil {
		fmt.Fprintln(os.Stderr, "生成协议清单失败:", err)
		os.Exit(1)
	}
}

func run(sourcePath, descriptorPath, manifestOutput, digestOutput, goOutput string) error {
	for name, value := range map[string]string{
		"source": sourcePath, "descriptor": descriptorPath, "manifest-out": manifestOutput,
		"digest-out": digestOutput, "go-out": goOutput,
	} {
		if strings.TrimSpace(value) == "" {
			return fmt.Errorf("缺少 -%s", name)
		}
	}

	sourceBytes, err := os.ReadFile(sourcePath)
	if err != nil {
		return fmt.Errorf("读取协议源: %w", err)
	}
	var source sourceDocument
	if err := json.Unmarshal(sourceBytes, &source); err != nil {
		return fmt.Errorf("解析协议源: %w", err)
	}
	descriptorBytes, err := os.ReadFile(descriptorPath)
	if err != nil {
		return fmt.Errorf("读取描述符: %w", err)
	}
	var descriptorSet descriptorpb.FileDescriptorSet
	if err := proto.Unmarshal(descriptorBytes, &descriptorSet); err != nil {
		return fmt.Errorf("解析描述符: %w", err)
	}
	files, err := protodesc.NewFiles(&descriptorSet)
	if err != nil {
		return fmt.Errorf("装载描述符: %w", err)
	}

	errorCodes, err := validateAndCollectErrorCodes(files, source.Schema.ErrorEnum)
	if err != nil {
		return err
	}
	if err := validateSource(files, &source); err != nil {
		return err
	}

	sourceDigest, err := calculateSchemaDigest(filepath.Dir(sourcePath), source.Schema.Files)
	if err != nil {
		return err
	}
	descriptorDigest := sha256.Sum256(descriptorBytes)
	manifest := manifestDocument{
		SchemaVersion:                    source.SchemaVersion,
		ProtocolVersion:                  source.ProtocolVersion,
		MinimumCompatibleProtocolVersion: source.MinimumCompatibleProtocolVersion,
		TGFVersion:                       source.TGFVersion,
		Transport:                        source.Transport,
		Schema: schemaManifest{
			Files:            append([]string(nil), source.Schema.Files...),
			SourceSHA256:     sourceDigest,
			DescriptorSHA256: hex.EncodeToString(descriptorDigest[:]),
			ErrorEnum:        source.Schema.ErrorEnum,
			GoPackage:        source.Schema.GoPackage,
			CSharpNamespace:  source.Schema.CSharpNamespace,
		},
		ErrorCodes:          errorCodes,
		FrameworkErrorCodes: append([]frameworkErrorCode(nil), source.FrameworkErrorCodes...),
		Routes:              append([]routeSource(nil), source.Routes...),
	}
	manifestBytes, err := json.MarshalIndent(manifest, "", "  ")
	if err != nil {
		return fmt.Errorf("编码协议清单: %w", err)
	}
	manifestBytes = append(manifestBytes, '\n')
	manifestDigest := sha256.Sum256(manifestBytes)
	manifestDigestText := hex.EncodeToString(manifestDigest[:])

	if err := writeFile(manifestOutput, manifestBytes); err != nil {
		return err
	}
	if err := writeFile(digestOutput, []byte(manifestDigestText+"\n")); err != nil {
		return err
	}
	goBytes, err := renderGoConstants(&source, sourceDigest, hex.EncodeToString(descriptorDigest[:]), manifestDigestText)
	if err != nil {
		return err
	}
	return writeFile(goOutput, goBytes)
}

func validateAndCollectErrorCodes(files *protoregistry.Files, name string) ([]protocolErrorCode, error) {
	descriptor, err := files.FindDescriptorByName(protoreflect.FullName(name))
	if err != nil {
		return nil, fmt.Errorf("找不到错误码枚举 %s: %w", name, err)
	}
	enumDescriptor, ok := descriptor.(protoreflect.EnumDescriptor)
	if !ok {
		return nil, fmt.Errorf("错误码声明 %s 不是枚举", name)
	}
	result := make([]protocolErrorCode, 0, enumDescriptor.Values().Len())
	for index := 0; index < enumDescriptor.Values().Len(); index++ {
		value := enumDescriptor.Values().Get(index)
		result = append(result, protocolErrorCode{Name: string(value.Name()), Value: int32(value.Number())})
	}
	sort.Slice(result, func(left, right int) bool { return result[left].Value < result[right].Value })
	return result, nil
}

func validateSource(files *protoregistry.Files, source *sourceDocument) error {
	if source.SchemaVersion == 0 || source.ProtocolVersion == 0 || source.MinimumCompatibleProtocolVersion == 0 {
		return errors.New("schemaVersion、protocolVersion 和 minimumCompatibleProtocolVersion 必须大于零")
	}
	if source.MinimumCompatibleProtocolVersion > source.ProtocolVersion {
		return errors.New("最低兼容协议版本不能高于当前协议版本")
	}
	if source.TGFVersion != "v2.2.0" {
		return fmt.Errorf("TGF 版本必须固定为 v2.2.0，实际为 %s", source.TGFVersion)
	}
	if source.Transport.Kind != "websocket" || source.Transport.Path != "/ws" || source.Transport.Port <= 0 {
		return errors.New("当前参考服传输必须固定为 websocket://<host>:8082/ws")
	}
	if source.Transport.HeartbeatMode != "websocket-ping-pong" {
		return errors.New("WebSocket 传输心跳必须使用标准 Ping/Pong")
	}
	if source.Transport.HeartbeatIntervalMS == 0 || source.Transport.HeartbeatTimeoutMS <= source.Transport.HeartbeatIntervalMS {
		return errors.New("心跳超时必须大于非零心跳间隔")
	}

	ids := make(map[uint32]string)
	routes := make(map[string]struct{})
	symbols := make(map[string]struct{})
	for _, route := range source.Routes {
		if !symbolPattern.MatchString(route.Symbol) {
			return fmt.Errorf("非法符号名 %q", route.Symbol)
		}
		if _, exists := symbols[route.Symbol]; exists {
			return fmt.Errorf("重复符号名 %s", route.Symbol)
		}
		symbols[route.Symbol] = struct{}{}
		if !validRoute(route.Route) {
			return fmt.Errorf("非法 TGF 路由 %q", route.Route)
		}
		if _, exists := routes[route.Route]; exists {
			return fmt.Errorf("重复 TGF 路由 %s", route.Route)
		}
		routes[route.Route] = struct{}{}

		switch route.Direction {
		case directionRequestResponse:
			if route.RequestMessageID == 0 || route.ResponseMessageID == 0 {
				return fmt.Errorf("请求响应路由 %s 缺少消息号", route.Route)
			}
			if err := reserveID(ids, route.RequestMessageID, route.Route+" request"); err != nil {
				return err
			}
			if err := reserveID(ids, route.ResponseMessageID, route.Route+" response"); err != nil {
				return err
			}
			if err := requireMessage(files, route.RequestType); err != nil {
				return fmt.Errorf("路由 %s 请求类型: %w", route.Route, err)
			}
			if err := requireMessage(files, route.ResponseType); err != nil {
				return fmt.Errorf("路由 %s 响应类型: %w", route.Route, err)
			}
		case directionPush:
			if route.MessageID == 0 {
				return fmt.Errorf("推送路由 %s 缺少消息号", route.Route)
			}
			if err := reserveID(ids, route.MessageID, route.Route); err != nil {
				return err
			}
			if err := requireMessage(files, route.MessageType); err != nil {
				return fmt.Errorf("路由 %s 推送类型: %w", route.Route, err)
			}
		default:
			return fmt.Errorf("路由 %s 的方向不受支持: %s", route.Route, route.Direction)
		}
	}
	return nil
}

func validRoute(route string) bool {
	parts := strings.Split(route, ".")
	return len(parts) == 2 && parts[0] != "" && parts[1] != ""
}

func reserveID(ids map[uint32]string, id uint32, owner string) error {
	if previous, exists := ids[id]; exists {
		return fmt.Errorf("消息号 %d 同时分配给 %s 和 %s", id, previous, owner)
	}
	ids[id] = owner
	return nil
}

func requireMessage(files *protoregistry.Files, name string) error {
	descriptor, err := files.FindDescriptorByName(protoreflect.FullName(name))
	if err != nil {
		return fmt.Errorf("找不到消息 %s: %w", name, err)
	}
	if _, ok := descriptor.(protoreflect.MessageDescriptor); !ok {
		return fmt.Errorf("%s 不是 protobuf 消息", name)
	}
	return nil
}

func calculateSchemaDigest(sourceDirectory string, files []string) (string, error) {
	hash := sha256.New()
	for _, name := range files {
		path := filepath.Join(sourceDirectory, filepath.FromSlash(name))
		content, err := os.ReadFile(path)
		if err != nil {
			return "", fmt.Errorf("读取 schema %s: %w", name, err)
		}
		hash.Write([]byte(name))
		hash.Write([]byte{0})
		hash.Write(content)
		hash.Write([]byte{0})
	}
	return hex.EncodeToString(hash.Sum(nil)), nil
}

func renderGoConstants(source *sourceDocument, schemaDigest, descriptorDigest, manifestDigest string) ([]byte, error) {
	var builder strings.Builder
	builder.WriteString("// 由协议生成器生成，请勿手工修改。\n")
	builder.WriteString("package api\n\n")
	builder.WriteString("const (\n")
	fmt.Fprintf(&builder, "\tProtocolVersion uint32 = %d\n", source.ProtocolVersion)
	fmt.Fprintf(&builder, "\tMinimumCompatibleProtocolVersion uint32 = %d\n", source.MinimumCompatibleProtocolVersion)
	fmt.Fprintf(&builder, "\tTGFVersion = %q\n", source.TGFVersion)
	fmt.Fprintf(&builder, "\tProtocolSchemaSHA256 = %q\n", schemaDigest)
	fmt.Fprintf(&builder, "\tProtocolDescriptorSHA256 = %q\n", descriptorDigest)
	fmt.Fprintf(&builder, "\tProtocolManifestSHA256 = %q\n", manifestDigest)
	fmt.Fprintf(&builder, "\tGatewayWebSocketPort = %q\n", fmt.Sprintf("%d", source.Transport.Port))
	fmt.Fprintf(&builder, "\tGatewayWebSocketPath = %q\n", source.Transport.Path)
	fmt.Fprintf(&builder, "\tHeartbeatIntervalMilliseconds uint32 = %d\n", source.Transport.HeartbeatIntervalMS)
	fmt.Fprintf(&builder, "\tHeartbeatTimeoutMilliseconds uint32 = %d\n", source.Transport.HeartbeatTimeoutMS)
	for _, route := range source.Routes {
		fmt.Fprintf(&builder, "\tRoute%s = %q\n", route.Symbol, route.Route)
		if route.Direction == directionRequestResponse {
			fmt.Fprintf(&builder, "\tMessageID%sRequest uint32 = %d\n", route.Symbol, route.RequestMessageID)
			fmt.Fprintf(&builder, "\tMessageID%sResponse uint32 = %d\n", route.Symbol, route.ResponseMessageID)
		} else {
			fmt.Fprintf(&builder, "\tMessageID%s uint32 = %d\n", route.Symbol, route.MessageID)
		}
	}
	builder.WriteString(")\n")
	formatted, err := format.Source([]byte(builder.String()))
	if err != nil {
		return nil, fmt.Errorf("格式化 Go 常量: %w", err)
	}
	return formatted, nil
}

func writeFile(path string, content []byte) error {
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return fmt.Errorf("创建输出目录 %s: %w", filepath.Dir(path), err)
	}
	if err := os.WriteFile(path, content, 0o644); err != nil {
		return fmt.Errorf("写入 %s: %w", path, err)
	}
	return nil
}
