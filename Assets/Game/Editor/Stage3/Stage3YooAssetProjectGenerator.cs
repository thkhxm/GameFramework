using System;
using System.Linq;
using System.IO;
using TGF.Game.Resource;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;
using YooAsset.Editor;

namespace TGF.Game.Editor.Stage3
{
    public static class Stage3YooAssetProjectGenerator
    {
        public const string RuntimeSettingAssetPath =
            "Assets/Game/Settings/Stage3/Resources/YooAssetSettings.asset";

        [MenuItem("TGF/阶段三/生成 YooAsset 六包设置")]
        public static void Generate()
        {
            EnsureYooAssetRuntimeSetting();
            EnsureContentDirectoriesExist();
            EnsureLeaseTestScene();
            AssetBundleCollectorSettingData.ClearAll();
            AssetBundleCollectorSettingData.ModifyUniqueBundleName(true);

            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                var packageName = ResourcePackageCatalog.GetPackageName(id);
                var contentDirectory = ResourcePackageCatalog.GetContentDirectory(id);
                var package = AssetBundleCollectorSettingData.CreatePackage(packageName);
                package.PackageDesc = $"阶段三六包清单：{packageName}";
                package.EnableAddressable = true;
                package.SupportExtensionless = true;
                package.LocationToLower = false;
                package.IncludeAssetGUID = true;
                package.AutoCollectShaders = id == ResourcePackageId.Content;

                if (id == ResourcePackageId.Localization)
                {
                    CreateLocalizationGroups(package, contentDirectory);
                }
                else if (id == ResourcePackageId.Content)
                {
                    CreateContentGroups(package, contentDirectory);
                }
                else
                {
                    var group = AssetBundleCollectorSettingData.CreateGroup(package, "Main");
                    group.GroupDesc = $"{packageName} 确定性主收集组";
                    group.AssetTags = $"stage3;{packageName}";
                    var collector = CreateCollector(
                        contentDirectory,
                        contentDirectory,
                        nameof(PackDirectory),
                        $"stage3;{packageName}");
                    AssetBundleCollectorSettingData.CreateCollector(group, collector);
                }
            }

            AssetBundleCollectorSettingData.SaveFile();
            Stage3ResourceIdGenerator.Generate();
            ValidateGeneratedSetting();
            Debug.Log("[STAGE3_YOOASSET_SETTINGS_OK] YooAsset 六包设置已生成并通过目录校验。");
        }

        public static void ValidateGeneratedSetting()
        {
            ValidateYooAssetRuntimeSetting();
            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            var packages = AssetBundleCollectorSettingData.Setting.Packages;
            var expected = ResourcePackageCatalog.OrderedIds
                .Select(ResourcePackageCatalog.GetPackageName)
                .ToArray();
            var actual = packages
                .Select(package => package.PackageName)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

            if (!expected.OrderBy(value => value, StringComparer.Ordinal).SequenceEqual(actual))
            {
                throw new InvalidOperationException(
                    $"YooAsset 六包设置不完整。期望：{string.Join(",", expected)}；实际：{string.Join(",", actual)}。");
            }

            foreach (var package in packages)
            {
                if (!package.EnableAddressable || !package.SupportExtensionless
                    || package.Groups.Count == 0
                    || package.Groups.Any(group => group.Collectors.Count != 1))
                {
                    throw new InvalidOperationException($"资源包设置不符合阶段三约束：{package.PackageName}。");
                }

                package.CheckConfigError();
            }
        }

