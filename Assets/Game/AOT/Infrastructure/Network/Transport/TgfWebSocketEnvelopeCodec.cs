using System;
using System.IO;
using System.IO.Compression;
using Google.Protobuf;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 按 tgf v2.2.0 rpc/ws.proto 的固定字段号编码 WSMessage，并解码 WSResponse。
    /// </summary>
    public sealed class TgfWebSocketEnvelopeCodec
    {
        private const int ModuleFieldNumber = 1;
        private const int ServiceNameFieldNumber = 2;
        private const int RequestDataFieldNumber = 3;
        private const int RequestIdFieldNumber = 4;

        private const int MessageTypeFieldNumber = 1;
        private const int ResponseDataFieldNumber = 2;
        private const int ResponseRequestIdFieldNumber = 3;
        private const int ResponseCodeFieldNumber = 4;
        private const int ResponseZipFieldNumber = 5;

        private readonly int maximumFrameBytes;

        public TgfWebSocketEnvelopeCodec(int maximumFrameBytes)
        {
            if (maximumFrameBytes < 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            }

            this.maximumFrameBytes = maximumFrameBytes;
        }

        public byte[] EncodeRequest(string route, byte[] payload, int requestId)
        {
            if (string.IsNullOrWhiteSpace(route))
            {
                throw new ArgumentException("TGF 路由不能为空。", nameof(route));
            }
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            if (requestId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(requestId), "请求关联号必须为正整数。");
            }

            var separator = route.IndexOf('.');
            if (separator <= 0 || separator >= route.Length - 1 || route.IndexOf('.', separator + 1) >= 0)
            {
                throw new ArgumentException("TGF 路由必须采用 module.Method 格式。", nameof(route));
            }

            using (var stream = new MemoryStream())
            {
                var output = new CodedOutputStream(stream, true);
                output.WriteTag(ModuleFieldNumber, WireFormat.WireType.LengthDelimited);
                output.WriteString(route.Substring(0, separator));
                output.WriteTag(ServiceNameFieldNumber, WireFormat.WireType.LengthDelimited);
                output.WriteString(route.Substring(separator + 1));
                if (payload.Length > 0)
                {
                    output.WriteTag(RequestDataFieldNumber, WireFormat.WireType.LengthDelimited);
                    output.WriteBytes(ByteString.CopyFrom(payload));
                }
                output.WriteTag(RequestIdFieldNumber, WireFormat.WireType.Varint);
                output.WriteInt32(requestId);
                output.Flush();
                var result = stream.ToArray();
                if (result.Length > maximumFrameBytes)
                {
                    throw new InvalidDataException("TGF 请求帧超过客户端上限。");
                }

                return result;
            }
        }

        public TgfWebSocketResponseFrame DecodeResponse(byte[] frame)
        {
            if (frame == null)
            {
                throw new ArgumentNullException(nameof(frame));
            }
            if (frame.Length == 0 || frame.Length > maximumFrameBytes)
            {
                throw new InvalidDataException("TGF 响应帧为空或超过客户端上限。");
            }

            string messageType = string.Empty;
            byte[] data = Array.Empty<byte>();
            var requestId = 0;
            var code = 0;
            var compressed = false;
            var input = new CodedInputStream(frame);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                switch (WireFormat.GetTagFieldNumber(tag))
                {
                    case MessageTypeFieldNumber:
                        RequireWireType(tag, WireFormat.WireType.LengthDelimited);
                        messageType = input.ReadString();
                        break;
                    case ResponseDataFieldNumber:
                        RequireWireType(tag, WireFormat.WireType.LengthDelimited);
                        data = input.ReadBytes().ToByteArray();
                        break;
                    case ResponseRequestIdFieldNumber:
                        RequireWireType(tag, WireFormat.WireType.Varint);
                        requestId = input.ReadInt32();
                        break;
                    case ResponseCodeFieldNumber:
                        RequireWireType(tag, WireFormat.WireType.Varint);
                        code = input.ReadInt32();
                        break;
                    case ResponseZipFieldNumber:
                        RequireWireType(tag, WireFormat.WireType.Varint);
                        compressed = input.ReadBool();
                        break;
                    default:
                        input.SkipLastField();
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(messageType))
            {
                throw new InvalidDataException("TGF WSResponse 缺少 messageType。");
            }
            if (requestId < 0)
            {
                throw new InvalidDataException("TGF WSResponse 的 reqId 不能为负数。");
            }

            var decodedData = compressed ? DecompressGZip(data) : data;
            return new TgfWebSocketResponseFrame(messageType, decodedData, requestId, code, compressed);
        }

        /// <summary>
        /// 仅供确定性测试和本地传输替身构造服务端响应包络。
        /// </summary>
        public byte[] EncodeResponseForTesting(string messageType, byte[] payload, int requestId, int code, bool compress)
        {
            if (string.IsNullOrWhiteSpace(messageType))
            {
                throw new ArgumentException("消息类型不能为空。", nameof(messageType));
            }
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            if (requestId < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(requestId));
            }

            var encodedPayload = compress ? CompressGZip(payload) : payload;
            using (var stream = new MemoryStream())
            {
                var output = new CodedOutputStream(stream, true);
                output.WriteTag(MessageTypeFieldNumber, WireFormat.WireType.LengthDelimited);
                output.WriteString(messageType);
                if (encodedPayload.Length > 0)
                {
                    output.WriteTag(ResponseDataFieldNumber, WireFormat.WireType.LengthDelimited);
                    output.WriteBytes(ByteString.CopyFrom(encodedPayload));
                }
                if (requestId != 0)
                {
                    output.WriteTag(ResponseRequestIdFieldNumber, WireFormat.WireType.Varint);
                    output.WriteInt32(requestId);
                }
                if (code != 0)
                {
                    output.WriteTag(ResponseCodeFieldNumber, WireFormat.WireType.Varint);
                    output.WriteInt32(code);
                }
                if (compress)
                {
                    output.WriteTag(ResponseZipFieldNumber, WireFormat.WireType.Varint);
                    output.WriteBool(true);
                }
                output.Flush();
                return stream.ToArray();
            }
        }

        private static void RequireWireType(uint tag, WireFormat.WireType expected)
        {
            if (WireFormat.GetTagWireType(tag) != expected)
            {
                throw new InvalidDataException("TGF WebSocket 包络字段 wire type 不合法。");
            }
        }

        private byte[] DecompressGZip(byte[] compressed)
        {
            try
            {
                using (var input = new MemoryStream(compressed, false))
                using (var gzip = new GZipStream(input, CompressionMode.Decompress, false))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    int read;
                    while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        if (output.Length > maximumFrameBytes)
                        {
                            throw new InvalidDataException("TGF 解压后响应超过客户端上限。");
                        }
                    }

                    return output.ToArray();
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new InvalidDataException("TGF GZip 响应解压失败。", exception);
            }
        }

        private static byte[] CompressGZip(byte[] payload)
        {
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    gzip.Write(payload, 0, payload.Length);
                }

                return output.ToArray();
            }
        }
    }
}
