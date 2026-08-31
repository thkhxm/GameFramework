using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HybridCLR.Editor;
using HybridCLR.Editor.Commands;
using HybridCLR.Editor.Installer;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Effects;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 集中维护阶段三命令行名称到 Unity 构建目标的确定性映射。
    /// </summary>
    public static class Stage3BuildTargetCatalog
    {
        private static readonly string[] orderedNames =
        {
            "Windows",
            "Android",
            "iOS",
            "WebGL",
        };

        public static IReadOnlyList<string> OrderedNames => orderedNames;

        public static BuildTarget Parse(string name)
        {
            switch (name)
            {
                case "Windows":
                    return BuildTarget.StandaloneWindows64;
                case "Android":
                    return BuildTarget.Android;
                case "iOS":
                    return BuildTarget.iOS;
                case "WebGL":
                    return BuildTarget.WebGL;
                default:
                    throw new ArgumentException($"未知的阶段三构建目标：{name}。", nameof(name));
            }
        }
    }

    public static class Stage3HybridClrGate
    {
        public const string RequiredPackageVersion = "8.14.1";

        private static readonly string[] RequiredDotweenAotAssemblyFiles =
        {
            "DOTween.dll",
            "DOTweenPro.dll",
            "TGF.Game.Presentation.AOT.dll",
        };

        [MenuItem("TGF/阶段三/验证 HybridCLR 安装状态")]
        public static void ValidateInstallation()
        {
            if (!CommercialTweenAdapterGate.IsAvailable)
            {
                throw new BuildFailedException(
                    "DOTween AOT 本机实现尚未通过自动供给与版本门禁，拒绝生成不含 DOTween 的 HybridCLR Player。" +
                    CommercialTweenAdapterGate.BlockReason);
            }

            var installer = new InstallerController();
            if (!string.Equals(installer.PackageVersion, RequiredPackageVersion, StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"HybridCLR 包版本必须为 {RequiredPackageVersion}，当前为 {installer.PackageVersion}。");
            }

            if (!installer.HasInstalledHybridCLR())
            {
                throw new BuildFailedException("HybridCLR 本地 libil2cpp 尚未安装。");
            }

            if (installer.GetCompatibleType() != InstallerController.CompatibleType.Compatible)
            {
                throw new BuildFailedException("当前 Unity 与 HybridCLR 安装器兼容性门禁未通过。");
            }

            if (!string.Equals(
                    installer.InstalledLibil2cppVersion?.Trim(),
                    RequiredPackageVersion,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"本地 libil2cpp 版本必须为 {RequiredPackageVersion}，当前为 {installer.InstalledLibil2cppVersion}。");
            }

            var hotUpdateNames = new HashSet<string>(
                SettingsUtil.HotUpdateAssemblyNamesExcludePreserved,
                StringComparer.Ordinal);
            if (!hotUpdateNames.Contains(HotUpdateEntryDescriptor.AssemblyName))
            {
                throw new BuildFailedException("HybridCLR 设置未包含固定热更新入口程序集。");
            }

            var forbidden = hotUpdateNames
                .Where(name => name.EndsWith(".AOT", StringComparison.Ordinal)
                    || string.Equals(
                        name,
                        "TGF.Game.Performance.Entities.AOT",
                        StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (forbidden.Length > 0)
            {
                throw new BuildFailedException(
                    $"HybridCLR 热更新程序集包含 AOT 禁止项：{string.Join(",", forbidden)}。");
            }

            Debug.Log(
                $"[STAGE3_HYBRIDCLR_INSTALL_OK] HybridCLR {RequiredPackageVersion} 安装状态、入口与 AOT 排除门禁通过。");
        }

        [MenuItem("TGF/阶段三/HybridCLR Generate All/Windows")]
        public static void GenerateAllWindows() => GenerateAll(BuildTarget.StandaloneWindows64);

        [MenuItem("TGF/阶段三/HybridCLR Generate All/Android")]
        public static void GenerateAllAndroid() => GenerateAll(BuildTarget.Android);

        [MenuItem("TGF/阶段三/HybridCLR Generate All/iOS")]
        public static void GenerateAllIos() => GenerateAll(BuildTarget.iOS);

        [MenuItem("TGF/阶段三/HybridCLR Generate All/WebGL")]
        public static void GenerateAllWebGl() => GenerateAll(BuildTarget.WebGL);

        public static void GenerateAll(BuildTarget target)
        {
            ValidateInstallation();
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(group, target))
            {
                throw new BuildFailedException($"无法切换到目标平台：{target}。");
            }

            PrebuildCommand.GenerateAll();
            NormalizeTrackedGeneratedTextFiles();
            var dllDirectory = SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            var metadataDirectory = SettingsUtil.GetAssembliesPostIl2CppStripDir(target);
            if (!System.IO.Directory.Exists(dllDirectory)
                || !System.IO.Directory.Exists(metadataDirectory))
            {
                throw new BuildFailedException(
                    $"HybridCLR Generate All 未产生完整目录：{dllDirectory}；{metadataDirectory}。");
            }

            ValidateDotweenAotOutput(metadataDirectory);

            Debug.Log($"[STAGE3_HYBRIDCLR_GENERATE_ALL_OK] 目标平台 {target} 的 Generate All 已完成。");
        }

        public static void ValidateDotweenAotOutput(string metadataDirectory)
        {
            if (string.IsNullOrWhiteSpace(metadataDirectory))
            {
                throw new BuildFailedException("DOTween 裁剪后 AOT 目录不能为空。");
            }

            string resolvedDirectory = Path.GetFullPath(metadataDirectory);
            string[] invalidFiles = RequiredDotweenAotAssemblyFiles
                .Where(fileName =>
                {
                    string path = Path.Combine(resolvedDirectory, fileName);
                    return !File.Exists(path) || new FileInfo(path).Length <= 0;
                })
                .ToArray();
            if (invalidFiles.Length > 0)
            {
                throw new BuildFailedException(
                    $"HybridCLR 裁剪后 AOT 产物缺少非空 DOTween 程序集：{string.Join(",", invalidFiles)}；" +
                    $"目录：{resolvedDirectory}。");
            }
        }

        private static void NormalizeTrackedGeneratedTextFiles()
        {
            foreach (var relativePath in new[]
                     {
                         "Assets/HybridCLRGenerate/AOTGenericReferences.cs",
                         "Assets/HybridCLRGenerate/link.xml",
                     })
            {
                var absolutePath = Path.GetFullPath(
                    Path.Combine(Application.dataPath, "..", relativePath));
                if (!File.Exists(absolutePath))
                {
                    throw new BuildFailedException($"HybridCLR 缺少受控生成文件：{relativePath}。");
                }

                var lines = File.ReadAllLines(absolutePath);
                var normalized = string.Join(
                    "\n",
                    lines.Select(line => line.TrimEnd(' ', '\t'))) + "\n";
                File.WriteAllText(absolutePath, normalized, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(
                    relativePath,
                    ImportAssetOptions.ForceSynchronousImport);
            }
        }
    }
}