        private static void EnsureYooAssetRuntimeSetting()
        {
            var settingType = typeof(YooAssets).Assembly.GetType(
                "YooAsset.YooAssetSettings",
                true,
                false);
            var guids = AssetDatabase.FindAssets($"t:{settingType.Name}");
            if (guids.Length > 1)
            {
                throw new InvalidOperationException(
                    $"项目存在多个 YooAssetSettings：{string.Join(",", guids.Select(AssetDatabase.GUIDToAssetPath))}。");
            }

            ScriptableObject setting;
            if (guids.Length == 0)
            {
                EnsureAssetFolder("Assets/Game/Settings");
                EnsureAssetFolder("Assets/Game/Settings/Stage3");
                EnsureAssetFolder("Assets/Game/Settings/Stage3/Resources");
                setting = ScriptableObject.CreateInstance(settingType);
                AssetDatabase.CreateAsset(setting, RuntimeSettingAssetPath);
            }
            else
            {
                var existingPath = AssetDatabase.GUIDToAssetPath(guids[0]);
                if (!string.Equals(
                        existingPath,
                        RuntimeSettingAssetPath,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"YooAssetSettings 必须位于固定路径 {RuntimeSettingAssetPath}，实际为 {existingPath}。");
                }

                setting = AssetDatabase.LoadAssetAtPath<ScriptableObject>(existingPath);
            }

            var serialized = new SerializedObject(setting);
            serialized.FindProperty("DefaultYooFolderName").stringValue = "yoo";
            serialized.FindProperty("PackageManifestPrefix").stringValue = string.Empty;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(setting);
            AssetDatabase.SaveAssets();
        }

