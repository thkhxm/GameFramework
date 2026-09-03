using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 以 fail-closed 方式验证 BuildProfile、IL2CPP 与裁剪基线。
    /// </summary>
    public static class FrameworkBuildStaticValidator
    {
        public const string ReadyMarker = "[FRAMEWORK_STAGE9_BUILD_STATIC_READY]";

        public static void ValidateForCli()
        {
            Validate();
            Debug.Log($"{ReadyMarker} 六个 BuildProfile、IL2CPP 和 Medium 裁剪基线校验通过。");
        }

        public static void Validate()
        {
            var profileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in FrameworkBuildProfileCatalog.Definitions)
            {
                if (!profileIds.Add(definition.ProfileId))
                {
                    throw new InvalidOperationException($"构建 Profile 标识重复：{definition.ProfileId}。");
                }

                var profile = FrameworkBuildProfileGenerator.FindProfile(definition)
                    ?? throw new InvalidOperationException($"缺少 BuildProfile：{definition.AssetName}。");
                ValidateProfile(profile, definition);
                ValidatePlayerSettings(definition.Target);
            }

            if (profileIds.Count != 6)
            {
                throw new InvalidOperationException($"必须固定六个构建 Profile，当前目录为 {profileIds.Count} 个。");
            }
        }

        private static void ValidateProfile(
            BuildProfile profile,
            FrameworkBuildDefinition definition)
        {
            ValidateProfilePlatform(profile, definition);

            if (!profile.overrideGlobalScenes)
            {
                throw new InvalidOperationException($"{definition.AssetName} 未覆盖全局场景列表。");
            }

            var expectedScenes = new[]
            {
                FrameworkBuildProfileCatalog.BootstrapScenePath,
                FrameworkBuildProfileCatalog.LauncherScenePath,
            };
            var scenes = profile.scenes ?? Array.Empty<EditorBuildSettingsScene>();
            if (scenes.Length != expectedScenes.Length)
            {
                throw new InvalidOperationException($"{definition.AssetName} 的场景数量不正确。");
            }

            for (var index = 0; index < expectedScenes.Length; index++)
            {
                if (!scenes[index].enabled
                    || !string.Equals(scenes[index].path, expectedScenes[index], StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"{definition.AssetName} 的场景索引 {index} 必须为 {expectedScenes[index]} 且启用。");
                }
            }

            var expectedDefines = definition.ScriptingDefines
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            var actualDefines = (profile.scriptingDefines ?? Array.Empty<string>())
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            if (!expectedDefines.SequenceEqual(actualDefines, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"{definition.AssetName} 的 Scripting Define 与目录不一致。");
            }

            if (actualDefines.Contains("TGF_ENABLE_ENTITIES", StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"{definition.AssetName} 不得默认启用 Entities。");
            }

            var settings = profile.GetComponent<FrameworkBuildProfileSettings>()
                ?? throw new InvalidOperationException($"{definition.AssetName} 缺少框架构建设置子资产。");
            if (!Matches(settings, definition))
            {
                throw new InvalidOperationException($"{definition.AssetName} 的框架构建设置与目录不一致。");
            }
        }

        private static void ValidateProfilePlatform(
            BuildProfile profile,
            FrameworkBuildDefinition definition)
        {
            var serializedProfile = new SerializedObject(profile);
            var buildTargetProperty = serializedProfile.FindProperty("m_BuildTarget")
                ?? throw new InvalidOperationException(
                    $"{definition.AssetName} 缺少 Unity BuildProfile.m_BuildTarget，无法验证真实构建平台。");
            var platformIdProperty = serializedProfile.FindProperty("m_PlatformId")
                ?? throw new InvalidOperationException(
                    $"{definition.AssetName} 缺少 Unity BuildProfile.m_PlatformId，无法验证平台模块身份。");
            var subtargetProperty = serializedProfile.FindProperty("m_Subtarget")
                ?? throw new InvalidOperationException(
                    $"{definition.AssetName} 缺少 Unity BuildProfile.m_Subtarget，无法验证平台子目标。");

            var expectedBuildTarget = GetBuildTarget(definition.Target);
            var actualBuildTarget = (BuildTarget)buildTargetProperty.intValue;
            if (actualBuildTarget != expectedBuildTarget)
            {
                throw new InvalidOperationException(
                    $"{definition.AssetName} 的真实 BuildTarget 为 {actualBuildTarget}，目录要求 {expectedBuildTarget}。");
            }

            var installedPlatform = FrameworkBuildProfileGenerator.ResolveInstalledPlatform(
                definition.Target,
                BuildProfile.GetInstalledPlatformModules());
            var actualPlatformId = GetSerializedPlatformId(platformIdProperty, definition.AssetName);
            var expectedPlatformId = installedPlatform.platformGuid.ToString();
            if (!string.Equals(actualPlatformId, expectedPlatformId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"{definition.AssetName} 的真实平台模块为 {actualPlatformId}，" +
                    $"目录要求 {installedPlatform.displayName}/{expectedPlatformId}。");
            }

            var expectedSubtarget = definition.Target == FrameworkBuildTarget.Windows64
                ? (int)StandaloneBuildSubtarget.Player
                : 0;
            if (subtargetProperty.intValue != expectedSubtarget)
            {
                throw new InvalidOperationException(
                    $"{definition.AssetName} 的平台子目标为 {subtargetProperty.intValue}，期望 {expectedSubtarget}。");
            }
        }

        private static string GetSerializedPlatformId(
            SerializedProperty platformIdProperty,
            string assetName)
        {
            switch (platformIdProperty.propertyType)
            {
                case SerializedPropertyType.String:
                    return platformIdProperty.stringValue;
                case SerializedPropertyType.Hash128:
                    return platformIdProperty.hash128Value.ToString();
                default:
                    throw new InvalidOperationException(
                        $"{assetName} 的 Unity BuildProfile.m_PlatformId 序列化类型为 " +
                        $"{platformIdProperty.propertyType}，无法进行确定性平台验证。");
            }
        }

        private static bool Matches(
            FrameworkBuildProfileSettings settings,
            FrameworkBuildDefinition definition)
        {
            return string.Equals(settings.ProfileId, definition.ProfileId, StringComparison.Ordinal)
                && string.Equals(settings.DisplayName, definition.DisplayName, StringComparison.Ordinal)
                && settings.Target == definition.Target
                && settings.ResourceMode == definition.ResourceMode
                && settings.ServerEnvironment == definition.ServerEnvironment
                && settings.LogLevel == definition.LogLevel
                && settings.SigningMode == definition.SigningMode
                && string.Equals(settings.OutputPath, definition.OutputPath, StringComparison.Ordinal)
                && string.Equals(settings.RequiredModuleId, definition.RequiredModuleId, StringComparison.Ordinal)
                && settings.DevelopmentBuild == definition.DevelopmentBuild
                && settings.AndroidAppBundle == definition.AndroidAppBundle
                && settings.PlayerSmokeSupported == definition.PlayerSmokeSupported
                && string.Equals(
                    settings.DefaultSdkSelectionId,
                    definition.DefaultSdkSelectionId,
                    StringComparison.Ordinal);
        }

        private static void ValidatePlayerSettings(FrameworkBuildTarget target)
        {
            var namedTarget = GetNamedTarget(target);
            if (PlayerSettings.GetScriptingBackend(namedTarget) != ScriptingImplementation.IL2CPP)
            {
                throw new InvalidOperationException($"{target} 必须使用 IL2CPP。");
            }

            if (PlayerSettings.GetManagedStrippingLevel(namedTarget) != ManagedStrippingLevel.Medium)
            {
                throw new InvalidOperationException($"{target} 必须使用 Medium Managed Stripping Level。");
            }
        }

        public static NamedBuildTarget GetNamedTarget(FrameworkBuildTarget target)
        {
            switch (target)
            {
                case FrameworkBuildTarget.Windows64:
                    return NamedBuildTarget.Standalone;
                case FrameworkBuildTarget.Android:
                    return NamedBuildTarget.Android;
                case FrameworkBuildTarget.Ios:
                    return NamedBuildTarget.iOS;
                case FrameworkBuildTarget.WebGl:
                    return NamedBuildTarget.WebGL;
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        public static BuildTarget GetBuildTarget(FrameworkBuildTarget target)
        {
            switch (target)
            {
                case FrameworkBuildTarget.Windows64:
                    return BuildTarget.StandaloneWindows64;
                case FrameworkBuildTarget.Android:
                    return BuildTarget.Android;
                case FrameworkBuildTarget.Ios:
                    return BuildTarget.iOS;
                case FrameworkBuildTarget.WebGl:
                    return BuildTarget.WebGL;
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }
    }
}
