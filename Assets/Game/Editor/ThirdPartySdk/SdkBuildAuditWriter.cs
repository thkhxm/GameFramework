using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 在 Player 产物完成后生成与 manifest、selection、graph 和库存摘要绑定的审计文件。
    /// </summary>
    internal static class SdkBuildAuditWriter
    {
        private const int MaximumSamplesPerProvider = 16;

        private static readonly SdkProviderFingerprint[] ProviderFingerprints =
        {
            new SdkProviderFingerprint(
                "apple",
                "authenticationservices.framework",
                "com.apple.developer.applesignin",
                "asauthorizationappleidprovider"),
            new SdkProviderFingerprint(
                "firebase",
                "com.google.firebase.analytics",
                "firebaseanalytics",
                "firebase-analytics"),
            new SdkProviderFingerprint(
                "google-mobile-ads",
                "com.google.ads.mobile",
                "googlemobileads",
                "google-mobile-ads-sdk",
                "play-services-ads"),
            new SdkProviderFingerprint(
                "play-games",
                "com.google.play.games",
                "googleplaygames",
                "play-services-games-v2"),
        };

        public static string Write(BuildReport report, SdkWorkspaceSnapshot snapshot)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var buildManifestPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.BuildManifestAssetPath);
            var buildIdentity = ReadBuildManifestIdentity(buildManifestPath, snapshot);
            var output = ScanOutput(report.summary.outputPath);
            var expectedProviders = new HashSet<string>(
                snapshot.Composition.Providers.Select(value => value.ProviderId),
                StringComparer.Ordinal);
            var findings = new SdkProviderAuditEntry[ProviderFingerprints.Length];
            var violations = new List<string>();
            for (var index = 0; index < ProviderFingerprints.Length; index++)
            {
                var fingerprint = ProviderFingerprints[index];
                var selected = expectedProviders.Contains(fingerprint.ProviderId);
                var evidence = output.GetEvidence(fingerprint.ProviderId);
                findings[index] = new SdkProviderAuditEntry
                {
                    providerId = fingerprint.ProviderId,
                    selected = selected,
                    matchCount = evidence.MatchCount,
                    sampleLocations = evidence.SampleLocations.ToArray(),
                    disposition = selected
                        ? evidence.MatchCount > 0 ? "present" : "missing"
                        : evidence.MatchCount == 0 ? "absent" : "unexpected",
                };
                if (selected && evidence.MatchCount == 0)
                {
                    violations.Add(
                        $"已选择 provider 在最终产物中没有可识别指纹：{fingerprint.ProviderId}");
                }
                else if (!selected && evidence.MatchCount > 0)
                {
                    violations.Add(
                        $"未选择 provider 在最终产物中出现指纹：{fingerprint.ProviderId}");
                }
            }

            var document = new SdkBuildAuditDocument
            {
                schemaVersion = 1,
                status = violations.Count == 0 ? "ok" : "failed",
                profileId = buildIdentity.ProfileId,
                selectionId = snapshot.SelectionId,
                sdkGraphSha256 = snapshot.SdkGraphSha256,
                sdkLockSha256 = snapshot.LockSha256,
                sdkCatalogSha256 = snapshot.CatalogSha256,
                packagesManifestSha256 = snapshot.ManifestSha256,
                packagesLockSha256 = snapshot.PackagesLockSha256,
                buildManifestSha256 = buildIdentity.ManifestSha256,
                buildManifestFileSha256 = SdkProjectPaths.ComputeFileSha256(
                    buildManifestPath),
                // Unity 在 IPostprocessBuildWithReport 阶段可能尚未把成功结果从 Unknown 提升；
                // 失败和取消已由回调入口排除，因此此处固定收敛为成功证据。
                buildResult = report.summary.result == BuildResult.Unknown
                    ? BuildResult.Succeeded.ToString()
                    : report.summary.result.ToString(),
                buildTarget = report.summary.platform.ToString(),
                outputPath = NormalizeOutputPath(report.summary.outputPath),
                outputFileCount = output.FileCount,
                outputRootFileNames = output.RootFileNames.ToArray(),
                outputTotalBytes = output.TotalBytes.ToString(),
                outputInventorySha256 = output.InventorySha256,
                nativePluginInventorySha256 = snapshot.Inventory.NativeInventorySha256,
                managedPackageIds = snapshot.Inventory.ManagedPackageIds.ToArray(),
                providerAssemblies = snapshot.Inventory.ProviderAssemblies.ToArray(),
                providerEvidence = findings,
                violations = violations.ToArray(),
                generatedAtUtc = DateTime.UtcNow.ToString("O"),
            };
            var directory = Path.Combine(
                SdkProjectPaths.ProjectRoot,
                "Artifacts",
                "SdkAudit",
                buildIdentity.ProfileId,
                snapshot.SelectionId,
                buildIdentity.ManifestSha256);
            Directory.CreateDirectory(directory);
            var auditPath = Path.Combine(directory, "sdk-audit.json");
            var json = JsonUtility.ToJson(document, true)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n") + "\n";
            WriteAtomic(auditPath, new UTF8Encoding(false).GetBytes(json));
            if (violations.Count > 0)
            {
                throw new InvalidDataException(
                    "SDK 最终产物库存审计失败：" + string.Join("；", violations) +
                    $"。审计文件：{auditPath}");
            }

            return auditPath;
        }

        private static BuildManifestIdentity ReadBuildManifestIdentity(
            string path,
            SdkWorkspaceSnapshot snapshot)
        {
            var root = SdkStrictJson.ParseFile(path, false);
            var profileId = root.RequireProperty("profileId", "$manifest")
                .RequireString("$manifest.profileId");
            var manifestSha256 = SdkProjectPaths.RequireSha256(
                root.RequireProperty("manifestSha256", "$manifest")
                    .RequireString("$manifest.manifestSha256"),
                "BuildManifest.manifestSha256");
            var selectionId = root.RequireProperty("sdkSelectionId", "$manifest")
                .RequireString("$manifest.sdkSelectionId");
            var graphSha256 = SdkProjectPaths.RequireSha256(
                root.RequireProperty("sdkGraphSha256", "$manifest")
                    .RequireString("$manifest.sdkGraphSha256"),
                "BuildManifest.sdkGraphSha256");
            var packagesManifestSha256 = SdkProjectPaths.RequireSha256(
                root.RequireProperty("packagesManifestSha256", "$manifest")
                    .RequireString("$manifest.packagesManifestSha256"),
                "BuildManifest.packagesManifestSha256");
            var packagesLockSha256 = SdkProjectPaths.RequireSha256(
                root.RequireProperty("packagesLockSha256", "$manifest")
                    .RequireString("$manifest.packagesLockSha256"),
                "BuildManifest.packagesLockSha256");
            SdkProjectPaths.RequireStableId(profileId, "BuildManifest.profileId");
            RequireEqual(
                selectionId,
                snapshot.SelectionId,
                "BuildManifest.sdkSelectionId");
            RequireEqual(
                graphSha256,
                snapshot.SdkGraphSha256,
                "BuildManifest.sdkGraphSha256");
            RequireEqual(
                packagesManifestSha256,
                snapshot.ManifestSha256,
                "BuildManifest.packagesManifestSha256");
            RequireEqual(
                packagesLockSha256,
                snapshot.PackagesLockSha256,
                "BuildManifest.packagesLockSha256");
            return new BuildManifestIdentity(profileId, manifestSha256);
        }

        private static OutputScanResult ScanOutput(string configuredPath)
        {
            var files = CollectOutputFiles(configuredPath);
            var evidence = ProviderFingerprints.ToDictionary(
                value => value.ProviderId,
                value => new ProviderEvidenceAccumulator(value),
                StringComparer.Ordinal);
            var inventoryBuilder = new StringBuilder();
            long totalBytes = 0;
            foreach (var file in files)
            {
                var item = new FileInfo(file.FullPath);
                if (!item.Exists)
                {
                    throw new FileNotFoundException(
                        "最终产物扫描期间文件消失。",
                        file.FullPath);
                }

                var sha256 = SdkProjectPaths.ComputeFileSha256(file.FullPath);
                inventoryBuilder.Append(file.RelativePath)
                    .Append('\0')
                    .Append(item.Length)
                    .Append('\0')
                    .Append(sha256)
                    .Append('\n');
                totalBytes += item.Length;
                ScanFile(file.FullPath, file.RelativePath, evidence);
            }

            return new OutputScanResult(
                files.Count,
                totalBytes,
                SdkProjectPaths.ComputeSha256(
                    new UTF8Encoding(false).GetBytes(inventoryBuilder.ToString())),
                files
                    .Where(value => value.RelativePath.IndexOf('/') < 0)
                    .Select(value => value.RelativePath)
                    .ToArray(),
                evidence);
        }

        internal static string[] CollectOutputRelativePathsForValidation(
            string configuredPath)
        {
            return CollectOutputFiles(configuredPath)
                .Select(value => value.RelativePath)
                .ToArray();
        }

        private static List<OutputFile> CollectOutputFiles(string configuredPath)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                throw new InvalidDataException("BuildReport 未提供最终产物路径。");
            }

            var outputPath = Path.GetFullPath(configuredPath);
            var files = new List<OutputFile>();
            if (File.Exists(outputPath))
            {
                var parent = Path.GetDirectoryName(outputPath);
                if (string.Equals(
                        Path.GetExtension(outputPath),
                        ".exe",
                        StringComparison.OrdinalIgnoreCase))
                {
                    AddTopLevelFiles(files, parent);
                    var dataDirectory = Path.Combine(
                        parent,
                        Path.GetFileNameWithoutExtension(outputPath) + "_Data");
                    if (Directory.Exists(dataDirectory))
                    {
                        AddDirectoryFiles(files, dataDirectory, parent);
                    }
                }
                else
                {
                    files.Add(new OutputFile(outputPath, Path.GetFileName(outputPath)));
                }
            }
            else if (Directory.Exists(outputPath))
            {
                AddDirectoryFiles(files, outputPath, outputPath);
            }
            else
            {
                throw new FileNotFoundException(
                    "BuildReport 指向的最终产物不存在。",
                    outputPath);
            }

            files = files
                .OrderBy(value => value.RelativePath, StringComparer.Ordinal)
                .ToList();
            if (files.Count == 0)
            {
                throw new InvalidDataException("最终产物库存为空。");
            }

            return files;
        }

        private static void AddDirectoryFiles(
            ICollection<OutputFile> output,
            string directory,
            string relativeRoot)
        {
            foreach (var file in Directory.EnumerateFiles(
                         directory,
                         "*",
                         SearchOption.AllDirectories))
            {
                var relative = GetRelativePath(relativeRoot, file);
                output.Add(new OutputFile(file, relative));
            }
        }

        private static void AddTopLevelFiles(
            ICollection<OutputFile> output,
            string directory)
        {
            foreach (var file in Directory.EnumerateFiles(
                         directory,
                         "*",
                         SearchOption.TopDirectoryOnly))
            {
                output.Add(new OutputFile(file, Path.GetFileName(file)));
            }
        }

        private static void ScanFile(
            string path,
            string relativePath,
            IReadOnlyDictionary<string, ProviderEvidenceAccumulator> evidence)
        {
            foreach (var accumulator in evidence.Values)
            {
                accumulator.ScanText(relativePath, relativePath);
            }

            using (var stream = File.OpenRead(path))
            {
                ScanStream(stream, relativePath, evidence);
            }

            var extension = Path.GetExtension(path);
            if (!string.Equals(extension, ".apk", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".aab", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".ipa", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            using (var archiveStream = File.OpenRead(path))
            using (var archive = new ZipArchive(
                       archiveStream,
                       ZipArchiveMode.Read,
                       false))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    var location = relativePath + "!/" + entry.FullName;
                    foreach (var accumulator in evidence.Values)
                    {
                        accumulator.ScanText(entry.FullName, location);
                    }

                    using (var entryStream = entry.Open())
                    {
                        ScanStream(entryStream, location, evidence);
                    }
                }
            }
        }

        private static void ScanStream(
            Stream stream,
            string location,
            IReadOnlyDictionary<string, ProviderEvidenceAccumulator> evidence)
        {
            var maximumTokenLength = evidence.Values
                .SelectMany(value => value.Tokens)
                .Max(value => value.Length);
            var buffer = new byte[65536];
            var carry = Array.Empty<byte>();
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                var scan = new byte[carry.Length + read];
                Buffer.BlockCopy(carry, 0, scan, 0, carry.Length);
                Buffer.BlockCopy(buffer, 0, scan, carry.Length, read);
                for (var index = 0; index < scan.Length; index++)
                {
                    if (scan[index] >= (byte)'A' && scan[index] <= (byte)'Z')
                    {
                        scan[index] = (byte)(scan[index] + ('a' - 'A'));
                    }
                }

                foreach (var accumulator in evidence.Values)
                {
                    accumulator.ScanBytes(scan, location);
                }

                var carryLength = Math.Min(maximumTokenLength - 1, scan.Length);
                carry = new byte[carryLength];
                Buffer.BlockCopy(
                    scan,
                    scan.Length - carryLength,
                    carry,
                    0,
                    carryLength);
            }
        }

        private static string GetRelativePath(string root, string path)
        {
            var rootPath = Path.GetFullPath(root).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(path);
            SdkProjectPaths.RequireWithin(fullPath, rootPath, "构建产物");
            return SdkProjectPaths.NormalizeAssetPath(
                fullPath.Substring(rootPath.Length + 1));
        }

        private static string NormalizeOutputPath(string path)
        {
            return SdkProjectPaths.NormalizeAssetPath(Path.GetFullPath(path));
        }

        private static void RequireEqual(string actual, string expected, string field)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{field} 不匹配；期望 {expected}，实际 {actual}。");
            }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(
                directory,
                ".sdk-audit." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, bytes);
                if (File.Exists(path))
                {
                    File.Replace(temporaryPath, path, null);
                }
                else
                {
                    File.Move(temporaryPath, path);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        private sealed class ProviderEvidenceAccumulator
        {
            private readonly List<string> samples = new List<string>();

            public ProviderEvidenceAccumulator(SdkProviderFingerprint fingerprint)
            {
                Tokens = fingerprint.Tokens
                    .Select(value => new UTF8Encoding(false).GetBytes(
                        value.ToLowerInvariant()))
                    .ToArray();
            }

            public byte[][] Tokens { get; }

            public int MatchCount { get; private set; }

            public IReadOnlyList<string> SampleLocations => samples;

            public void ScanText(string text, string location)
            {
                var normalized = text.ToLowerInvariant();
                foreach (var token in Tokens)
                {
                    var tokenText = Encoding.UTF8.GetString(token);
                    if (normalized.IndexOf(tokenText, StringComparison.Ordinal) >= 0)
                    {
                        AddMatch(location);
                    }
                }
            }

            public void ScanBytes(byte[] bytes, string location)
            {
                foreach (var token in Tokens)
                {
                    if (Contains(bytes, token))
                    {
                        AddMatch(location);
                    }
                }
            }

            private void AddMatch(string location)
            {
                MatchCount++;
                if (samples.Count < MaximumSamplesPerProvider
                    && !samples.Contains(location))
                {
                    samples.Add(location);
                }
            }

            private static bool Contains(byte[] source, byte[] token)
            {
                if (token.Length == 0 || source.Length < token.Length)
                {
                    return false;
                }

                for (var offset = 0; offset <= source.Length - token.Length; offset++)
                {
                    var matches = true;
                    for (var index = 0; index < token.Length; index++)
                    {
                        if (source[offset + index] == token[index])
                        {
                            continue;
                        }

                        matches = false;
                        break;
                    }

                    if (matches)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private sealed class OutputFile
        {
            public OutputFile(string fullPath, string relativePath)
            {
                FullPath = fullPath;
                RelativePath = SdkProjectPaths.NormalizeAssetPath(relativePath);
            }

            public string FullPath { get; }

            public string RelativePath { get; }
        }

        private sealed class OutputScanResult
        {
            private readonly IReadOnlyDictionary<string, ProviderEvidenceAccumulator> evidence;

            public OutputScanResult(
                int fileCount,
                long totalBytes,
                string inventorySha256,
                string[] rootFileNames,
                IReadOnlyDictionary<string, ProviderEvidenceAccumulator> evidence)
            {
                FileCount = fileCount;
                TotalBytes = totalBytes;
                InventorySha256 = inventorySha256;
                RootFileNames = Array.AsReadOnly(
                    rootFileNames ?? Array.Empty<string>());
                this.evidence = evidence;
            }

            public int FileCount { get; }

            public long TotalBytes { get; }

            public string InventorySha256 { get; }

            public IReadOnlyList<string> RootFileNames { get; }

            public ProviderEvidenceAccumulator GetEvidence(string providerId)
            {
                return evidence[providerId];
            }
        }

        private sealed class BuildManifestIdentity
        {
            public BuildManifestIdentity(string profileId, string manifestSha256)
            {
                ProfileId = profileId;
                ManifestSha256 = manifestSha256;
            }

            public string ProfileId { get; }

            public string ManifestSha256 { get; }
        }

        [Serializable]
        private sealed class SdkBuildAuditDocument
        {
            public int schemaVersion;
            public string status = string.Empty;
            public string profileId = string.Empty;
            public string selectionId = string.Empty;
            public string sdkGraphSha256 = string.Empty;
            public string sdkLockSha256 = string.Empty;
            public string sdkCatalogSha256 = string.Empty;
            public string packagesManifestSha256 = string.Empty;
            public string packagesLockSha256 = string.Empty;
            public string buildManifestSha256 = string.Empty;
            public string buildManifestFileSha256 = string.Empty;
            public string buildResult = string.Empty;
            public string buildTarget = string.Empty;
            public string outputPath = string.Empty;
            public int outputFileCount;
            public string[] outputRootFileNames = Array.Empty<string>();
            public string outputTotalBytes = string.Empty;
            public string outputInventorySha256 = string.Empty;
            public string nativePluginInventorySha256 = string.Empty;
            public string[] managedPackageIds = Array.Empty<string>();
            public string[] providerAssemblies = Array.Empty<string>();
            public SdkProviderAuditEntry[] providerEvidence =
                Array.Empty<SdkProviderAuditEntry>();
            public string[] violations = Array.Empty<string>();
            public string generatedAtUtc = string.Empty;
        }

        [Serializable]
        private sealed class SdkProviderAuditEntry
        {
            public string providerId = string.Empty;
            public bool selected;
            public int matchCount;
            public string disposition = string.Empty;
            public string[] sampleLocations = Array.Empty<string>();
        }
    }
}
