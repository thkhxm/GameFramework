using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TGF.Game.Resource;
using UnityEngine;

namespace TGF.Game.Editor.Build
{
    /// <summary>导出当前 Windows 开发 Host 已验证的六包，供回环 HTTP 服务按包名托管。</summary>
    internal static class DevelopmentHostContentSnapshot
    {
        public static void Export(string sbpRoot, FrameworkCompatibilityReport report)
        {
            var version = FrameworkReleaseCompatibilityValidator.RequireSafePackageVersion(report.packageVersion);
            var project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var parent = Path.Combine(project, "Artifacts", "DevelopmentHost");
            FrameworkReleaseCompatibilityValidator.PrepareTrustedDirectoryForWriteAtPath(project, parent, "开发 Host 内容根");
            var destination = Path.Combine(parent, version);
            var staging = Path.Combine(parent, ".building-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                foreach (var package in report.packages)
                {
                    var source = Path.Combine(sbpRoot, "StandaloneWindows64", package.packageName, version);
                    var output = Directory.CreateDirectory(Path.Combine(staging, package.packageName)).FullName;
                    foreach (var name in DeployableFiles(package))
                    {
                        File.Copy(Path.Combine(source, name), Path.Combine(output, name));
                    }
                    // 再校验实际复制的字节，阻止正在替换的 SBP 输出混入候选目录。
                    var copy = FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(package.packageName, version, output);
                    if (JsonUtility.ToJson(copy) != JsonUtility.ToJson(package))
                    {
                        throw new InvalidDataException($"候选内容与相容性报告不一致：{package.packageName}。");
                    }
                }

                try
                {
                    Directory.Move(staging, destination);
                }
                catch (IOException) when (Directory.Exists(destination))
                {
                    FrameworkReleaseCompatibilityValidator.PrepareTrustedDirectoryForWriteAtPath(project, destination, "现有开发 Host 内容");
                    var expected = Directory.GetFiles(staging, "*", SearchOption.AllDirectories);
                    if (expected.Length != Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length ||
                        expected.Any(file => !MatchesExisting(staging, destination, file)))
                    {
                        throw new IOException($"该版本已有不同内容，请使用新的 PackageVersion：{version}。");
                    }
                }
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, true);
                }
            }
        }

        private static IEnumerable<string> DeployableFiles(FrameworkPackageCompatibilityRecord package)
        {
            var manifest = package.packageName + "_" + package.packageVersion;
            yield return package.packageName + ".version";
            yield return manifest + ".bytes";
            yield return manifest + ".hash";
            yield return manifest + ".json";
            foreach (var bundle in package.bundles)
            {
                yield return bundle.fileName;
            }
        }

        private static bool MatchesExisting(string staging, string destination, string file)
        {
            var existing = Path.Combine(destination, file.Substring(staging.Length + 1));
            return File.Exists(existing) && Sha256Utility.ComputeFile(file) == Sha256Utility.ComputeFile(existing);
        }
    }
}
