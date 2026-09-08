using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace TGF.Game.SDK.Authentication.Apple
{
    /// <summary>
    /// Apple 原生桥的固定响应状态；枚举值不跨出该可选包。
    /// </summary>
    internal enum AppleNativeResponseStatus
    {
        Succeeded = 1,
        Cancelled = 2,
        Failed = 3,
        ProtocolFailure = 4,
    }

    /// <summary>
    /// 原生桥仅传递安全的数字失败码，绝不传递 NSError 文本或敏感字段。
    /// </summary>
    internal enum AppleNativeFailureCode
    {
        None = 0,
        Unsupported = 1,
        NotInteractive = 2,
        InvalidResponse = 3,
        NotHandled = 4,
        CredentialUnavailable = 5,
        StateMismatch = 6,
        CancelledByBridge = 7,
        InvalidRequest = 8,
        Busy = 9,
        Unknown = 10,
    }

    /// <summary>
    /// 已完成的原生桥结果。成功时才保留短生命周期凭据；其字符串不可写入日志。
    /// </summary>
    internal sealed class AppleNativeResponse
    {
        private AppleNativeResponse(
            string requestId,
            AppleNativeResponseStatus status,
            string subjectId,
            string identityToken,
            string authorizationCode,
            string state,
            AppleNativeFailureCode failureCode)
        {
            RequestId = requestId;
            Status = status;
            SubjectId = subjectId;
            IdentityToken = identityToken;
            AuthorizationCode = authorizationCode;
            State = state;
            FailureCode = failureCode;
        }

        public string RequestId { get; }

        public AppleNativeResponseStatus Status { get; }

        public string SubjectId { get; }

        public string IdentityToken { get; }

        public string AuthorizationCode { get; }

        public string State { get; }

        public AppleNativeFailureCode FailureCode { get; }

        public static AppleNativeResponse Succeeded(
            string requestId,
            string subjectId,
            string identityToken,
            string authorizationCode,
            string state)
        {
            return new AppleNativeResponse(
                requestId,
                AppleNativeResponseStatus.Succeeded,
                subjectId,
                identityToken,
                authorizationCode,
                state,
                AppleNativeFailureCode.None);
        }

        public static AppleNativeResponse Cancelled(string requestId)
        {
            return new AppleNativeResponse(
                requestId,
                AppleNativeResponseStatus.Cancelled,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                AppleNativeFailureCode.CancelledByBridge);
        }

        public static AppleNativeResponse Failed(
            string requestId,
            AppleNativeFailureCode failureCode)
        {
            return new AppleNativeResponse(
                requestId,
                AppleNativeResponseStatus.Failed,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                failureCode);
        }

        public static AppleNativeResponse ProtocolFailure(string requestId)
        {
            return new AppleNativeResponse(
                requestId,
                AppleNativeResponseStatus.ProtocolFailure,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                AppleNativeFailureCode.Unknown);
        }
    }

    /// <summary>
    /// 将取消、原生开始和终态提交的竞争压缩为可测试的一次性门。
    /// </summary>
    internal sealed class AppleAuthorizationTransactionGate
    {
        private int nativeStarted;
        private int cancellationRequested;
        private int cancellationRetirementScheduled;
        private int terminal;

        public bool IsTerminal => Volatile.Read(ref terminal) != 0;

        public bool MarkNativeStarted()
        {
            Interlocked.Exchange(ref nativeStarted, 1);
            return Volatile.Read(ref cancellationRequested) != 0 && !IsTerminal;
        }

        public bool RequestCancellation(out bool cancelNative)
        {
            cancelNative = false;
            if (IsTerminal)
            {
                return false;
            }

            Interlocked.Exchange(ref cancellationRequested, 1);
            cancelNative = Volatile.Read(ref nativeStarted) != 0 && !IsTerminal;
            return Interlocked.CompareExchange(
                ref cancellationRetirementScheduled,
                1,
                0) == 0;
        }

        public bool TryComplete()
        {
            return Interlocked.CompareExchange(ref terminal, 1, 0) == 0;
        }
    }

    /// <summary>
    /// 仅处理固定白名单 JSON 的桥接协议，避免通用对象反序列化与意外字段穿透。
    /// </summary>
    internal static class AppleAuthenticationProtocol
    {
        internal const int SchemaVersion = 1;
        internal const int MaximumRequestPayloadBytes = 8192;
        internal const int MaximumResponsePayloadBytes = 98304;
        internal const int MaximumRequestIdLength = 32;
        internal const int MaximumSubjectIdLength = 512;
        internal const int MaximumTokenLength = 32768;
        internal const int MaximumStateLength = 2048;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string CreateRequestPayload(
            string requestId,
            string nonce,
            string state,
            bool requestEmail,
            bool requestFullName)
        {
            if (!IsRequestId(requestId))
            {
                throw new ArgumentException("Apple 认证请求标识格式无效。", nameof(requestId));
            }

            if (!IsOpaqueValue(nonce, MaximumStateLength) || !IsOpaqueValue(state, MaximumStateLength))
            {
                throw new ArgumentException("Apple 认证 nonce 与 state 必须为非空且受长度约束的值。");
            }

            var builder = new StringBuilder(256);
            builder.Append('{');
            AppendNameAndInteger(builder, "schemaVersion", SchemaVersion, false);
            AppendNameAndString(builder, "requestId", requestId, true);
            AppendNameAndString(builder, "nonce", nonce, true);
            AppendNameAndString(builder, "state", state, true);
            AppendNameAndBoolean(builder, "requestEmail", requestEmail, true);
            AppendNameAndBoolean(builder, "requestFullName", requestFullName, true);
            builder.Append('}');

            var payload = builder.ToString();
            if (StrictUtf8.GetByteCount(payload) > MaximumRequestPayloadBytes)
            {
                throw new ArgumentException("Apple 原生桥请求超过允许的 UTF-8 长度。");
            }

            return payload;
        }

        public static bool TryParseNativeResponse(
            byte[] utf8Payload,
            out AppleNativeResponse response)
        {
            response = null;
            if (utf8Payload == null
                || utf8Payload.Length == 0
                || utf8Payload.Length > MaximumResponsePayloadBytes)
            {
                return false;
            }

            string payload;
            try
            {
                payload = StrictUtf8.GetString(utf8Payload);
            }
            catch (DecoderFallbackException)
            {
                return false;
            }

            if (!AppleJsonObjectReader.TryReadObject(payload, out var values))
            {
                return false;
            }

            if (!TryGetString(values, "requestId", out var requestId)
                || !IsRequestId(requestId))
            {
                return false;
            }

            if (!HasOnlyAllowedKeys(values))
            {
                response = AppleNativeResponse.ProtocolFailure(requestId);
                return true;
            }

            if (!TryGetInteger(values, "schemaVersion", out var schemaVersion)
                || schemaVersion != SchemaVersion
                || !TryGetString(values, "status", out var status))
            {
                response = AppleNativeResponse.ProtocolFailure(requestId);
                return true;
            }

            switch (status)
            {
                case "succeeded":
                    if (values.Count != 7
                        || !TryGetString(values, "subjectId", out var subjectId)
                        || !TryGetString(values, "identityToken", out var identityToken)
                        || !TryGetString(values, "authorizationCode", out var authorizationCode)
                        || !TryGetString(values, "state", out var state)
                        || !IsNonSensitiveIdentifier(subjectId, MaximumSubjectIdLength)
                        || !IsOpaqueValue(identityToken, MaximumTokenLength)
                        || !IsOpaqueValue(authorizationCode, MaximumTokenLength)
                        || !IsOpaqueValue(state, MaximumStateLength))
                    {
                        response = AppleNativeResponse.ProtocolFailure(requestId);
                        return true;
                    }

                    response = AppleNativeResponse.Succeeded(
                        requestId,
                        subjectId,
                        identityToken,
                        authorizationCode,
                        state);
                    return true;
                case "cancelled":
                    if (values.Count != 3)
                    {
                        response = AppleNativeResponse.ProtocolFailure(requestId);
                        return true;
                    }

                    response = AppleNativeResponse.Cancelled(requestId);
                    return true;
                case "failed":
                    if (values.Count != 4
                        || !TryGetInteger(values, "failureCode", out var failureCode)
                        || !Enum.IsDefined(
                            typeof(AppleNativeFailureCode),
                            failureCode)
                        || failureCode == (int)AppleNativeFailureCode.None)
                    {
                        response = AppleNativeResponse.ProtocolFailure(requestId);
                        return true;
                    }

                    response = AppleNativeResponse.Failed(
                        requestId,
                        (AppleNativeFailureCode)failureCode);
                    return true;
                default:
                    response = AppleNativeResponse.ProtocolFailure(requestId);
                    return true;
            }
        }

        public static bool IsRequestId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != MaximumRequestIdLength)
            {
                return false;
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                var isLowerHex = character >= 'a' && character <= 'f';
                var isDigit = character >= '0' && character <= '9';
                if (!isLowerHex && !isDigit)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool HasOnlyAllowedKeys(
            IReadOnlyDictionary<string, AppleJsonValue> values)
        {
            foreach (var pair in values)
            {
                switch (pair.Key)
                {
                    case "schemaVersion":
                    case "requestId":
                    case "status":
                    case "subjectId":
                    case "identityToken":
                    case "authorizationCode":
                    case "state":
                    case "failureCode":
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        private static bool TryGetString(
            IReadOnlyDictionary<string, AppleJsonValue> values,
            string key,
            out string value)
        {
            value = string.Empty;
            if (!values.TryGetValue(key, out var candidate)
                || candidate.Kind != AppleJsonValueKind.String)
            {
                return false;
            }

            value = candidate.StringValue;
            return true;
        }

        private static bool TryGetInteger(
            IReadOnlyDictionary<string, AppleJsonValue> values,
            string key,
            out int value)
        {
            value = default;
            if (!values.TryGetValue(key, out var candidate)
                || candidate.Kind != AppleJsonValueKind.Integer)
            {
                return false;
            }

            value = candidate.IntegerValue;
            return true;
        }

        private static bool IsOpaqueValue(string value, int maximumLength)
        {
            return !string.IsNullOrEmpty(value)
                && value.Length <= maximumLength
                && value.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0
                && HasValidUtf16(value);
        }

        private static bool IsNonSensitiveIdentifier(string value, int maximumLength)
        {
            return IsOpaqueValue(value, maximumLength)
                && !string.IsNullOrWhiteSpace(value);
        }

        private static bool HasValidUtf16(string value)
        {
            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (char.IsHighSurrogate(character))
                {
                    if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                    {
                        return false;
                    }

                    index++;
                }
                else if (char.IsLowSurrogate(character))
                {
                    return false;
                }
            }

            return true;
        }

        private static void AppendNameAndString(
            StringBuilder builder,
            string name,
            string value,
            bool prependComma)
        {
            if (prependComma)
            {
                builder.Append(',');
            }

            AppendJsonString(builder, name);
            builder.Append(':');
            AppendJsonString(builder, value);
        }

        private static void AppendNameAndInteger(
            StringBuilder builder,
            string name,
            int value,
            bool prependComma)
        {
            if (prependComma)
            {
                builder.Append(',');
            }

            AppendJsonString(builder, name);
            builder.Append(':');
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendNameAndBoolean(
            StringBuilder builder,
            string name,
            bool value,
            bool prependComma)
        {
            if (prependComma)
            {
                builder.Append(',');
            }

            AppendJsonString(builder, name);
            builder.Append(':');
            builder.Append(value ? "true" : "false");
        }

        private static void AppendJsonString(StringBuilder builder, string value)
        {
            builder.Append('"');
            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\b':
                        builder.Append("\\b");
                        break;
                    case '\f':
                        builder.Append("\\f");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < 0x20)
                        {
                            builder.Append("\\u");
                            builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(character);
                        }

                        break;
                }
            }

            builder.Append('"');
        }
    }

    internal enum AppleJsonValueKind
    {
        String = 1,
        Integer = 2,
        Boolean = 3,
    }

    internal readonly struct AppleJsonValue
    {
        private AppleJsonValue(
            AppleJsonValueKind kind,
            string stringValue,
            int integerValue,
            bool booleanValue)
        {
            Kind = kind;
            StringValue = stringValue;
            IntegerValue = integerValue;
            BooleanValue = booleanValue;
        }

        public AppleJsonValueKind Kind { get; }

        public string StringValue { get; }

        public int IntegerValue { get; }

        public bool BooleanValue { get; }

        public static AppleJsonValue FromString(string value)
        {
            return new AppleJsonValue(AppleJsonValueKind.String, value, default, default);
        }

        public static AppleJsonValue FromInteger(int value)
        {
            return new AppleJsonValue(AppleJsonValueKind.Integer, string.Empty, value, default);
        }

        public static AppleJsonValue FromBoolean(bool value)
        {
            return new AppleJsonValue(AppleJsonValueKind.Boolean, string.Empty, default, value);
        }
    }

    /// <summary>
    /// 只接受顶层对象、字符串、整数和布尔值的最小 JSON 读取器。
    /// </summary>
    internal sealed class AppleJsonObjectReader
    {
        private readonly string source;
        private int index;

        private AppleJsonObjectReader(string source)
        {
            this.source = source;
        }

        public static bool TryReadObject(
            string source,
            out IReadOnlyDictionary<string, AppleJsonValue> values)
        {
            values = null;
            if (string.IsNullOrEmpty(source))
            {
                return false;
            }

            var reader = new AppleJsonObjectReader(source);
            return reader.TryRead(out values);
        }

        private bool TryRead(out IReadOnlyDictionary<string, AppleJsonValue> values)
        {
            values = null;
            SkipWhitespace();
            if (!Consume('{'))
            {
                return false;
            }

            var result = new Dictionary<string, AppleJsonValue>(StringComparer.Ordinal);
            SkipWhitespace();
            if (Consume('}'))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (!TryReadString(out var key) || string.IsNullOrEmpty(key))
                {
                    return false;
                }

                SkipWhitespace();
                if (!Consume(':'))
                {
                    return false;
                }

                SkipWhitespace();
                if (!TryReadValue(out var value) || result.ContainsKey(key))
                {
                    return false;
                }

                result.Add(key, value);

                SkipWhitespace();
                if (Consume('}'))
                {
                    break;
                }

                if (!Consume(','))
                {
                    return false;
                }
            }

            SkipWhitespace();
            if (index != source.Length)
            {
                return false;
            }

            values = result;
            return true;
        }

        private bool TryReadValue(out AppleJsonValue value)
        {
            value = default;
            if (Peek() == '"')
            {
                if (!TryReadString(out var stringValue))
                {
                    return false;
                }

                value = AppleJsonValue.FromString(stringValue);
                return true;
            }

            if (TryConsumeLiteral("true"))
            {
                value = AppleJsonValue.FromBoolean(true);
                return true;
            }

            if (TryConsumeLiteral("false"))
            {
                value = AppleJsonValue.FromBoolean(false);
                return true;
            }

            return TryReadInteger(out value);
        }

        private bool TryReadInteger(out AppleJsonValue value)
        {
            value = default;
            var start = index;
            if (Peek() == '-')
            {
                index++;
            }

            if (index >= source.Length || source[index] < '0' || source[index] > '9')
            {
                return false;
            }

            if (source[index] == '0')
            {
                index++;
                if (index < source.Length && source[index] >= '0' && source[index] <= '9')
                {
                    return false;
                }
            }
            else
            {
                while (index < source.Length && source[index] >= '0' && source[index] <= '9')
                {
                    index++;
                }
            }

            if (!int.TryParse(
                    source.Substring(start, index - start),
                    NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var parsed))
            {
                return false;
            }

            value = AppleJsonValue.FromInteger(parsed);
            return true;
        }

        private bool TryReadString(out string value)
        {
            value = string.Empty;
            if (!Consume('"'))
            {
                return false;
            }

            var builder = new StringBuilder();
            while (index < source.Length)
            {
                var character = source[index++];
                if (character == '"')
                {
                    value = builder.ToString();
                    return true;
                }

                if (character < 0x20)
                {
                    return false;
                }

                if (character != '\\')
                {
                    builder.Append(character);
                    continue;
                }

                if (index >= source.Length)
                {
                    return false;
                }

                switch (source[index++])
                {
                    case '"':
                        builder.Append('"');
                        break;
                    case '\\':
                        builder.Append('\\');
                        break;
                    case '/':
                        builder.Append('/');
                        break;
                    case 'b':
                        builder.Append('\b');
                        break;
                    case 'f':
                        builder.Append('\f');
                        break;
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    case 'u':
                        if (!TryReadUnicodeEscape(out var unicodeCharacter))
                        {
                            return false;
                        }

                        builder.Append(unicodeCharacter);
                        break;
                    default:
                        return false;
                }
            }

            return false;
        }

        private bool TryReadUnicodeEscape(out char value)
        {
            value = default;
            if (index + 4 > source.Length)
            {
                return false;
            }

            var hexadecimal = source.Substring(index, 4);
            index += 4;
            if (!ushort.TryParse(
                    hexadecimal,
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out var parsed))
            {
                return false;
            }

            value = (char)parsed;
            return true;
        }

        private bool TryConsumeLiteral(string literal)
        {
            if (index + literal.Length > source.Length
                || !string.Equals(
                    source.Substring(index, literal.Length),
                    literal,
                    StringComparison.Ordinal))
            {
                return false;
            }

            index += literal.Length;
            return true;
        }

        private void SkipWhitespace()
        {
            while (index < source.Length)
            {
                var character = source[index];
                if (character != ' ' && character != '\t' && character != '\r' && character != '\n')
                {
                    return;
                }

                index++;
            }
        }

        private bool Consume(char expected)
        {
            if (Peek() != expected)
            {
                return false;
            }

            index++;
            return true;
        }

        private char Peek()
        {
            return index < source.Length ? source[index] : '\0';
        }
    }
}
