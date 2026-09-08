using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TGF.Game.Editor.ThirdPartySdk
{
    internal enum SdkJsonKind
    {
        Null,
        Boolean,
        Number,
        String,
        Array,
        Object,
    }

    /// <summary>
    /// 只供 SDK 构建门禁读取已由规范工具验证过的 JSON；仍拒绝重复字段与类型漂移。
    /// </summary>
    internal sealed class SdkJsonValue
    {
        private SdkJsonValue(
            SdkJsonKind kind,
            string scalar,
            bool boolean,
            IReadOnlyList<SdkJsonValue> array,
            IReadOnlyDictionary<string, SdkJsonValue> properties)
        {
            Kind = kind;
            Scalar = scalar;
            Boolean = boolean;
            Array = array;
            Properties = properties;
        }

        public SdkJsonKind Kind { get; }

        public string Scalar { get; }

        public bool Boolean { get; }

        public IReadOnlyList<SdkJsonValue> Array { get; }

        public IReadOnlyDictionary<string, SdkJsonValue> Properties { get; }

        public static SdkJsonValue Null()
        {
            return new SdkJsonValue(SdkJsonKind.Null, null, false, null, null);
        }

        public static SdkJsonValue FromBoolean(bool value)
        {
            return new SdkJsonValue(SdkJsonKind.Boolean, null, value, null, null);
        }

        public static SdkJsonValue FromNumber(string value)
        {
            return new SdkJsonValue(SdkJsonKind.Number, value, false, null, null);
        }

        public static SdkJsonValue FromString(string value)
        {
            return new SdkJsonValue(SdkJsonKind.String, value, false, null, null);
        }

        public static SdkJsonValue FromArray(IReadOnlyList<SdkJsonValue> value)
        {
            return new SdkJsonValue(SdkJsonKind.Array, null, false, value, null);
        }

        public static SdkJsonValue FromObject(
            IReadOnlyDictionary<string, SdkJsonValue> value)
        {
            return new SdkJsonValue(SdkJsonKind.Object, null, false, null, value);
        }

        public SdkJsonValue RequireProperty(string name, string jsonPath)
        {
            RequireKind(SdkJsonKind.Object, jsonPath);
            if (!Properties.TryGetValue(name, out var value))
            {
                throw new InvalidDataException($"{jsonPath} 缺少字段：{name}。");
            }

            return value;
        }

        public bool TryGetProperty(string name, out SdkJsonValue value)
        {
            if (Kind != SdkJsonKind.Object)
            {
                value = null;
                return false;
            }

            return Properties.TryGetValue(name, out value);
        }

        public string RequireString(string jsonPath)
        {
            RequireKind(SdkJsonKind.String, jsonPath);
            if (string.IsNullOrWhiteSpace(Scalar))
            {
                throw new InvalidDataException($"{jsonPath} 必须是非空字符串。");
            }

            return Scalar;
        }

        public string ReadNullableString(string jsonPath)
        {
            if (Kind == SdkJsonKind.Null)
            {
                return null;
            }

            return RequireString(jsonPath);
        }

        public int RequireInt32(string jsonPath)
        {
            RequireKind(SdkJsonKind.Number, jsonPath);
            if (!int.TryParse(
                    Scalar,
                    NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var value))
            {
                throw new InvalidDataException($"{jsonPath} 必须是 32 位整数。");
            }

            return value;
        }

        public bool RequireBoolean(string jsonPath)
        {
            RequireKind(SdkJsonKind.Boolean, jsonPath);
            return Boolean;
        }

        public IReadOnlyList<SdkJsonValue> RequireArray(string jsonPath)
        {
            RequireKind(SdkJsonKind.Array, jsonPath);
            return Array;
        }

        public IReadOnlyDictionary<string, SdkJsonValue> RequireObject(string jsonPath)
        {
            RequireKind(SdkJsonKind.Object, jsonPath);
            return Properties;
        }

        private void RequireKind(SdkJsonKind expected, string jsonPath)
        {
            if (Kind != expected)
            {
                throw new InvalidDataException(
                    $"{jsonPath} 的 JSON 类型为 {Kind}，期望 {expected}。");
            }
        }
    }

    internal static class SdkStrictJson
    {
        public static SdkJsonValue ParseFile(string path, bool requireUtf8Lf)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("SDK JSON 文件不存在。", path);
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
            {
                throw new InvalidDataException($"SDK JSON 文件为空：{path}。");
            }

            if (bytes.Length >= 3
                && bytes[0] == 0xef
                && bytes[1] == 0xbb
                && bytes[2] == 0xbf)
            {
                throw new InvalidDataException($"SDK JSON 不得包含 UTF-8 BOM：{path}。");
            }

            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException($"SDK JSON 不是有效 UTF-8：{path}。", exception);
            }

            if (requireUtf8Lf && text.IndexOf('\r') >= 0)
            {
                throw new InvalidDataException($"SDK JSON 只能使用 LF 换行：{path}。");
            }

            return ParseText(text, path);
        }

        public static SdkJsonValue ParseText(string text, string sourceName)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            var parser = new Parser(text, sourceName ?? "SDK JSON 文本");
            return parser.Parse();
        }

        private sealed class Parser
        {
            private const int MaximumDepth = 64;
            private readonly string source;
            private readonly string sourceName;
            private int offset;

            public Parser(string source, string sourceName)
            {
                this.source = source;
                this.sourceName = sourceName;
            }

            public SdkJsonValue Parse()
            {
                SkipWhitespace();
                var value = ParseValue(0);
                SkipWhitespace();
                if (offset != source.Length)
                {
                    Fail("根值后存在多余内容");
                }

                return value;
            }

            private SdkJsonValue ParseValue(int depth)
            {
                if (depth > MaximumDepth)
                {
                    Fail($"嵌套深度超过 {MaximumDepth}");
                }

                if (offset >= source.Length)
                {
                    Fail("值意外结束");
                }

                switch (source[offset])
                {
                    case '{':
                        return ParseObject(depth + 1);
                    case '[':
                        return ParseArray(depth + 1);
                    case '"':
                        return SdkJsonValue.FromString(ParseString());
                    case 't':
                        ReadLiteral("true");
                        return SdkJsonValue.FromBoolean(true);
                    case 'f':
                        ReadLiteral("false");
                        return SdkJsonValue.FromBoolean(false);
                    case 'n':
                        ReadLiteral("null");
                        return SdkJsonValue.Null();
                    default:
                        if (source[offset] == '-' || IsDigit(source[offset]))
                        {
                            return SdkJsonValue.FromNumber(ParseNumber());
                        }

                        Fail("无法识别的值");
                        return null;
                }
            }

            private SdkJsonValue ParseObject(int depth)
            {
                Expect('{');
                SkipWhitespace();
                var properties = new Dictionary<string, SdkJsonValue>(
                    StringComparer.Ordinal);
                if (TryConsume('}'))
                {
                    return SdkJsonValue.FromObject(properties);
                }

                while (true)
                {
                    if (offset >= source.Length || source[offset] != '"')
                    {
                        Fail("对象字段名必须是字符串");
                    }

                    var name = ParseString();
                    if (properties.ContainsKey(name))
                    {
                        Fail($"对象包含重复字段 {name}");
                    }

                    SkipWhitespace();
                    Expect(':');
                    SkipWhitespace();
                    properties.Add(name, ParseValue(depth));
                    SkipWhitespace();
                    if (TryConsume('}'))
                    {
                        break;
                    }

                    Expect(',');
                    SkipWhitespace();
                }

                return SdkJsonValue.FromObject(properties);
            }

            private SdkJsonValue ParseArray(int depth)
            {
                Expect('[');
                SkipWhitespace();
                var values = new List<SdkJsonValue>();
                if (TryConsume(']'))
                {
                    return SdkJsonValue.FromArray(values);
                }

                while (true)
                {
                    values.Add(ParseValue(depth));
                    SkipWhitespace();
                    if (TryConsume(']'))
                    {
                        break;
                    }

                    Expect(',');
                    SkipWhitespace();
                }

                return SdkJsonValue.FromArray(values);
            }

            private string ParseString()
            {
                Expect('"');
                var builder = new StringBuilder();
                while (offset < source.Length)
                {
                    var character = source[offset++];
                    if (character == '"')
                    {
                        return builder.ToString();
                    }

                    if (character < 0x20)
                    {
                        Fail("字符串包含未转义控制字符");
                    }

                    if (character != '\\')
                    {
                        builder.Append(character);
                        continue;
                    }

                    if (offset >= source.Length)
                    {
                        Fail("字符串转义意外结束");
                    }

                    var escape = source[offset++];
                    switch (escape)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u': builder.Append(ReadUnicodeEscape()); break;
                        default:
                            Fail($"不支持的字符串转义 \\{escape}");
                            break;
                    }
                }

                Fail("字符串缺少结束引号");
                return null;
            }

            private char ReadUnicodeEscape()
            {
                if (offset + 4 > source.Length)
                {
                    Fail("Unicode 转义长度不足");
                }

                var value = 0;
                for (var index = 0; index < 4; index++)
                {
                    var digit = HexValue(source[offset++]);
                    if (digit < 0)
                    {
                        Fail("Unicode 转义包含非十六进制字符");
                    }

                    value = (value << 4) | digit;
                }

                return (char)value;
            }

            private string ParseNumber()
            {
                var start = offset;
                TryConsume('-');
                if (TryConsume('0'))
                {
                    if (offset < source.Length && IsDigit(source[offset]))
                    {
                        Fail("数字不得包含前导零");
                    }
                }
                else
                {
                    ReadDigits("数字缺少整数部分");
                }

                if (TryConsume('.'))
                {
                    ReadDigits("数字缺少小数部分");
                }

                if (offset < source.Length
                    && (source[offset] == 'e' || source[offset] == 'E'))
                {
                    offset++;
                    if (offset < source.Length
                        && (source[offset] == '+' || source[offset] == '-'))
                    {
                        offset++;
                    }

                    ReadDigits("数字缺少指数部分");
                }

                return source.Substring(start, offset - start);
            }

            private void ReadDigits(string error)
            {
                var start = offset;
                while (offset < source.Length && IsDigit(source[offset]))
                {
                    offset++;
                }

                if (start == offset)
                {
                    Fail(error);
                }
            }

            private void ReadLiteral(string literal)
            {
                if (offset + literal.Length > source.Length
                    || !string.Equals(
                        source.Substring(offset, literal.Length),
                        literal,
                        StringComparison.Ordinal))
                {
                    Fail($"无效字面量，期望 {literal}");
                }

                offset += literal.Length;
            }

            private bool TryConsume(char expected)
            {
                if (offset < source.Length && source[offset] == expected)
                {
                    offset++;
                    return true;
                }

                return false;
            }

            private void Expect(char expected)
            {
                if (!TryConsume(expected))
                {
                    Fail($"期望字符 {expected}");
                }
            }

            private void SkipWhitespace()
            {
                while (offset < source.Length)
                {
                    var character = source[offset];
                    if (character != ' '
                        && character != '\t'
                        && character != '\n'
                        && character != '\r')
                    {
                        break;
                    }

                    offset++;
                }
            }

            private void Fail(string message)
            {
                throw new InvalidDataException(
                    $"JSON 解析失败：{sourceName}，偏移 {offset}，{message}。");
            }

            private static bool IsDigit(char character)
            {
                return character >= '0' && character <= '9';
            }

            private static int HexValue(char character)
            {
                if (character >= '0' && character <= '9')
                {
                    return character - '0';
                }

                if (character >= 'a' && character <= 'f')
                {
                    return character - 'a' + 10;
                }

                if (character >= 'A' && character <= 'F')
                {
                    return character - 'A' + 10;
                }

                return -1;
            }
        }
    }
}
