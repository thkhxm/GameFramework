using System;
using System.Text.RegularExpressions;

namespace TGF.Game.Logging
{
    /// <summary>
    /// 对常见凭证键值和 Bearer 令牌执行保守脱敏。
    /// </summary>
    public static class SensitiveDataRedactor
    {
        private static readonly Regex KeyValuePattern = new Regex(
            @"(?i)\b(token|password|secret|authorization|api[_-]?key)\s*[:=]\s*([^\s,;]+)",
            RegexOptions.CultureInvariant);

        private static readonly Regex BearerPattern = new Regex(
            @"(?i)\bbearer\s+[A-Za-z0-9._~+\-/]+=*",
            RegexOptions.CultureInvariant);

        public static string Redact(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var redacted = KeyValuePattern.Replace(value, "$1=***");
            return BearerPattern.Replace(redacted, "Bearer ***");
        }
    }
}
