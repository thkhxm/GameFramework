using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Network.Contracts;
using TGF.Game.SDK.Composition;
using UnityEngine;
using UnityEngine.Networking;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 在创建日志服务前从 StreamingAssets 读取并校验本次 Player 的发布身份。
    /// </summary>
    public static class RuntimeBuildManifestLoader
    {
        public const string RelativePath = "tgf/BuildManifest.json";
        public const string ReadyMarker = "[FRAMEWORK_RUNTIME_BUILD_IDENTITY_READY]";

        private const int MaximumManifestCharacters = 64 * 1024;

        public static async UniTask<BuildIdentity> LoadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var uri = CreateStreamingAssetsUri();
            string json;
            using (var request = UnityWebRequest.Get(uri))
            {
                await request.SendWebRequest().ToUniTask(cancellationToken: token);
                if (request.result != UnityWebRequest.Result.Success)
                {
                    throw new InvalidDataException(
                        $"无法读取运行时 BuildManifest.json：{request.error}。");
                }

                json = request.downloadHandler.text;
            }

            if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumManifestCharacters)
            {
                throw new InvalidDataException("运行时 BuildManifest.json 为空或超过大小上限。");
            }

            var manifest = JsonUtility.FromJson<BuildManifestDocument>(json);
            ValidateManifest(manifest);
            var buildGuid = IsEmptyBuildGuid(Application.buildGUID)
                ? $"{manifest.appVersion}+{manifest.buildNumber}"
                : Application.buildGUID;
            Debug.Log(
                $"{ReadyMarker} profile={manifest.profileId} manifest={manifest.manifestSha256}。");
            return new BuildIdentity(buildGuid, manifest.channel, manifest);
        }

        public static void ValidateManifest(BuildManifestDocument manifest)
        {
            if (manifest == null)
            {
                throw new InvalidDataException("运行时 BuildManifest.json 无法解析。");
            }

            if (manifest.schemaVersion != 2)
            {
                throw new InvalidDataException(
                    $"不支持 BuildManifest schemaVersion={manifest.schemaVersion}。");
            }

            RequireValue(manifest.appVersion, nameof(manifest.appVersion));
            RequireValue(manifest.buildNumber, nameof(manifest.buildNumber));
            RequireValue(manifest.unityVersion, nameof(manifest.unityVersion));
            RequireValue(manifest.profileId, nameof(manifest.profileId));
            RequireValue(manifest.target, nameof(manifest.target));
            RequireValue(manifest.resourceMode, nameof(manifest.resourceMode));
            RequireValue(manifest.serverEnvironment, nameof(manifest.serverEnvironment));
            RequireValue(manifest.logLevel, nameof(manifest.logLevel));
            RequireValue(manifest.channel, nameof(manifest.channel));
            RequireValue(manifest.sdkSelectionId, nameof(manifest.sdkSelectionId));
            RequireSha256(manifest.sdkGraphSha256, nameof(manifest.sdkGraphSha256));
            RequireSha256(
                manifest.packagesManifestSha256,
                nameof(manifest.packagesManifestSha256));
            RequireSha256(
                manifest.packagesLockSha256,
                nameof(manifest.packagesLockSha256));
            ValidateSortedStableIds(
                manifest.sdkCapabilityIds,
                nameof(manifest.sdkCapabilityIds));
            ValidateSortedStableIds(
                manifest.sdkProviderIds,
                nameof(manifest.sdkProviderIds));
            if (!string.Equals(
                    manifest.sdkSelectionId,
                    SdkCompositionFactory.SelectionId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.sdkGraphSha256,
                    SdkCompositionFactory.GraphSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "BuildManifest 的 SDK 选择身份与当前编译的 Composition 不一致。");
            }
            RequireValue(manifest.resourceVersion, nameof(manifest.resourceVersion));
            RequireValue(manifest.codeVersion, nameof(manifest.codeVersion));
            RequireSafePackageVersion(
                manifest.resourceVersion,
                nameof(manifest.resourceVersion));
            RequireSafePackageVersion(manifest.codeVersion, nameof(manifest.codeVersion));
            RequireValue(manifest.configVersion, nameof(manifest.configVersion));
            RequireValue(manifest.sourceRevision, nameof(manifest.sourceRevision));
            RequireValue(manifest.generatedAtUtc, nameof(manifest.generatedAtUtc));
            RequireSha256(manifest.configContentSha256, nameof(manifest.configContentSha256));
            RequireSha256(
                manifest.protocolManifestSha256,
                nameof(manifest.protocolManifestSha256));
            RequireSha256(manifest.manifestSha256, nameof(manifest.manifestSha256));
            ValidateOptionalUri(
                manifest.primaryResourceUrl,
                nameof(manifest.primaryResourceUrl),
                "http",
                "https");
            ValidateOptionalUri(
                manifest.fallbackResourceUrl,
                nameof(manifest.fallbackResourceUrl),
                "http",
                "https");
            ValidateOptionalUri(
                manifest.serverEndpoint,
                nameof(manifest.serverEndpoint),
                "ws",
                "wss");
            if (manifest.profileId == DevelopmentHostProfile.Id)
            {
                DevelopmentHostProfile.ValidateEndpoints(
                    manifest.primaryResourceUrl, manifest.fallbackResourceUrl, manifest.serverEndpoint);
            }
            if (string.Equals(
                    manifest.resourceMode,
                    "HostPlayMode",
                    StringComparison.Ordinal)
                && string.IsNullOrWhiteSpace(manifest.primaryResourceUrl))
            {
                throw new InvalidDataException(
                    "HostPlayMode 的 BuildManifest 必须提供 primaryResourceUrl。");
            }
            if (string.Equals(
                    manifest.serverEnvironment,
                    "Production",
                    StringComparison.Ordinal)
                && string.IsNullOrWhiteSpace(manifest.serverEndpoint))
            {
                throw new InvalidDataException(
                    "Production 的 BuildManifest 必须提供 serverEndpoint。");
            }
            if (string.Equals(
                    manifest.serverEnvironment,
                    "Production",
                    StringComparison.Ordinal))
            {
                RequireScheme(manifest.primaryResourceUrl, nameof(manifest.primaryResourceUrl), "https");
                if (!string.IsNullOrWhiteSpace(manifest.fallbackResourceUrl))
                {
                    RequireScheme(
                        manifest.fallbackResourceUrl,
                        nameof(manifest.fallbackResourceUrl),
                        "https");
                }

                RequireScheme(manifest.serverEndpoint, nameof(manifest.serverEndpoint), "wss");
            }
            if (manifest.protocolVersion <= 0)
            {
                throw new InvalidDataException("BuildManifest protocolVersion 必须大于零。");
            }
            if (manifest.protocolVersion != TgfCompiledProtocol.Current.ProtocolVersion
                || !string.Equals(
                    manifest.protocolManifestSha256,
                    TgfCompiledProtocol.Current.ManifestSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "BuildManifest 协议版本或摘要与编译进 Player 的协议目录不一致。");
            }

            if (!DateTimeOffset.TryParse(
                    manifest.generatedAtUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out _))
            {
                throw new InvalidDataException("BuildManifest generatedAtUtc 不是有效 UTC 时间。");
            }

            if (!string.Equals(manifest.unityVersion, Application.unityVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"BuildManifest Unity 版本 {manifest.unityVersion} 与运行时 {Application.unityVersion} 不一致。");
            }

            if (!string.Equals(manifest.appVersion, Application.version, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"BuildManifest 应用版本 {manifest.appVersion} 与运行时 {Application.version} 不一致。");
            }

            ValidateRuntimeTarget(manifest.target);
            ValidateContentHash(manifest);
        }

        private static void RequireSafePackageVersion(string value, string fieldName)
        {
            try
            {
                ResourcePackageVersionContract.RequireSafe(value, fieldName);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    $"BuildManifest {fieldName} 不是安全的资源包版本。",
                    exception);
            }
        }

        private static void ValidateContentHash(BuildManifestDocument manifest)
        {
            var expectedHash = manifest.manifestSha256;
            var actualHash = ComputeManifestSha256(manifest);
            if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException("运行时 BuildManifest.json 内容摘要不匹配。");
            }
        }

        public static string ComputeManifestSha256(BuildManifestDocument manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var expectedHash = manifest.manifestSha256;
            manifest.manifestSha256 = string.Empty;
            try
            {
                var canonical = NormalizeLineEndings(JsonUtility.ToJson(manifest, true));
                var bytes = Encoding.UTF8.GetBytes(canonical);
                using (var sha256 = SHA256.Create())
                {
                    return BitConverter.ToString(sha256.ComputeHash(bytes))
                        .Replace("-", string.Empty)
                        .ToLowerInvariant();
                }
            }
            finally
            {
                manifest.manifestSha256 = expectedHash;
            }
        }

        private static void ValidateRuntimeTarget(string target)
        {
            if (Application.isEditor)
            {
                return;
            }

            string expected;
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer:
                    expected = "Windows64";
                    break;
                case RuntimePlatform.Android:
                    expected = "Android";
                    break;
                case RuntimePlatform.IPhonePlayer:
                    expected = "Ios";
                    break;
                case RuntimePlatform.WebGLPlayer:
                    expected = "WebGl";
                    break;
                default:
                    throw new InvalidDataException(
                        $"当前运行平台 {Application.platform} 没有受支持的 Build Profile。");
            }

            if (!string.Equals(target, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"BuildManifest 目标 {target} 与运行平台 {expected} 不一致。");
            }
        }

        private static string CreateStreamingAssetsUri()
        {
            var root = Application.streamingAssetsPath.TrimEnd('/', '\\');
            var path = $"{root}/{RelativePath}";
            if (path.IndexOf("://", StringComparison.Ordinal) >= 0
                || path.StartsWith("jar:", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            return new Uri(Path.GetFullPath(path)).AbsoluteUri;
        }

        private static bool IsEmptyBuildGuid(string buildGuid)
        {
            if (string.IsNullOrWhiteSpace(buildGuid))
            {
                return true;
            }

            for (var index = 0; index < buildGuid.Length; index++)
            {
                if (buildGuid[index] != '0')
                {
                    return false;
                }
            }

            return true;
        }

        private static void RequireValue(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > 128
                || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new InvalidDataException($"BuildManifest 字段 {field} 不合法。");
            }
        }

        private static void RequireSha256(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
            {
                throw new InvalidDataException($"BuildManifest 字段 {field} 不是 SHA-256。");
            }

            for (var index = 0; index < value.Length; index++)
            {
                if (!Uri.IsHexDigit(value[index]))
                {
                    throw new InvalidDataException(
                        $"BuildManifest 字段 {field} 包含非十六进制字符。");
                }
            }
        }

        private static void ValidateSortedStableIds(string[] values, string field)
        {
            if (values == null)
            {
                throw new InvalidDataException($"BuildManifest 字段 {field} 不能为空引用。");
            }

            string previous = null;
            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                RequireValue(value, field + "[" + index + "]");
                if (previous != null
                    && string.CompareOrdinal(previous, value) >= 0)
                {
                    throw new InvalidDataException(
                        $"BuildManifest 字段 {field} 必须按 Ordinal 严格递增且不重复。");
                }

                previous = value;
            }
        }

        private static void ValidateOptionalUri(
            string value,
            string field,
            params string[] allowedSchemes)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || string.IsNullOrWhiteSpace(uri.Host)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || !Array.Exists(
                    allowedSchemes,
                    scheme => string.Equals(scheme, uri.Scheme, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException(
                    $"BuildManifest 字段 {field} 必须是 {string.Join("/", allowedSchemes)} 绝对 URI。");
            }
        }

        private static void RequireScheme(string value, string field, string scheme)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Production BuildManifest 字段 {field} 必须使用 {scheme}。" );
            }
        }

        private static string NormalizeLineEndings(string value)
        {
            return value.Replace("\r\n", "\n").Replace("\r", "\n");
        }
    }
}
