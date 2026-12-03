using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TGF.Game.Contracts;
using TGF.Game.Network.Contracts;
using TGF.Game.Editor.ThirdPartySdk;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 生成随 BootstrapPackage 发布的版本组合清单，不读取或写入任何签名凭据。
    /// </summary>
    public static class FrameworkBuildManifestGenerator
    {
        public const string ManifestAssetPath =
            "Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json";
        public const string StreamingManifestAssetPath =
            "Assets/StreamingAssets/tgf/BuildManifest.json";
        public const string ReadyMarker = "[FRAMEWORK_BUILD_MANIFEST_READY]";

        private const string ConfigManifestPath =
            "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json";

        public static BuildManifestDocument Generate(FrameworkBuildDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var sdkWorkspace = SdkBuildIntegration.ValidateBeforeBuild(
                FrameworkBuildStaticValidator.GetBuildTarget(definition.Target));
            var config = ReadJson<ConfigManifestProbe>(ConfigManifestPath);
            var expectedProtocol = TgfCompiledProtocol.Current;
            var protocol = ReadJson<ProtocolManifestProbe>(expectedProtocol.ManifestPath);
            var protocolDigest = ComputeFileSha256(expectedProtocol.ManifestPath);
            if (protocol.protocolVersion != expectedProtocol.ProtocolVersion ||
                !string.Equals(protocolDigest, expectedProtocol.ManifestSha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("协议清单与编译进 Player 的协议版本或摘要不一致，请重新同步协议。");
            }
            var primaryResourceUrl = ReadOptionalEnvironment("TGF_RESOURCE_PRIMARY_URL");
            var fallbackResourceUrl = ReadOptionalEnvironment("TGF_RESOURCE_FALLBACK_URL");
            var serverEndpoint = ReadOptionalEnvironment("TGF_SERVER_ENDPOINT");
            ValidateOptionalUri(primaryResourceUrl, "TGF_RESOURCE_PRIMARY_URL", "http", "https");
            ValidateOptionalUri(fallbackResourceUrl, "TGF_RESOURCE_FALLBACK_URL", "http", "https");
            ValidateOptionalUri(serverEndpoint, "TGF_SERVER_ENDPOINT", "ws", "wss");
            if (definition.ProfileId == DevelopmentHostProfile.Id)
            {
                DevelopmentHostProfile.ValidateEndpoints(primaryResourceUrl, fallbackResourceUrl, serverEndpoint);
            }
            ValidateRequiredReleaseInputs(definition, primaryResourceUrl, serverEndpoint);
            ValidateProductionTransport(
                definition,
                primaryResourceUrl,
                fallbackResourceUrl,
                serverEndpoint);
            var manifest = new BuildManifestDocument
            {
                schemaVersion = 2,
                appVersion = RequireSafeVersion(PlayerSettings.bundleVersion, "appVersion"),
                buildNumber = RequireSafeVersion(
                    ReadEnvironment("TGF_BUILD_NUMBER", "0"),
                    "buildNumber"),
                unityVersion = Application.unityVersion,
                profileId = definition.ProfileId,
                target = definition.Target.ToString(),
                resourceMode = definition.ResourceMode.ToString(),
                primaryResourceUrl = primaryResourceUrl,
                fallbackResourceUrl = fallbackResourceUrl,
                serverEnvironment = definition.ServerEnvironment.ToString(),
                serverEndpoint = serverEndpoint,
                logLevel = definition.LogLevel.ToString(),
                channel = RequireSafeVersion(
                    ReadEnvironment("TGF_CHANNEL", definition.ProfileId),
                    "channel"),
                sdkSelectionId = sdkWorkspace.SelectionId,
                sdkGraphSha256 = sdkWorkspace.SdkGraphSha256,
                packagesManifestSha256 = sdkWorkspace.ManifestSha256,
                packagesLockSha256 = sdkWorkspace.PackagesLockSha256,
                sdkCapabilityIds = sdkWorkspace.Composition.Providers
                    .Select(value => value.Capability)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToArray(),
                sdkProviderIds = sdkWorkspace.Composition.Providers
                    .Select(value => value.ProviderId)
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToArray(),
                resourceVersion = RequireSafeVersion(
                    ReadEnvironment("TGF_RESOURCE_VERSION", "builtin"),
                    "resourceVersion"),
                codeVersion = RequireSafeVersion(
                    ReadEnvironment("TGF_CODE_VERSION", "builtin"),
                    "codeVersion"),
                configVersion = RequireSafeVersion(config.dataVersion, "configVersion"),
                configContentSha256 = RequireSha256(config.contentHash, "configContentSha256"),
                protocolVersion = protocol.protocolVersion,
                protocolManifestSha256 = protocolDigest,
                sourceRevision = RequireSafeVersion(
                    ReadEnvironment("TGF_SOURCE_REVISION", "workspace"),
                    "sourceRevision"),
                generatedAtUtc = ResolveGeneratedAtUtc(),
                manifestSha256 = string.Empty,
            };

            var canonical = NormalizeLineEndings(JsonUtility.ToJson(manifest, true));
            manifest.manifestSha256 = ComputeSha256(Encoding.UTF8.GetBytes(canonical));
            var output = NormalizeLineEndings(JsonUtility.ToJson(manifest, true)) + "\n";
            WriteManifestCopy(ManifestAssetPath, output);
            WriteManifestCopy(StreamingManifestAssetPath, output);
            AssetDatabase.ImportAsset(ManifestAssetPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(
                StreamingManifestAssetPath,
                ImportAssetOptions.ForceSynchronousImport);
            return manifest;
        }

        public static void GenerateForCli()
        {
            var definition = FrameworkBuildProfileCatalog.GetRequired(
                ReadCommandLineValue("-tgfBuildProfile", "development-windows"));
            var manifest = Generate(definition);
            Debug.Log(
                $"{ReadyMarker} profile={manifest.profileId} hash={manifest.manifestSha256}。");
        }

        public static BuildManifestDocument ReadAndValidate()
        {
            var manifest = ReadAndValidateCopy(ManifestAssetPath);
            var streamingManifest = ReadAndValidateCopy(StreamingManifestAssetPath);
            if (!string.Equals(
                    manifest.manifestSha256,
                    streamingManifest.manifestSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "BootstrapPackage 与 StreamingAssets 的 BuildManifest.json 摘要不一致。");
            }

            return manifest;
        }

        private static BuildManifestDocument ReadAndValidateCopy(string assetPath)
        {
            var manifest = ReadJson<BuildManifestDocument>(assetPath);
            var expectedHash = manifest.manifestSha256;
            manifest.manifestSha256 = string.Empty;
            var canonical = NormalizeLineEndings(JsonUtility.ToJson(manifest, true));
            var actualHash = ComputeSha256(Encoding.UTF8.GetBytes(canonical));
            manifest.manifestSha256 = expectedHash;
            if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"{assetPath} 内容摘要不匹配。");
            }

            return manifest;
        }

        private static void WriteManifestCopy(string assetPath, string output)
        {
            var fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, output, new UTF8Encoding(false));
        }

        private static T ReadJson<T>(string assetPath)
            where T : class
        {
            var fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"构建清单依赖不存在：{assetPath}。", fullPath);
            }

            var value = JsonUtility.FromJson<T>(File.ReadAllText(fullPath, Encoding.UTF8));
            if (value == null)
            {
                throw new InvalidDataException($"构建清单依赖无法解析：{assetPath}。");
            }

            return value;
        }

        private static string RequireSafeVersion(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > 128
                || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new InvalidDataException($"构建版本字段 {field} 不合法。");
            }

            return value;
        }

        private static string RequireSha256(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
            {
                throw new InvalidDataException($"构建摘要字段 {field} 不是 64 位 SHA-256。");
            }

            foreach (var character in value)
            {
                if (!Uri.IsHexDigit(character))
                {
                    throw new InvalidDataException($"构建摘要字段 {field} 包含非十六进制字符。");
                }
            }

            return value.ToLowerInvariant();
        }

        private static string ReadEnvironment(string name, string fallback)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string ReadOptionalEnvironment(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        private static void ValidateOptionalUri(
            string value,
            string field,
            params string[] allowedSchemes)
        {
            if (string.IsNullOrEmpty(value))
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
                    $"构建环境字段 {field} 必须是无用户信息、查询或片段的 {string.Join("/", allowedSchemes)} 绝对 URI。");
            }
        }

        private static void ValidateRequiredReleaseInputs(
            FrameworkBuildDefinition definition,
            string primaryResourceUrl,
            string serverEndpoint)
        {
            if (definition.ResourceMode == FrameworkResourceMode.HostPlayMode
                && string.IsNullOrEmpty(primaryResourceUrl))
            {
                throw new InvalidDataException(
                    "HostPlayMode 构建必须提供 TGF_RESOURCE_PRIMARY_URL，否则 Player 无法启动资源系统。");
            }

            if (definition.ServerEnvironment == FrameworkServerEnvironment.Production
                && string.IsNullOrEmpty(serverEndpoint))
            {
                throw new InvalidDataException(
                    "Production 构建必须提供 TGF_SERVER_ENDPOINT，禁止生成未连接正式服务器的发布配置。");
            }

            if (!definition.DevelopmentBuild
                && (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TGF_BUILD_NUMBER"))
                    || string.IsNullOrWhiteSpace(
                        Environment.GetEnvironmentVariable("TGF_SOURCE_REVISION"))))
            {
                throw new InvalidDataException(
                    "发布构建必须显式提供 TGF_BUILD_NUMBER 与 TGF_SOURCE_REVISION。");
            }
        }

        private static void ValidateProductionTransport(
            FrameworkBuildDefinition definition,
            string primaryResourceUrl,
            string fallbackResourceUrl,
            string serverEndpoint)
        {
            if (definition.ServerEnvironment != FrameworkServerEnvironment.Production)
            {
                return;
            }

            RequireScheme(primaryResourceUrl, "TGF_RESOURCE_PRIMARY_URL", "https");
            if (!string.IsNullOrWhiteSpace(fallbackResourceUrl))
            {
                RequireScheme(fallbackResourceUrl, "TGF_RESOURCE_FALLBACK_URL", "https");
            }

            RequireScheme(serverEndpoint, "TGF_SERVER_ENDPOINT", "wss");
        }

        private static void RequireScheme(string value, string field, string scheme)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"正式构建字段 {field} 必须使用 {scheme}。" );
            }
        }

        private static string ReadCommandLineValue(string name, string fallback)
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return fallback;
        }

        private static string ResolveGeneratedAtUtc()
        {
            var sourceDateEpoch = Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH");
            if (long.TryParse(
                    sourceDateEpoch,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var seconds))
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds)
                    .UtcDateTime
                    .ToString("O", CultureInfo.InvariantCulture);
            }

            return DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        }

        private static string ComputeFileSha256(string assetPath)
        {
            return ComputeSha256(File.ReadAllBytes(Path.GetFullPath(assetPath)));
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using (var sha256 = SHA256.Create())
            {
                return BitConverter.ToString(sha256.ComputeHash(bytes))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        private static string NormalizeLineEndings(string value)
        {
            return value.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        [Serializable]
        private sealed class ConfigManifestProbe
        {
            public string dataVersion = string.Empty;
            public string contentHash = string.Empty;
        }

        [Serializable]
        private sealed class ProtocolManifestProbe
        {
            public int protocolVersion;
        }
    }

}
