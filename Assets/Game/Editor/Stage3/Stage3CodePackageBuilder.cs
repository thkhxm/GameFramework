using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HybridCLR.Editor;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEngine;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 从目标平台实际 HybridCLR 产物生成可重现的 CodePackage 内容与 SHA-256 描述。
    /// </summary>
    public static class Stage3CodePackageBuilder
    {
        public const string CodePackageRoot = "Assets/Game/Content/CodePackage";
        private const string AssembliesDirectory = CodePackageRoot + "/assemblies";
        private const string SymbolsDirectory = CodePackageRoot + "/symbols";
        private const string MetadataDirectory = CodePackageRoot + "/metadata";
        private const string ManifestDirectory = CodePackageRoot + "/manifest";
        private const string DescriptorAssetPath = ManifestDirectory + "/code-package.json";

        public static CodePackageDescriptor Prepare(
            BuildTarget target,
            string codeVersion,
            bool includeSymbols,
            bool requireHybridClrOutput,
            IReadOnlyDictionary<string, string> assemblyOverrides = null,
            IReadOnlyDictionary<string, string> symbolOverrides = null)
        {
            if (string.IsNullOrWhiteSpace(codeVersion))
            {
                throw new ArgumentException("代码版本不能为空。", nameof(codeVersion));
            }

            EnsureDirectories();
            EditorUtility.UnloadUnusedAssetsImmediate();
            AssetDatabase.ReleaseCachedFileHandles();
            bool assetEditing = false;
            try
            {
                AssetDatabase.StartAssetEditing();
                assetEditing = true;

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var hybridDllRoot = ToAbsolutePath(
                SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target),
                projectRoot);
            var fallbackDllRoot = Path.Combine(projectRoot, "Library", "ScriptAssemblies");
            var sourceDllRoot = Directory.Exists(hybridDllRoot)
                ? hybridDllRoot
                : fallbackDllRoot;
            if (requireHybridClrOutput && !Directory.Exists(hybridDllRoot))
            {
                throw new BuildFailedException(
                    $"目标平台 {target} 尚无 HybridCLR 热更新 DLL，请先执行 Generate All：{hybridDllRoot}。");
            }

            var playerAssemblies = CompilationPipeline
                .GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .ToDictionary(assembly => assembly.name, StringComparer.Ordinal);
            var hotUpdateNames = SettingsUtil.HotUpdateAssemblyNamesExcludePreserved
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!hotUpdateNames.Contains(HotUpdateEntryDescriptor.AssemblyName, StringComparer.Ordinal))
            {
                throw new BuildFailedException("HybridCLR 设置缺少固定入口程序集。");
            }

            var files = new List<CodePackageFileDescriptor>();
            var assemblies = new List<HotUpdateAssemblyDescriptor>();
            var hotUpdateSet = new HashSet<string>(hotUpdateNames, StringComparer.Ordinal);
            foreach (var assemblyName in hotUpdateNames)
            {
                if (!playerAssemblies.TryGetValue(assemblyName, out var compiledAssembly))
                {
                    throw new BuildFailedException($"无法取得热更新程序集编译拓扑：{assemblyName}。");
                }

                var sourceDll = assemblyOverrides != null
                    && assemblyOverrides.TryGetValue(assemblyName, out var overriddenDll)
                        ? overriddenDll
                        : Path.Combine(sourceDllRoot, assemblyName + ".dll");
                if (!File.Exists(sourceDll))
                {
                    throw new BuildFailedException($"热更新 DLL 不存在：{sourceDll}。");
                }

                var dllAssetPath = $"{AssembliesDirectory}/{assemblyName}.dll.bytes";
                CopyToAsset(sourceDll, dllAssetPath);
                var dllFile = CreateFileDescriptor(
                    dllAssetPath,
                    CodePackageFileKind.HotUpdateAssembly);
                files.Add(dllFile);

                var pdbAddress = string.Empty;
                var sourcePdb = symbolOverrides != null
                    && symbolOverrides.TryGetValue(assemblyName, out var overriddenPdb)
                        ? overriddenPdb
                        : Path.Combine(sourceDllRoot, assemblyName + ".pdb");
                if (includeSymbols && File.Exists(sourcePdb))
                {
                    var pdbAssetPath = $"{SymbolsDirectory}/{assemblyName}.pdb.bytes";
                    CopyToAsset(sourcePdb, pdbAssetPath);
                    var pdbFile = CreateFileDescriptor(pdbAssetPath, CodePackageFileKind.Symbols);
                    files.Add(pdbFile);
                    pdbAddress = pdbFile.address;
                }

                var dependencies = compiledAssembly.assemblyReferences
                    .Select(reference => reference.name)
                    .Where(hotUpdateSet.Contains)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
                assemblies.Add(new HotUpdateAssemblyDescriptor
                {
                    assemblyName = assemblyName,
                    dllAddress = dllFile.address,
                    pdbAddress = pdbAddress,
                    dependencies = dependencies,
                });
            }

            var metadataAddresses = PrepareMetadata(
                target,
                requireHybridClrOutput,
                hotUpdateSet,
                files,
                projectRoot);
            var descriptor = new CodePackageDescriptor
            {
                appVersion = string.IsNullOrWhiteSpace(PlayerSettings.bundleVersion)
                    ? "0.0.0"
                    : PlayerSettings.bundleVersion,
                codeVersion = codeVersion,
                target = target.ToString(),
                unityVersion = Application.unityVersion,
                hybridClrVersion = ResolveHybridClrVersion(),
                files = files.OrderBy(file => file.address, StringComparer.Ordinal).ToArray(),
                assemblies = assemblies
                    .OrderBy(assembly => assembly.assemblyName, StringComparer.Ordinal)
                    .ToArray(),
                metadataAddresses = metadataAddresses,
            };
            descriptor.aotMetadataFingerprintSha256 =
                CodePackageValidator.ComputeAotMetadataFingerprint(descriptor.files);

            var json = CodePackageDescriptorSerializer.Serialize(descriptor, true);
            File.WriteAllText(
                ToAbsoluteAssetPath(DescriptorAssetPath),
                json,
                new UTF8Encoding(false));
            RemoveUnexpectedGeneratedContents(descriptor);
            ValidateGeneratedClosure(CodePackageDescriptorSerializer.Deserialize(
                File.ReadAllText(ToAbsoluteAssetPath(DescriptorAssetPath))));
            RemoveOrphanedMetaFiles();
            assetEditing = false;
            AssetDatabase.StopAssetEditing();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log(
                $"[STAGE3_CODE_PACKAGE_READY] 代码版本 {codeVersion}：{descriptor.assemblies.Length} 个热更新程序集、{descriptor.metadataAddresses.Length} 个 AOT 补充元数据、{descriptor.files.Length} 个 SHA-256 文件描述。");
            return descriptor;
            }
            finally
            {
                if (assetEditing)
                {
                    AssetDatabase.StopAssetEditing();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
            }
        }

        /// <summary>
        /// 校验代码包描述与磁盘有效载荷严格闭合，拒绝遗漏、残留或内容漂移。
        /// </summary>
        public static void ValidateGeneratedClosure(CodePackageDescriptor descriptor)
        {
            CodePackageValidator.ValidateShape(descriptor);
            var root = ToAbsoluteAssetPath(CodePackageRoot);
            var describedPaths = descriptor.files
                .Select(file => file.relativePath.Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (describedPaths.Distinct(StringComparer.Ordinal).Count() != describedPaths.Length)
            {
                throw new InvalidDataException("代码包描述包含重复的相对路径。");
            }

            var actualPaths = Directory.GetFiles(root, "*.bytes", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (!describedPaths.SequenceEqual(actualPaths, StringComparer.Ordinal))
            {
                var missing = describedPaths.Except(actualPaths, StringComparer.Ordinal);
                var unexpected = actualPaths.Except(describedPaths, StringComparer.Ordinal);
                throw new InvalidDataException(
                    $"代码包描述与磁盘有效载荷不闭合；缺失：{string.Join(", ", missing)}；残留：{string.Join(", ", unexpected)}。");
            }

            foreach (var file in descriptor.files)
            {
                var absolutePath = Path.GetFullPath(Path.Combine(
                    root,
                    file.relativePath.Replace('/', Path.DirectorySeparatorChar)));
                var info = new FileInfo(absolutePath);
                if (info.Length != file.size)
                {
                    throw new InvalidDataException(
                        $"代码包文件大小与描述不一致：{file.relativePath}。");
                }

                var sha256 = Sha256Utility.ComputeFile(absolutePath);
                if (!string.Equals(sha256, file.sha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"代码包文件 SHA-256 与描述不一致：{file.relativePath}。");
                }

                var expectedAddress = file.relativePath.EndsWith(".bytes", StringComparison.Ordinal)
                    ? file.relativePath.Substring(0, file.relativePath.Length - ".bytes".Length)
                    : string.Empty;
                if (!string.Equals(expectedAddress, file.address, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"代码包文件地址与相对路径不一致：{file.relativePath}。");
                }
            }

            var describedMetadataAddresses = descriptor.files
                .Where(file => file.kind == CodePackageFileKind.AotMetadata)
                .Select(file => file.address)
                .OrderBy(address => address, StringComparer.Ordinal)
                .ToArray();
            var loadingMetadataAddresses = descriptor.metadataAddresses
                .OrderBy(address => address, StringComparer.Ordinal)
                .ToArray();
            if (!describedMetadataAddresses.SequenceEqual(
                    loadingMetadataAddresses,
                    StringComparer.Ordinal))
            {
                throw new InvalidDataException("代码包 AOT 元数据文件与装载地址集合不一致。");
            }
        }

        private static string[] PrepareMetadata(
            BuildTarget target,
            bool requireHybridClrOutput,
            ISet<string> hotUpdateNames,
            ICollection<CodePackageFileDescriptor> files,
            string projectRoot)
        {
            var metadataRoot = ToAbsolutePath(
                SettingsUtil.GetAssembliesPostIl2CppStripDir(target),
                projectRoot);
            if (!Directory.Exists(metadataRoot))
            {
                if (requireHybridClrOutput)
                {
                    throw new BuildFailedException(
                        $"目标平台 {target} 尚无裁剪后 AOT 程序集：{metadataRoot}。");
                }

                return Array.Empty<string>();
            }

            var addresses = new List<string>();
            var metadataFiles = Directory.GetFiles(metadataRoot, "*.dll", SearchOption.TopDirectoryOnly)
                .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
                .ToArray();
            foreach (var source in metadataFiles)
            {
                var assemblyName = Path.GetFileNameWithoutExtension(source);
                if (hotUpdateNames.Contains(assemblyName)
                    || CodePackageValidator.IsLocalOnlyAotMetadataAssembly(assemblyName))
                {
                    continue;
                }

                var assetPath = $"{MetadataDirectory}/{assemblyName}.dll.bytes";
                CopyToAsset(source, assetPath);
                var descriptor = CreateFileDescriptor(assetPath, CodePackageFileKind.AotMetadata);
                files.Add(descriptor);
                addresses.Add(descriptor.address);
            }

            if (requireHybridClrOutput && addresses.Count == 0)
            {
                throw new BuildFailedException("HybridCLR Generate All 未产生可打包的 AOT 补充元数据。");
            }

            addresses.Sort(StringComparer.Ordinal);
            return addresses.ToArray();
        }

        private static CodePackageFileDescriptor CreateFileDescriptor(
            string assetPath,
            CodePackageFileKind kind)
        {
            var absolutePath = ToAbsoluteAssetPath(assetPath);
            var info = new FileInfo(absolutePath);
            if (!info.Exists || info.Length <= 0)
            {
                throw new InvalidDataException($"代码包文件为空或不存在：{assetPath}。");
            }

            return new CodePackageFileDescriptor
            {
                address = ToAddress(assetPath),
                relativePath = assetPath.Substring(CodePackageRoot.Length + 1),
                sha256 = Sha256Utility.ComputeFile(absolutePath),
                size = info.Length,
                kind = kind,
            };
        }

        private static string ToAddress(string assetPath)
        {
            var relative = assetPath.Substring(CodePackageRoot.Length + 1).Replace('\\', '/');
            var extension = Path.GetExtension(relative);
            return string.IsNullOrEmpty(extension)
                ? relative
                : relative.Substring(0, relative.Length - extension.Length);
        }

        private static string ResolveHybridClrVersion()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(SettingsUtil).Assembly);
            if (package == null || string.IsNullOrWhiteSpace(package.version))
            {
                throw new BuildFailedException("无法取得当前 HybridCLR 包版本。");
            }

            return package.version;
        }

        private static void EnsureDirectories()
        {
            EnsureAssetFolder(CodePackageRoot);
            EnsureAssetFolder(AssembliesDirectory);
            EnsureAssetFolder(SymbolsDirectory);
            EnsureAssetFolder(MetadataDirectory);
            EnsureAssetFolder(ManifestDirectory);
        }

        private static void EnsureAssetFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var name = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(parent) || !AssetDatabase.IsValidFolder(parent))
            {
                throw new DirectoryNotFoundException($"无法创建代码包目录，父目录不存在：{path}。");
            }

            AssetDatabase.CreateFolder(parent, name);
        }

        private static void RemoveUnexpectedGeneratedContents(
            CodePackageDescriptor descriptor)
        {
            if (descriptor == null)
            {
                throw new ArgumentNullException(nameof(descriptor));
            }

            var expectedRelativePaths = new HashSet<string>(
                descriptor.files.Select(file => file.relativePath.Replace('\\', '/')),
                StringComparer.Ordinal)
            {
                "manifest/code-package.json",
            };
            string packageRoot = ToAbsoluteAssetPath(CodePackageRoot);
            foreach (var directory in new[]
                     {
                         AssembliesDirectory,
                         SymbolsDirectory,
                         MetadataDirectory,
                         ManifestDirectory,
                     })
            {
                var absoluteDirectory = ToAbsoluteAssetPath(directory);
                foreach (var residualFile in Directory.GetFiles(
                             absoluteDirectory,
                             "*",
                             SearchOption.TopDirectoryOnly))
                {
                    if (residualFile.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string relativePath = Path.GetRelativePath(packageRoot, residualFile)
                        .Replace('\\', '/');
                    if (expectedRelativePaths.Contains(relativePath))
                    {
                        continue;
                    }

                    DeleteResidualFileWithRetry(residualFile);
                    string metaFile = residualFile + ".meta";
                    if (File.Exists(metaFile))
                    {
                        DeleteResidualFileWithRetry(metaFile);
                    }
                }
            }
        }

        private static void RemoveOrphanedMetaFiles()
        {
            foreach (var directory in new[]
                     {
                         AssembliesDirectory,
                         SymbolsDirectory,
                         MetadataDirectory,
                         ManifestDirectory,
                     })
            {
                var absoluteDirectory = ToAbsoluteAssetPath(directory);
                foreach (var metaFile in Directory.GetFiles(
                             absoluteDirectory,
                             "*.meta",
                             SearchOption.TopDirectoryOnly))
                {
                    var assetFile = metaFile.Substring(
                        0,
                        metaFile.Length - ".meta".Length);
                    if (!File.Exists(assetFile) && !Directory.Exists(assetFile))
                    {
                        DeleteResidualFileWithRetry(metaFile);
                    }
                }
            }
        }

        private static void DeleteResidualFileWithRetry(string path)
        {
            const int maximumAttempts = 30;
            const int retryDelayMilliseconds = 100;
            for (var attempt = 1; attempt <= maximumAttempts; attempt++)
            {
                try
                {
                    File.Delete(path);
                    return;
                }
                catch (IOException) when (attempt < maximumAttempts)
                {
                    // Unity 资产刷新或安全扫描可能短暂持有刚生成的元数据；只对共享冲突做有界重试。
                    Thread.Sleep(retryDelayMilliseconds);
                }
            }
        }

        private static void CopyToAsset(string sourcePath, string assetPath)
        {
            File.Copy(sourcePath, ToAbsoluteAssetPath(assetPath), true);
        }

        private static string ToAbsoluteAssetPath(string assetPath)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, assetPath));
        }

        private static string ToAbsolutePath(string path, string projectRoot)
        {
            return Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(projectRoot, path));
        }
    }
}
