using System;
using System.IO;
using System.Linq;
using HybridCLR.Editor.Settings;
using TGF.Game.Bootstrap;
using TGF.Game.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TGF.Game.Editor
{
    /// <summary>
    /// 以幂等方式应用阶段一项目设置，并生成永久启动场景链路。
    /// </summary>
    public static class Stage1ProjectGenerator
    {
        private const string RootNamespace = "TGF.Game";
        private const string ApplicationIdentifier = "com.tgf.framework";
        private const string UniversalPipelinePath = "Assets/Settings/UniversalRP.asset";
        private const string Renderer2DPath = "Assets/Settings/Renderer2D.asset";
        private const string TmpSettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

        private static readonly string[] HotUpdateAssemblyDefinitionPaths =
        {
            "Assets/Game/HotUpdate/Entry/TGF.Game.HotUpdate.Entry.asmdef",
            "Assets/Game/HotUpdate/Gameplay/TGF.Game.HotUpdate.Gameplay.asmdef",
            "Assets/Game/HotUpdate/Activities/TGF.Game.HotUpdate.Activities.asmdef",
            "Assets/Game/HotUpdate/UI/TGF.Game.HotUpdate.UI.asmdef",
            "Assets/Game/HotUpdate/NetworkHandlers/TGF.Game.HotUpdate.NetworkHandlers.asmdef",
            "Assets/Game/HotUpdate/ConfigGenerated/TGF.Game.HotUpdate.ConfigGenerated.asmdef",
        };

        /// <summary>
        /// 从编辑器菜单执行阶段一项目生成。
        /// </summary>
        [MenuItem("TGF/Game Framework/阶段 1/生成项目骨架与场景")]
        public static void GenerateFromMenu()
        {
            Generate();
        }

        /// <summary>
        /// 提供给 Unity 批处理模式的确定性生成入口。
        /// </summary>
        public static void GenerateForCommandLine()
        {
            Generate();
        }

        /// <summary>
        /// 应用项目设置、生成场景并重新打开验证序列化结果。
        /// </summary>
        public static void Generate()
        {
            EnsureOpenScenesCanBeReplaced();
            ApplyProjectSettings();
            ConfigureHybridClrHotUpdateAssemblies();
            EnsureTmpEssentialResources();
            CreateBootstrapScene();
            CreateLauncherScene();
            ConfigureBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ValidateGeneratedScenes();
            EditorSceneManager.OpenScene(BootstrapSceneCatalog.BootstrapScenePath, OpenSceneMode.Single);
            Debug.Log("[FRAMEWORK_STAGE1_READY] 项目设置、Bootstrap 与 Launcher 场景已生成并完成重开校验。");
        }

        private static void EnsureOpenScenesCanBeReplaced()
        {
            var dirtyScenes = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.isDirty)
                .Select(scene => string.IsNullOrWhiteSpace(scene.path) ? scene.name : scene.path)
                .ToArray();

            if (dirtyScenes.Length == 0)
            {
                return;
            }

            if (Application.isBatchMode)
            {
                throw new InvalidOperationException(
                    $"批处理生成前存在未保存场景：{string.Join("，", dirtyScenes)}。");
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                throw new OperationCanceledException("用户取消保存场景，阶段一生成未执行。");
            }
        }

        private static void ApplyProjectSettings()
        {
            EditorSettings.serializationMode = SerializationMode.ForceText;
            VersionControlSettings.mode = "Visible Meta Files";
            EditorSettings.projectGenerationRootNamespace = RootNamespace;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.None;
            EditorSettings.enterPlayModeOptionsEnabled = true;

            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.gcIncremental = true;

            ConfigureTarget(NamedBuildTarget.Standalone);
            ConfigureTarget(NamedBuildTarget.Android);
            ConfigureTarget(NamedBuildTarget.iOS);
            ConfigureTarget(NamedBuildTarget.WebGL);

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, ApplicationIdentifier);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, ApplicationIdentifier);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, ApplicationIdentifier);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

            ConfigureActiveInputHandling();
            ConfigureUniversal2DPipeline();
        }

        private static void ConfigureTarget(NamedBuildTarget buildTarget)
        {
            PlayerSettings.SetScriptingBackend(buildTarget, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(buildTarget, ManagedStrippingLevel.Medium);
            PlayerSettings.SetApiCompatibilityLevel(buildTarget, ApiCompatibilityLevel.NET_Unity_4_8);
        }

        private static void ConfigureActiveInputHandling()
        {
            var settingsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (settingsAssets.Length == 0)
            {
                throw new InvalidOperationException("无法读取 ProjectSettings.asset 以配置输入后端。");
            }

            var serializedSettings = new SerializedObject(settingsAssets[0]);
            var activeInputHandler = serializedSettings.FindProperty("activeInputHandler");
            if (activeInputHandler == null)
            {
                throw new InvalidOperationException("ProjectSettings.asset 缺少 activeInputHandler 属性。");
            }

            activeInputHandler.intValue = 1;
            serializedSettings.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureUniversal2DPipeline()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UniversalPipelinePath);
            var renderer = AssetDatabase.LoadAssetAtPath<Renderer2DData>(Renderer2DPath);
            if (pipeline == null || renderer == null)
            {
                throw new InvalidOperationException(
                    $"URP 2D 基线缺失，要求存在 {UniversalPipelinePath} 与 {Renderer2DPath}。");
            }

            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
        }

        private static void ConfigureHybridClrHotUpdateAssemblies()
        {
            var definitions = HotUpdateAssemblyDefinitionPaths
                .Select(AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>)
                .ToArray();
            var missingPaths = HotUpdateAssemblyDefinitionPaths
                .Where((path, index) => definitions[index] == null)
                .ToArray();
            if (missingPaths.Length > 0)
            {
                throw new InvalidOperationException(
                    $"HybridCLR 热更新程序集定义缺失：{string.Join("，", missingPaths)}。");
            }

            var settings = HybridCLRSettings.Instance;
            settings.enable = true;
            settings.hotUpdateAssemblyDefinitions = definitions;
            settings.hotUpdateAssemblies = Array.Empty<string>();
            HybridCLRSettings.Save();
        }

        private static void EnsureTmpEssentialResources()
        {
            if (AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath) != null)
            {
                return;
            }

            var packageInfo = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMP_Text).Assembly);
            if (packageInfo == null)
            {
                throw new InvalidOperationException("无法定位 TextMeshPro 所属 UPM 包。");
            }

            var packagePath = Path.Combine(
                packageInfo.resolvedPath,
                "Package Resources",
                "TMP Essential Resources.unitypackage");
            if (!File.Exists(packagePath))
            {
                throw new FileNotFoundException("TextMeshPro Essential Resources 安装包不存在。", packagePath);
            }

            AssetDatabase.ImportPackage(packagePath, false);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath) == null)
            {
                throw new InvalidOperationException("TextMeshPro Essential Resources 导入后仍缺少 TMP Settings。");
            }
        }

        private static void CreateBootstrapScene()
        {
            EnsureSceneDirectory();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject(BootstrapSceneCatalog.BootstrapRootName);
            root.AddComponent<BootstrapSceneRoot>();

            if (!EditorSceneManager.SaveScene(scene, BootstrapSceneCatalog.BootstrapScenePath))
            {
                throw new InvalidOperationException($"保存场景失败：{BootstrapSceneCatalog.BootstrapScenePath}。");
            }
        }

        private static void CreateLauncherScene()
        {
            EnsureSceneDirectory();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var launcherRoot = new GameObject(BootstrapSceneCatalog.LauncherRootName);
            launcherRoot.AddComponent<LauncherSceneRoot>();
            launcherRoot.AddComponent<FrameworkSmokeProbe>();

            var cameraObject = new GameObject(BootstrapSceneCatalog.MainCameraName);
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(0f, 0f, -10f);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.015f, 0.02f, 0.035f, 1f);
            cameraObject.AddComponent<AudioListener>();

            if (!EditorSceneManager.SaveScene(scene, BootstrapSceneCatalog.LauncherScenePath))
            {
                throw new InvalidOperationException($"保存场景失败：{BootstrapSceneCatalog.LauncherScenePath}。");
            }
        }

        private static void EnsureSceneDirectory()
        {
            var directory = Path.GetDirectoryName(BootstrapSceneCatalog.BootstrapScenePath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("Bootstrap 场景路径缺少父目录。");
            }

            Directory.CreateDirectory(directory);
        }

        private static void ConfigureBuildSettings()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(BootstrapSceneCatalog.BootstrapScenePath, true),
                new EditorBuildSettingsScene(BootstrapSceneCatalog.LauncherScenePath, true),
            };
        }

        private static void ValidateGeneratedScenes()
        {
            var bootstrapScene = EditorSceneManager.OpenScene(
                BootstrapSceneCatalog.BootstrapScenePath,
                OpenSceneMode.Single);
            ValidateBootstrapScene(bootstrapScene);

            var launcherScene = EditorSceneManager.OpenScene(
                BootstrapSceneCatalog.LauncherScenePath,
                OpenSceneMode.Single);
            ValidateLauncherScene(launcherScene);
        }

        private static void ValidateBootstrapScene(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            if (roots.Length != 1 || !string.Equals(
                    roots[0].name,
                    BootstrapSceneCatalog.BootstrapRootName,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Bootstrap 场景必须且只能包含 BootstrapRoot 根对象。");
            }

            if (roots[0].GetComponent<BootstrapSceneRoot>() == null)
            {
                throw new InvalidOperationException("BootstrapRoot 缺少 BootstrapSceneRoot 组件。");
            }
        }

        private static void ValidateLauncherScene(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            if (roots.Length != 2)
            {
                throw new InvalidOperationException("Launcher 场景必须且只能包含 LauncherRoot 与 Main Camera。");
            }

            var launcherRoot = roots.SingleOrDefault(root => string.Equals(
                root.name,
                BootstrapSceneCatalog.LauncherRootName,
                StringComparison.Ordinal));
            var cameraRoot = roots.SingleOrDefault(root => string.Equals(
                root.name,
                BootstrapSceneCatalog.MainCameraName,
                StringComparison.Ordinal));
            var camera = cameraRoot == null ? null : cameraRoot.GetComponent<Camera>();

            if (launcherRoot == null || launcherRoot.GetComponent<LauncherSceneRoot>() == null)
            {
                throw new InvalidOperationException("LauncherRoot 缺少 LauncherSceneRoot 组件。");
            }

            if (launcherRoot.GetComponent<FrameworkSmokeProbe>() == null)
            {
                throw new InvalidOperationException("LauncherRoot 缺少 FrameworkSmokeProbe 组件。");
            }

            if (camera == null || !camera.orthographic || !cameraRoot.CompareTag("MainCamera"))
            {
                throw new InvalidOperationException("Main Camera 必须是带 MainCamera 标签的正交摄像机。");
            }
        }
    }
}
