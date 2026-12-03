using System;
using System.IO;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 把 Build Profile 的编译符号与运行时清单交叉校验，防止编辑器元数据和 Player 语义漂移。
    /// </summary>
    public static class BootstrapBuildProfileRuntime
    {
        public static LogSeverity ValidateAndResolveLogSeverity(BuildIdentity identity)
        {
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }

            if (identity.ProfileId == DevelopmentHostProfile.Id)
            {
                var arguments = Environment.GetCommandLineArgs();
                for (var index = 0; index < arguments.Length; index++)
                {
                    if (string.Equals(arguments[index], "-stage3RemoteRoot", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arguments[index], "-stage3FallbackRemoteRoot", StringComparison.OrdinalIgnoreCase))
                    {
                        DevelopmentHostProfile.RequireResourceUrl(
                            index + 1 < arguments.Length ? arguments[index + 1] : string.Empty);
                    }
                }
            }

            RequireKnownValue(
                identity.ResourceMode,
                "resourceMode",
                "OfflinePlayMode",
                "HostPlayMode",
                "WebPlayMode");
            RequireKnownValue(
                identity.ServerEnvironment,
                "serverEnvironment",
                "Development",
                "Production");
            RequireKnownValue(
                identity.LogLevel,
                "logLevel",
                "Trace",
                "Information",
                "Warning");

#if TGF_RESOURCE_OFFLINE
            RequireCompiledValue(identity.ResourceMode, "OfflinePlayMode", "TGF_RESOURCE_OFFLINE");
#elif TGF_RESOURCE_HOST
            RequireCompiledValue(identity.ResourceMode, "HostPlayMode", "TGF_RESOURCE_HOST");
#elif TGF_RESOURCE_WEB
            RequireCompiledValue(identity.ResourceMode, "WebPlayMode", "TGF_RESOURCE_WEB");
#elif !UNITY_EDITOR
            throw new InvalidDataException("Player 缺少唯一的 TGF_RESOURCE_* Build Profile 编译符号。");
#endif

#if TGF_SERVER_DEVELOPMENT
            RequireCompiledValue(identity.ServerEnvironment, "Development", "TGF_SERVER_DEVELOPMENT");
#elif TGF_SERVER_PRODUCTION
            RequireCompiledValue(identity.ServerEnvironment, "Production", "TGF_SERVER_PRODUCTION");
#elif !UNITY_EDITOR
            throw new InvalidDataException("Player 缺少唯一的 TGF_SERVER_* Build Profile 编译符号。");
#endif

#if TGF_LOG_TRACE
            RequireCompiledValue(identity.LogLevel, "Trace", "TGF_LOG_TRACE");
#elif TGF_LOG_INFORMATION
            RequireCompiledValue(identity.LogLevel, "Information", "TGF_LOG_INFORMATION");
#elif TGF_LOG_WARNING
            RequireCompiledValue(identity.LogLevel, "Warning", "TGF_LOG_WARNING");
#elif !UNITY_EDITOR
            throw new InvalidDataException("Player 缺少唯一的 TGF_LOG_* Build Profile 编译符号。");
#endif

            switch (identity.LogLevel)
            {
                case "Trace":
                    return LogSeverity.Trace;
                case "Information":
                    return LogSeverity.Information;
                case "Warning":
                    return LogSeverity.Warning;
                default:
                    throw new InvalidDataException($"未知日志级别：{identity.LogLevel}。");
            }
        }

        private static void RequireCompiledValue(string actual, string expected, string symbol)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"BuildManifest 值 {actual} 与编译符号 {symbol} 要求的 {expected} 不一致。");
            }
        }

        private static void RequireKnownValue(
            string actual,
            string field,
            params string[] allowedValues)
        {
            if (!Array.Exists(
                    allowedValues,
                    value => string.Equals(value, actual, StringComparison.Ordinal)))
            {
                throw new InvalidDataException(
                    $"BuildManifest 字段 {field} 的值 {actual} 不在允许集合中。");
            }
        }
    }
}
