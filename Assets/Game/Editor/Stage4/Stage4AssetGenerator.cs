using System;
using System.Linq;
using TGF.Game.Editor.Stage3;
using TGF.Game.Presentation;
using TGF.Game.Presentation.Animation;
using TGF.Game.Presentation.Camera;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace TGF.Game.Editor.Stage4
{
    /// <summary>
    /// 生成与具体业务无关的表现层基础资产，并清理旧阶段演示对象。
    /// </summary>
    public static class Stage4AssetGenerator
    {
        public const string InputAssetPath =
            "Assets/Game/Content/UI/Presentation/FrameworkInput.inputactions";
        public const string UiRootPrefabPath =
            "Assets/Game/Content/UI/Presentation/PresentationUiRoot.prefab";
        public const string SettingsPath =
            "Assets/Game/Settings/Presentation/PresentationSettings.asset";
        public const string AudioMixerPath =
            "Assets/Game/Content/ContentPackage/Audio/FrameworkAudioMixer.mixer";
        public const string LauncherScenePath = "Assets/Game/Scenes/Launcher.unity";

        private const string LegacyDemoPanelId = "ui.stage4.demo";
        private const string LegacyBindingsName = "Stage4Bindings";

        public static void Generate()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                InputAssetPath)
                ?? throw new InvalidOperationException($"无法导入输入资产：{InputAssetPath}。");

            Stage4AudioMixerAssetUtility.EnsureConfigured(AudioMixerPath);
            UiRoot uiRootPrefab = CreateUiRootPrefab();
            PresentationSettings settings = CreateSettings(inputAsset, uiRootPrefab);
            ConfigureLauncherScene(settings);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Stage3ResourceIdGenerator.Generate();
            Debug.Log("[FRAMEWORK_PRESENTATION_ASSETS_READY] 表现层基础资产已生成，旧阶段演示对象已清理。");
        }

        public static void GenerateForCli()
        {
            Generate();
            Stage4StaticValidator.ValidateForCli();
        }

        private static UiRoot CreateUiRootPrefab()
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(UiRootPrefabPath);
            if (existing != null)
            {
                existing.name = "PresentationUiRoot";
                EditorUtility.SetDirty(existing);
                return existing.GetComponent<UiRoot>()
                    ?? throw new InvalidOperationException(
                        $"UI 根预制体缺少 UiRoot：{UiRootPrefabPath}。");
            }

            var rootObject = new GameObject(
                "PresentationUiRoot",
                typeof(RectTransform),
                typeof(UiRoot));
            try
            {
                RectTransform rect = rootObject.GetComponent<RectTransform>();
                Stretch(rect);
                UiRoot uiRoot = rootObject.GetComponent<UiRoot>();
                uiRoot.EnsureHierarchy();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(
                    rootObject,
                    UiRootPrefabPath);
                return saved.GetComponent<UiRoot>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        private static PresentationSettings CreateSettings(
            InputActionAsset inputAsset,
            UiRoot uiRootPrefab)
        {
            PresentationSettings settings =
                AssetDatabase.LoadAssetAtPath<PresentationSettings>(SettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PresentationSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }

            UiPanelAssetEntry[] retainedBusinessPanels = settings.Panels
                .Where(entry => entry != null)
                .Where(entry => !string.Equals(
                    entry.CreateRegistration().Id.Value,
                    LegacyDemoPanelId,
                    StringComparison.Ordinal))
                .ToArray();
            settings.Configure(inputAsset, uiRootPrefab, retainedBusinessPanels);
            EditorUtility.SetDirty(settings);
            return settings;
        }

        private static void ConfigureLauncherScene(PresentationSettings settings)
        {
            Scene scene = EditorSceneManager.OpenScene(LauncherScenePath, OpenSceneMode.Single);
            GameObject launcherRoot = GameObject.Find("LauncherRoot")
                ?? throw new InvalidOperationException("Launcher 场景缺少 LauncherRoot。");
            PresentationCompositionRoot composition =
                launcherRoot.GetComponent<PresentationCompositionRoot>()
                ?? launcherRoot.AddComponent<PresentationCompositionRoot>();
            LauncherSceneRoot launcherSceneRoot =
                launcherRoot.GetComponent<LauncherSceneRoot>()
                ?? throw new InvalidOperationException("Launcher 场景缺少 LauncherSceneRoot。");

            UnityEngine.Camera mainCamera = UnityEngine.Camera.main
                ?? UnityEngine.Object.FindAnyObjectByType<UnityEngine.Camera>();
            if (mainCamera == null)
            {
                throw new InvalidOperationException("Launcher 场景缺少 Camera。");
            }

            CinemachineBrain brain = mainCamera.GetComponent<CinemachineBrain>()
                ?? mainCamera.gameObject.AddComponent<CinemachineBrain>();
            composition.Configure(settings, brain);
            composition.ConfigureBindings(
                Array.Empty<CinemachineRigBinding>(),
                Array.Empty<CameraTargetBinding>(),
                Array.Empty<CameraBoundaryBinding>(),
                Array.Empty<CharacterAnimationView>());
            launcherSceneRoot.Configure(composition);

            Transform legacyBindings = launcherRoot.transform.Find(LegacyBindingsName);
            if (legacyBindings != null)
            {
                UnityEngine.Object.DestroyImmediate(legacyBindings.gameObject);
            }

            FrameworkSmokeProbe smokeProbe = launcherRoot.GetComponent<FrameworkSmokeProbe>();
            if (smokeProbe != null)
            {
                UnityEngine.Object.DestroyImmediate(smokeProbe);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, LauncherScenePath))
            {
                throw new InvalidOperationException("Launcher 场景保存失败。");
            }
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }
    }
}
