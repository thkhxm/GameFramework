using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 使用 Unity 6000.5 的公开 BuildProfile API 生成六个固定构建入口。
    /// </summary>
    public static class FrameworkBuildProfileGenerator
    {
        public const string ReadyMarker = "[FRAMEWORK_BUILD_PROFILES_READY]";

        [MenuItem("TGF/构建/生成全部 Build Profiles")]
        public static void GenerateFromMenu()
        {
            GenerateAll();
            FrameworkBuildStaticValidator.Validate();
            Debug.Log($"{ReadyMarker} 已生成并校验全部框架 Build Profiles。");
        }

        public static void GenerateForCli()
        {
            GenerateFromMenu();
        }

        public static void GenerateAll()
        {
            EnsureScenesExist();
            var installed = BuildProfile.GetInstalledPlatformModules();
            foreach (var definition in FrameworkBuildProfileCatalog.Definitions)
            {
                var namedTarget = FrameworkBuildStaticValidator.GetNamedTarget(definition.Target);
                PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(namedTarget, ManagedStrippingLevel.Medium);

                var profile = FindProfile(definition);
                if (profile == null)
                {
                    var platform = ResolveInstalledPlatform(definition.Target, installed);
                    profile = BuildProfile.CreateBuildProfile(
                        platform.platformGuid,
                        definition.AssetName,
                        null);
                    if (profile == null)
                    {
                        throw new InvalidOperationException(
                            $"Unity 未能创建 BuildProfile：{definition.AssetName}。请确认模块 {definition.RequiredModuleId} 已安装完成。");
                    }
                }

                ConfigureProfile(profile, definition);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        public static BuildProfile FindProfile(FrameworkBuildDefinition definition)
        {
            BuildProfile found = null;
            foreach (var profile in BuildProfile.GetAllBuildProfiles())
            {
                var settings = profile.GetComponent<FrameworkBuildProfileSettings>();
                var matchesId = settings != null
                    && string.Equals(settings.ProfileId, definition.ProfileId, StringComparison.OrdinalIgnoreCase);
                var matchesName = string.Equals(profile.name, definition.AssetName, StringComparison.Ordinal);
                if (!matchesId && !matchesName)
                {
                    continue;
                }

                if (found != null && found != profile)
                {
                    throw new InvalidOperationException(
                        $"发现重复构建 Profile：{definition.ProfileId}。请删除重复资产后重新生成。");
                }

                found = profile;
            }

            return found;
        }

        private static void ConfigureProfile(
            BuildProfile profile,
            FrameworkBuildDefinition definition)
        {
            profile.overrideGlobalScenes = true;
            profile.scenes = new[]
            {
                new EditorBuildSettingsScene(FrameworkBuildProfileCatalog.BootstrapScenePath, true),
                new EditorBuildSettingsScene(FrameworkBuildProfileCatalog.LauncherScenePath, true),
            };
            profile.scriptingDefines = definition.ScriptingDefines
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

            var settings = profile.GetComponent<FrameworkBuildProfileSettings>();
            if (settings == null)
            {
                settings = profile.CreateComponent<FrameworkBuildProfileSettings>();
                settings.name = "TGF Framework Build Settings";
            }

            settings.Configure(definition);
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(profile);
        }

        internal static InstalledPlatformInfo ResolveInstalledPlatform(
            FrameworkBuildTarget target,
            IReadOnlyList<InstalledPlatformInfo> installed)
        {
            var matches = installed
                .Where(platform => MatchesTarget(target, platform.displayName))
                .ToArray();
            if (matches.Length == 1)
            {
                return matches[0];
            }

            var installedNames = string.Join(", ", installed.Select(platform => platform.displayName));
            if (matches.Length == 0)
            {
                throw new InvalidOperationException(
                    $"没有找到 {target} 对应的已安装平台。Unity 当前报告：{installedNames}。");
            }

            throw new InvalidOperationException(
                $"{target} 匹配到多个 BuildProfile 平台：{string.Join(", ", matches.Select(platform => platform.displayName))}。");
        }

        internal static bool MatchesTarget(FrameworkBuildTarget target, string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return false;
            }

            switch (target)
            {
                case FrameworkBuildTarget.Windows64:
                    return displayName.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) >= 0
                        && displayName.IndexOf("Server", StringComparison.OrdinalIgnoreCase) < 0
                        && displayName.IndexOf("Universal", StringComparison.OrdinalIgnoreCase) < 0;
                case FrameworkBuildTarget.Android:
                    return displayName.IndexOf("Android", StringComparison.OrdinalIgnoreCase) >= 0;
                case FrameworkBuildTarget.Ios:
                    return displayName.IndexOf("iOS", StringComparison.OrdinalIgnoreCase) >= 0;
                case FrameworkBuildTarget.WebGl:
                    return displayName.IndexOf("Web", StringComparison.OrdinalIgnoreCase) >= 0;
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        private static void EnsureScenesExist()
        {
            var missing = new List<string>();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(FrameworkBuildProfileCatalog.BootstrapScenePath) == null)
            {
                missing.Add(FrameworkBuildProfileCatalog.BootstrapScenePath);
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(FrameworkBuildProfileCatalog.LauncherScenePath) == null)
            {
                missing.Add(FrameworkBuildProfileCatalog.LauncherScenePath);
            }

            if (missing.Count > 0)
            {
                throw new InvalidOperationException($"构建入口场景不存在：{string.Join(", ", missing)}。");
            }
        }
    }
}
