using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace TGF.Game.SDK.Authentication.Apple.Editor
{
    /// <summary>
    /// 仅在锁证明明确选择 Apple iOS 节点时，为导出的 Xcode 工程补齐原生桥、系统框架和 entitlement。
    /// </summary>
    public sealed class AppleAuthenticationXcodePostprocessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => 1000;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report == null)
            {
                throw new BuildFailedException("Apple SDK 未收到 Xcode 构建报告，已拒绝导出。");
            }

            if (report.summary.platform != BuildTarget.iOS)
            {
                return;
            }

            AppleSdkLockProof.RequireSelectedFromEnvironment();
            AppleXcodeProjectMutator.Apply(report.summary.outputPath);
        }
    }

    internal static class AppleXcodeProjectMutator
    {
        private const string BridgeFileName = "TGFAppleSignInBridge.mm";
        private const string AuthenticationServicesFramework = "AuthenticationServices.framework";
        private const string EntitlementFileName = "TGFAppleAuthentication.entitlements";
        private const string SignInEntitlementKey = "com.apple.developer.applesignin";
        private const string SignInEntitlementValue = "Default";

        public static void Apply(string xcodeProjectDirectory)
        {
            if (string.IsNullOrWhiteSpace(xcodeProjectDirectory)
                || !Directory.Exists(xcodeProjectDirectory))
            {
                throw new BuildFailedException("Apple SDK 找不到导出的 Xcode 工程，已拒绝导出。");
            }

            var projectPath = PBXProject.GetPBXProjectPath(xcodeProjectDirectory);
            if (!File.Exists(projectPath))
            {
                throw new BuildFailedException("Apple SDK 找不到 project.pbxproj，已拒绝导出。");
            }

            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            var mainTargetGuid = project.GetUnityMainTargetGuid();
            var frameworkTargetGuid = project.GetUnityFrameworkTargetGuid();
            if (string.IsNullOrEmpty(mainTargetGuid) || string.IsNullOrEmpty(frameworkTargetGuid))
            {
                throw new BuildFailedException("Apple SDK 无法解析 Unity 主目标或原生目标，已拒绝导出。");
            }

            var bridgeProjectPath = FindBridgeProjectPath(xcodeProjectDirectory);
            var bridgeGuid = project.FindFileGuidByProjectPath(bridgeProjectPath);
            if (string.IsNullOrEmpty(bridgeGuid))
            {
                bridgeGuid = project.AddFile(
                    bridgeProjectPath,
                    bridgeProjectPath,
                    PBXSourceTree.Source);
            }

            // 先移除该包唯一拥有的 source，再以正确原生目标加入，避免重复执行产生重复 build file。
            project.RemoveFileFromBuild(frameworkTargetGuid, bridgeGuid);
            project.AddFileToBuild(frameworkTargetGuid, bridgeGuid);
            if (!project.ContainsFramework(frameworkTargetGuid, AuthenticationServicesFramework))
            {
                project.AddFrameworkToProject(
                    frameworkTargetGuid,
                    AuthenticationServicesFramework,
                    false);
            }

            var entitlementProjectPath = ResolveEntitlementProjectPath(
                project.GetBuildPropertyForAnyConfig(
                    mainTargetGuid,
                    "CODE_SIGN_ENTITLEMENTS"));
            WriteSignInEntitlement(xcodeProjectDirectory, entitlementProjectPath);
            var entitlementGuid = project.FindFileGuidByProjectPath(entitlementProjectPath);
            if (string.IsNullOrEmpty(entitlementGuid))
            {
                project.AddFile(
                    entitlementProjectPath,
                    entitlementProjectPath,
                    PBXSourceTree.Source);
            }

            project.SetBuildProperty(
                mainTargetGuid,
                "CODE_SIGN_ENTITLEMENTS",
                entitlementProjectPath);
            project.WriteToFile(projectPath);

            VerifyPostprocessResult(
                xcodeProjectDirectory,
                entitlementProjectPath,
                mainTargetGuid,
                frameworkTargetGuid);
        }

        private static string FindBridgeProjectPath(string xcodeProjectDirectory)
        {
            var candidates = Directory.GetFiles(
                xcodeProjectDirectory,
                BridgeFileName,
                SearchOption.AllDirectories);
            if (candidates.Length != 1)
            {
                throw new BuildFailedException("Apple SDK 原生桥在 Xcode 导出中缺失或重复，已拒绝导出。");
            }

            return ToProjectRelativePath(xcodeProjectDirectory, candidates[0]);
        }

        private static string ResolveEntitlementProjectPath(string configuredPath)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                return EntitlementFileName;
            }

            var normalized = configuredPath.Trim().Trim('"').Replace('\\', '/');
            const string sourceRootPrefix = "$(SRCROOT)/";
            if (normalized.StartsWith(sourceRootPrefix, StringComparison.Ordinal))
            {
                normalized = normalized.Substring(sourceRootPrefix.Length);
            }

            if (string.IsNullOrWhiteSpace(normalized)
                || Path.IsPathRooted(normalized)
                || normalized.Contains("../")
                || normalized.Contains("..\\"))
            {
                throw new BuildFailedException("Apple SDK entitlement 路径不安全，已拒绝导出。");
            }

            return normalized;
        }

        private static void WriteSignInEntitlement(
            string xcodeProjectDirectory,
            string entitlementProjectPath)
        {
            var entitlementPath = ToAbsoluteProjectPath(
                xcodeProjectDirectory,
                entitlementProjectPath);
            var directory = Path.GetDirectoryName(entitlementPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new BuildFailedException("Apple SDK entitlement 缺少有效目录，已拒绝导出。");
            }

            Directory.CreateDirectory(directory);
            var document = new PlistDocument();
            if (File.Exists(entitlementPath))
            {
                document.ReadFromFile(entitlementPath);
            }
            else
            {
                document.Create();
            }

            PlistElementArray values;
            if (document.root.values.TryGetValue(SignInEntitlementKey, out var existing))
            {
                values = existing.AsArray();
                if (values == null)
                {
                    throw new BuildFailedException("Apple SDK entitlement 已存在冲突类型，已拒绝导出。");
                }

                values.values.Clear();
            }
            else
            {
                values = document.root.CreateArray(SignInEntitlementKey);
            }

            values.AddString(SignInEntitlementValue);
            File.WriteAllText(entitlementPath, document.WriteToString());
        }

        private static void VerifyPostprocessResult(
            string xcodeProjectDirectory,
            string entitlementProjectPath,
            string mainTargetGuid,
            string frameworkTargetGuid)
        {
            var projectPath = PBXProject.GetPBXProjectPath(xcodeProjectDirectory);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            if (!project.ContainsFramework(frameworkTargetGuid, AuthenticationServicesFramework))
            {
                throw new BuildFailedException("Apple SDK 未能链接 AuthenticationServices.framework，已拒绝导出。");
            }

            if (string.IsNullOrEmpty(project.FindFileGuidByProjectPath(
                    FindBridgeProjectPath(xcodeProjectDirectory))))
            {
                throw new BuildFailedException("Apple SDK 原生桥未加入 Xcode 工程，已拒绝导出。");
            }

            var configuredEntitlement = project.GetBuildPropertyForAnyConfig(
                mainTargetGuid,
                "CODE_SIGN_ENTITLEMENTS");
            if (!string.Equals(
                    ResolveEntitlementProjectPath(configuredEntitlement),
                    entitlementProjectPath,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("Apple SDK entitlement 未绑定到主目标，已拒绝导出。");
            }

            var entitlementPath = ToAbsoluteProjectPath(
                xcodeProjectDirectory,
                entitlementProjectPath);
            var document = new PlistDocument();
            document.ReadFromFile(entitlementPath);
            if (!document.root.values.TryGetValue(SignInEntitlementKey, out var value)
                || value.AsArray() == null
                || value.AsArray().values.Count != 1
                || !string.Equals(
                    value.AsArray().values[0].AsString(),
                    SignInEntitlementValue,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("Apple SDK entitlement 内容不正确，已拒绝导出。");
            }
        }

        private static string ToProjectRelativePath(string projectDirectory, string absolutePath)
        {
            var root = Path.GetFullPath(projectDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(absolutePath);
            var prefix = root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new BuildFailedException("Apple SDK Xcode 文件位于导出目录之外，已拒绝导出。");
            }

            return fullPath.Substring(prefix.Length).Replace('\\', '/');
        }

        private static string ToAbsoluteProjectPath(string projectDirectory, string projectRelativePath)
        {
            var root = Path.GetFullPath(projectDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(
                root,
                projectRelativePath.Replace('/', Path.DirectorySeparatorChar)));
            var prefix = root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new BuildFailedException("Apple SDK entitlement 路径越出了导出目录，已拒绝导出。");
            }

            return fullPath;
        }
    }
}
