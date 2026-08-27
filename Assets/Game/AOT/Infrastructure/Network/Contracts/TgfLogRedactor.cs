using System;
using System.Text.RegularExpressions;

namespace TGF.Game.Network.Contracts
{
    /// <summary>
    /// 网络日志在离开客户端边界前统一脱敏，端点与令牌均不允许原样进入日志服务。
    /// </summary>
    public static class TgfLogRedactor
    {
        public const string RedactedValue = "***";
        public const string RedactedEndpoint = "<网络端点已脱敏>";

        private static readonly Regex NamedSecret = new Regex(
            @"(?i)([""']?(?:authorization|login[_-]?token|resume[_-]?token|access[_-]?token|credential)[""']?\s*[:=]\s*[""']?)([^""'\s,;}]+)",
            RegexOptions.CultureInvariant);
        private static readonly Regex BearerSecret = new Regex(
            @"(?i)\bbearer\s+[A-Za-z0-9._~+/=-]+",
            RegexOptions.CultureInvariant);
        private static readonly Regex JwtSecret = new Regex(
            @"\b[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b",
            RegexOptions.CultureInvariant);
        private static readonly Regex NetworkEndpoint = new Regex(
            @"(?i)\b(?:wss?|https?)://[^\s,;]+",
            RegexOptions.CultureInvariant);

        public static string RedactSensitiveText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var redacted = BearerSecret.Replace(value, "Bearer " + RedactedValue);
            redacted = NamedSecret.Replace(redacted, match => match.Groups[1].Value + RedactedValue);
            redacted = JwtSecret.Replace(redacted, RedactedValue);
            return NetworkEndpoint.Replace(redacted, RedactedEndpoint);
        }

        public static string RedactEndpoint(Uri endpoint)
        {
            return endpoint == null ? string.Empty : RedactedEndpoint;
        }
    }
}
