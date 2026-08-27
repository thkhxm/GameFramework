using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HybridCLR.Editor.Installer;
using HybridCLR.Editor.Settings;
using NugetForUnity;
using NugetForUnity.Models;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.Stage0
{
    /// <summary>
    /// 为命令行和编辑器提供阶段零依赖安装入口。
    /// </summary>
    public static class Stage0DependencyInstaller
    {
        private const string MessagePackPackageId = "MessagePack";
        private const string MessagePackVersion = "3.1.7";
        private const string HybridClrRepositoryUrl = "https://github.com/focus-creative-games/hybridclr";
        private const string Il2CppPlusRepositoryUrl = "https://github.com/focus-creative-games/il2cpp_plus";

        /// <summary>
        /// 安装并核验 MessagePack 的精确 NuGet 版本及其传递依赖。
        /// </summary>
        [MenuItem("TGF/Game Framework/阶段 0/安装 MessagePack NuGet 依赖")]
        public static void InstallMessagePack()
        {
            var package = new NugetPackageIdentifier(MessagePackPackageId, MessagePackVersion)
            {
                IsManuallyInstalled = true,
            };

            var installed = NugetPackageInstaller.InstallIdentifier(
                package,
                refreshAssets: true,
                isSlimRestoreInstall: false,
                allowUpdateForExplicitlyInstalled: false);

            if (!installed)
            {
                throw new InvalidOperationException($"无法安装 NuGet 依赖 {MessagePackPackageId} {MessagePackVersion}。");
            }

            VerifyMessagePackPackageConfig();
            Debug.Log($"[阶段零依赖] 已安装并锁定 {MessagePackPackageId} {MessagePackVersion}。");
        }

        /// <summary>
        /// 安装与当前 Unity 版本匹配的 HybridCLR 本地 IL2CPP 工具链。
        /// </summary>
        [MenuItem("TGF/Game Framework/阶段 0/安装 HybridCLR 工具链")]
        public static void InstallHybridClr()
        {
            var settings = HybridCLRSettings.Instance;
            settings.enable = true;
            settings.useGlobalIl2cpp = false;
            settings.hybridclrRepoURL = HybridClrRepositoryUrl;
            settings.il2cppPlusRepoURL = Il2CppPlusRepositoryUrl;
            HybridCLRSettings.Save();

            var controller = new InstallerController();
            var installedVersion = controller.InstalledLibil2cppVersion?.Trim();
            if (!controller.HasInstalledHybridCLR() || !string.Equals(installedVersion, controller.PackageVersion, StringComparison.Ordinal))
            {
                controller.InstallDefaultHybridCLR();
                controller = new InstallerController();
                installedVersion = controller.InstalledLibil2cppVersion?.Trim();
            }

            if (!controller.HasInstalledHybridCLR() || !string.Equals(installedVersion, controller.PackageVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"HybridCLR 工具链版本核验失败，包版本为 {controller.PackageVersion}，本地版本为 {installedVersion ?? "缺失"}。");
            }

            Debug.Log($"[阶段零依赖] HybridCLR 工具链安装完成，版本 {installedVersion}。");
        }

        private static void VerifyMessagePackPackageConfig()
        {
            var configPath = Path.Combine(Application.dataPath, "packages.config");
            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException("NuGetForUnity 未生成 packages.config。", configPath);
            }

            var document = XDocument.Load(configPath);
            var messagePackEntry = document
                .Descendants("package")
                .SingleOrDefault(element => string.Equals(
                    element.Attribute("id")?.Value,
                    MessagePackPackageId,
                    StringComparison.OrdinalIgnoreCase));

            var actualVersion = messagePackEntry?.Attribute("version")?.Value;
            if (!string.Equals(actualVersion, MessagePackVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"packages.config 中的 {MessagePackPackageId} 版本应为 {MessagePackVersion}，实际为 {actualVersion ?? "缺失"}。");
            }
        }
    }
}