        private static void ValidateYooAssetRuntimeSetting()
        {
            var guids = AssetDatabase.FindAssets("t:YooAssetSettings");
            if (guids.Length != 1)
            {
                throw new InvalidOperationException(
                    $"YooAssetSettings 数量必须为 1，实际为 {guids.Length}。");
            }

            var setting = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
                AssetDatabase.GUIDToAssetPath(guids[0]));
            var serialized = new SerializedObject(setting);
            var folder = serialized.FindProperty("DefaultYooFolderName")?.stringValue;
            var prefix = serialized.FindProperty("PackageManifestPrefix")?.stringValue;
            if (!string.Equals(folder, "yoo", StringComparison.Ordinal)
                || !string.IsNullOrEmpty(prefix))
            {
                throw new InvalidOperationException(
                    "YooAssetSettings 必须使用内置目录 yoo 且保持清单前缀为空。");
            }
        }

        private static void EnsureAssetFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(parent) || !AssetDatabase.IsValidFolder(parent))
            {
                throw new DirectoryNotFoundException($"无法创建 YooAsset 设置目录：{path}。");
            }

            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static void EnsureContentDirectoriesExist()
        {
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var directory = ResourcePackageCatalog.GetContentDirectory(
                    ResourcePackageCatalog.OrderedIds[index]);
                if (!AssetDatabase.IsValidFolder(directory))
                {
                    throw new InvalidOperationException($"阶段三内容目录不存在：{directory}。");
                }
            }
        }

        private static void EnsureLeaseTestScene()
        {
            const string sceneDirectory =
                "Assets/Game/Content/ContentPackage/Scenes";
            const string scenePath = sceneDirectory + "/Stage3LeaseTest.unity";
            if (!AssetDatabase.IsValidFolder(sceneDirectory))
            {
                AssetDatabase.CreateFolder(
                    "Assets/Game/Content/ContentPackage",
                    "Scenes");
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null)
            {
                return;
            }

            var replaceEmptyUntitledScene = ShouldReplaceEmptyUntitledScene();
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                replaceEmptyUntitledScene ? NewSceneMode.Single : NewSceneMode.Additive);
            var root = new GameObject("Stage3LeaseSceneRoot");
            SceneManager.MoveGameObjectToScene(root, scene);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
            {
                throw new InvalidOperationException($"无法生成阶段三租约测试场景：{scenePath}。");
            }

            if (replaceEmptyUntitledScene)
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                return;
            }

            if (!EditorSceneManager.CloseScene(scene, true))
            {
                throw new InvalidOperationException($"无法关闭阶段三租约测试场景：{scenePath}。");
            }
        }

        private static bool ShouldReplaceEmptyUntitledScene()
        {
            var hasUntitledScene = false;
            for (var index = 0; index < SceneManager.sceneCount; index++)
            {
                var loadedScene = SceneManager.GetSceneAt(index);
                if (!string.IsNullOrEmpty(loadedScene.path))
                {
                    continue;
                }

                hasUntitledScene = true;
                if (loadedScene.isDirty || loadedScene.rootCount > 0)
                {
                    throw new InvalidOperationException(
                        "检测到包含未保存内容的无标题场景。请先保存或关闭该场景，再生成阶段三资源设置。");
                }
            }

            if (!hasUntitledScene)
            {
                return false;
            }

            if (SceneManager.sceneCount != 1)
            {
                throw new InvalidOperationException(
                    "检测到无标题场景与其他场景同时打开。请先保存或关闭无标题场景，再生成阶段三资源设置。");
            }

            return true;
        }

        private static void CreateLocalizationGroups(
            AssetBundleCollectorPackage package,
            string packageRoot)
        {
            var tablesRoot = packageRoot + "/Tables";
            if (!AssetDatabase.IsValidFolder(tablesRoot))
            {
                throw new InvalidOperationException(
                    $"LocalizationPackage 缺少语言表根目录：{tablesRoot}。");
            }

            var directories = AssetDatabase.GetSubFolders(tablesRoot)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var locales = directories
                .Select(Path.GetFileName)
                .ToArray();
            if (!locales.Contains("Shared", StringComparer.Ordinal)
                || !locales.Contains("zh-CN", StringComparer.Ordinal)
                || !locales.Contains("en", StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    "LocalizationPackage 必须至少包含 Tables/Shared、Tables/zh-CN 与 Tables/en。"
                );
            }

            foreach (var directory in directories)
            {
                var locale = Path.GetFileName(directory);
                var shared = string.Equals(locale, "Shared", StringComparison.Ordinal);
                var tag = shared
                    ? "locale.shared;" + string.Join(
                        ";",
                        locales
                            .Where(value => !string.Equals(value, "Shared", StringComparison.Ordinal))
                            .Select(value => $"locale.{value}")
                            .OrderBy(value => value, StringComparer.Ordinal))
                    : $"locale.{locale}";
                var group = AssetBundleCollectorSettingData.CreateGroup(
                    package,
                    shared ? "Locale.Shared" : $"Locale.{locale}");
                group.GroupDesc = shared
                    ? "所有语言共享依赖，默认随包。"
                    : $"语言 {locale} 的独立下载组。";
                group.AssetTags = $"stage3;LocalizationPackage;{tag}";
                AssetBundleCollectorSettingData.CreateCollector(
                    group,
                    CreateCollector(directory, packageRoot, nameof(PackCollector), tag));
            }
        }

        /// <summary>
        /// ContentPackage 除常规内容根外，还显式收集 Launcher 运行时打开的阶段4面板。
        /// 该目录不迁移，避免破坏表现资产和字体引用的 GUID。
        /// </summary>
        private static void CreateContentGroups(
            AssetBundleCollectorPackage package,
            string packageRoot)
        {
            var mainGroup = AssetBundleCollectorSettingData.CreateGroup(package, "Main");
            mainGroup.GroupDesc = "ContentPackage 确定性主收集组";
            mainGroup.AssetTags = "stage3;ContentPackage";
            AssetBundleCollectorSettingData.CreateCollector(
                mainGroup,
                CreateCollector(
                    packageRoot,
                    packageRoot,
                    nameof(PackDirectory),
                    "stage3;ContentPackage"));

            const string presentationDirectory = "Assets/Game/Content/UI/Stage4";
            const string presentationAddressRoot = "Assets/Game/Content";
            if (!AssetDatabase.IsValidFolder(presentationDirectory))
            {
                throw new InvalidOperationException(
                    $"ContentPackage 缺少阶段4运行时面板目录：{presentationDirectory}。");
            }

            var presentationGroup = AssetBundleCollectorSettingData.CreateGroup(
                package,
                "Presentation.Stage4");
            presentationGroup.GroupDesc = "Launcher 热更新演示面板与依赖。";
            presentationGroup.AssetTags = "stage3;ContentPackage;stage4.presentation";
            AssetBundleCollectorSettingData.CreateCollector(
                presentationGroup,
                CreateCollector(
                    presentationDirectory,
                    presentationAddressRoot,
                    nameof(PackDirectory),
                    "stage3;ContentPackage;stage4.presentation"));
        }

        private static AssetBundleCollector CreateCollector(
            string collectPath,
            string addressRoot,
            string packRule,
            string tags)
        {
            return new AssetBundleCollector
            {
                CollectPath = collectPath,
                CollectorGUID = AssetDatabase.AssetPathToGUID(collectPath),
                CollectorType = ECollectorType.MainAssetCollector,
                AddressRuleName = nameof(Stage3RelativeAddressRule),
                PackRuleName = packRule,
                FilterRuleName = nameof(CollectAll),
                AssetTags = tags,
                UserData = addressRoot,
            };
        }
    }
}
