using System;
using TMPro;
using TGF.Game.Presentation.Animation;
using TGF.Game.Presentation.Camera;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.U2D.Animation;
using UnityEngine.UI;

namespace TGF.Game.Editor.Stage4
{
    public static class Stage4AssetGenerator
    {
        public const string InputAssetPath =
            "Assets/Game/Content/UI/Stage4/FrameworkInput.inputactions";
        public const string UiRootPrefabPath =
            "Assets/Game/Content/UI/Stage4/Stage4UiRoot.prefab";
        public const string DemoPanelPrefabPath =
            "Assets/Game/Content/UI/Stage4/Stage4DemoPanel.prefab";
        public const string SettingsPath =
            "Assets/Game/Settings/Stage4/Stage4PresentationSettings.asset";
        public const string LauncherScenePath = "Assets/Game/Scenes/Launcher.unity";

        [MenuItem("TGF/阶段4/生成表现层资产")]
        public static void Generate()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputAssetPath);
            if (inputAsset == null)
            {
                throw new InvalidOperationException($"无法导入输入资产：{InputAssetPath}。");
            }

            UiRoot uiRootPrefab = CreateUiRootPrefab();
            CreateDemoPanelPrefab();
            Stage4PresentationSettings settings = CreateSettings(inputAsset, uiRootPrefab);
            ConfigureLauncherScene(settings);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[FRAMEWORK_STAGE4_ASSETS_READY] 阶段4表现层资产生成完成。");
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
                return existing.GetComponent<UiRoot>()
                    ?? throw new InvalidOperationException($"UI 根预制体缺少 UiRoot：{UiRootPrefabPath}。");
            }

            var rootObject = new GameObject("Stage4UiRoot", typeof(RectTransform), typeof(UiRoot));
            try
            {
                RectTransform rect = rootObject.GetComponent<RectTransform>();
                Stretch(rect);
                UiRoot uiRoot = rootObject.GetComponent<UiRoot>();
                uiRoot.EnsureHierarchy();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(rootObject, UiRootPrefabPath);
                return saved.GetComponent<UiRoot>();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootObject);
            }
        }

        private static void CreateDemoPanelPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(DemoPanelPrefabPath) != null)
            {
                return;
            }

            var panel = new GameObject(
                "Stage4DemoPanel",
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(Image),
                typeof(ReusableListPanelView));
            try
            {
                RectTransform panelRect = panel.GetComponent<RectTransform>();
                panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
                panelRect.sizeDelta = new Vector2(840f, 560f);
                panel.GetComponent<Image>().color = new Color(0.055f, 0.075f, 0.12f, 0.98f);

                TMP_Text title = CreateText(panelRect, "Title", "阶段 4 · 配置与表现层", 38f);
                RectTransform titleRect = (RectTransform)title.transform;
                titleRect.anchorMin = new Vector2(0f, 1f);
                titleRect.anchorMax = new Vector2(1f, 1f);
                titleRect.pivot = new Vector2(0.5f, 1f);
                titleRect.anchoredPosition = new Vector2(0f, -24f);
                titleRect.sizeDelta = new Vector2(-48f, 64f);

                RectTransform viewport = CreateRect(panelRect, "Viewport");
                viewport.anchorMin = new Vector2(0f, 0f);
                viewport.anchorMax = new Vector2(1f, 1f);
                viewport.offsetMin = new Vector2(32f, 32f);
                viewport.offsetMax = new Vector2(-32f, -104f);
                Image viewportImage = viewport.gameObject.AddComponent<Image>();
                viewportImage.color = new Color(1f, 1f, 1f, 0.035f);
                viewport.gameObject.AddComponent<Mask>().showMaskGraphic = true;

                RectTransform content = CreateRect(viewport, "Content");
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0.5f, 1f);
                content.anchoredPosition = Vector2.zero;
                content.sizeDelta = Vector2.zero;

                ScrollRect scrollRect = panel.AddComponent<ScrollRect>();
                scrollRect.viewport = viewport;
                scrollRect.content = content;
                scrollRect.horizontal = false;
                scrollRect.vertical = true;
                scrollRect.movementType = ScrollRect.MovementType.Clamped;

                RectTransform templateRect = CreateRect(content, "ItemTemplate");
                templateRect.anchorMin = new Vector2(0f, 1f);
                templateRect.anchorMax = new Vector2(1f, 1f);
                templateRect.pivot = new Vector2(0.5f, 1f);
                templateRect.sizeDelta = new Vector2(0f, 72f);
                Image itemBackground = templateRect.gameObject.AddComponent<Image>();
                itemBackground.color = new Color(1f, 1f, 1f, 0.055f);
                TMP_Text primary = CreateText(templateRect, "Primary", "道具", 25f);
                RectTransform primaryRect = (RectTransform)primary.transform;
                primaryRect.anchorMin = new Vector2(0f, 0f);
                primaryRect.anchorMax = new Vector2(0.55f, 1f);
                primaryRect.offsetMin = new Vector2(18f, 0f);
                primaryRect.offsetMax = new Vector2(-8f, 0f);
                TMP_Text secondary = CreateText(templateRect, "Secondary", "配置详情", 19f);
                RectTransform secondaryRect = (RectTransform)secondary.transform;
                secondaryRect.anchorMin = new Vector2(0.55f, 0f);
                secondaryRect.anchorMax = new Vector2(1f, 1f);
                secondaryRect.offsetMin = new Vector2(8f, 0f);
                secondaryRect.offsetMax = new Vector2(-18f, 0f);
                secondary.alignment = TextAlignmentOptions.MidlineRight;

                ReusableListItemView itemView = templateRect.gameObject.AddComponent<ReusableListItemView>();
                itemView.Configure(primary, secondary);
                ReusableListView list = panel.AddComponent<ReusableListView>();
                list.Configure(scrollRect, content, itemView, 72f, 2);
                panel.GetComponent<ReusableListPanelView>().Configure(list);
                templateRect.gameObject.SetActive(false);

                PrefabUtility.SaveAsPrefabAsset(panel, DemoPanelPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panel);
            }
        }

        private static Stage4PresentationSettings CreateSettings(
            InputActionAsset inputAsset,
            UiRoot uiRootPrefab)
        {
            Stage4PresentationSettings settings =
                AssetDatabase.LoadAssetAtPath<Stage4PresentationSettings>(SettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<Stage4PresentationSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }

            var demoEntry = new UiPanelAssetEntry();
            demoEntry.Configure(
                "ui.stage4.demo",
                DemoPanelPrefabPath,
                UiLayer.Popup,
                UiCachePolicy.RetainInstance,
                true,
                true,
                true);
            settings.Configure(inputAsset, uiRootPrefab, new[] { demoEntry });
            EditorUtility.SetDirty(settings);
            return settings;
        }

        private static void ConfigureLauncherScene(Stage4PresentationSettings settings)
        {
            Scene scene = EditorSceneManager.OpenScene(LauncherScenePath, OpenSceneMode.Single);
            GameObject launcherRoot = GameObject.Find("LauncherRoot")
                ?? throw new InvalidOperationException("Launcher 场景缺少 LauncherRoot。");
            PresentationCompositionRoot composition =
                launcherRoot.GetComponent<PresentationCompositionRoot>()
                ?? launcherRoot.AddComponent<PresentationCompositionRoot>();

            UnityEngine.Camera mainCamera = UnityEngine.Camera.main
                ?? UnityEngine.Object.FindAnyObjectByType<UnityEngine.Camera>();
            if (mainCamera == null)
            {
                throw new InvalidOperationException("Launcher 场景缺少 Camera。");
            }

            CinemachineBrain brain = mainCamera.GetComponent<CinemachineBrain>()
                ?? mainCamera.gameObject.AddComponent<CinemachineBrain>();

            var serializedComposition = new SerializedObject(composition);
            SerializedProperty settingsProperty = serializedComposition.FindProperty("settings")
                ?? throw new InvalidOperationException("PresentationCompositionRoot 缺少 settings 序列化字段。");
            SerializedProperty brainProperty = serializedComposition.FindProperty("cameraBrain")
                ?? throw new InvalidOperationException("PresentationCompositionRoot 缺少 cameraBrain 序列化字段。");
            if (settingsProperty.objectReferenceValue != settings ||
                brainProperty.objectReferenceValue != brain)
            {
                settingsProperty.objectReferenceValue = settings;
                brainProperty.objectReferenceValue = brain;
                serializedComposition.ApplyModifiedPropertiesWithoutUndo();
            }

            Transform bindings = launcherRoot.transform.Find("Stage4Bindings");
            if (bindings != null)
            {
                if (scene.isDirty)
                {
                    EditorSceneManager.SaveScene(scene);
                }

                return;
            }

            var bindingsObject = new GameObject("Stage4Bindings");
            bindingsObject.transform.SetParent(launcherRoot.transform, false);

            var targetObject = new GameObject("CameraTarget", typeof(CameraTargetBinding));
            targetObject.transform.SetParent(bindingsObject.transform, false);
            targetObject.GetComponent<CameraTargetBinding>().Configure("launcher.focus");

            var boundaryObject = new GameObject(
                "CameraBoundary",
                typeof(BoxCollider2D),
                typeof(CameraBoundaryBinding));
            boundaryObject.transform.SetParent(bindingsObject.transform, false);
            boundaryObject.GetComponent<BoxCollider2D>().size = new Vector2(80f, 45f);
            boundaryObject.GetComponent<CameraBoundaryBinding>().Configure("launcher.bounds");

            var rigObject = new GameObject(
                "CameraRig",
                typeof(CinemachineCamera),
                typeof(CinemachinePositionComposer),
                typeof(CinemachineImpulseSource),
                typeof(CinemachineImpulseListener),
                typeof(CinemachineConfiner2D),
                typeof(CinemachineRigBinding));
            rigObject.transform.SetParent(bindingsObject.transform, false);
            CinemachineCamera camera = rigObject.GetComponent<CinemachineCamera>();
            camera.Follow = targetObject.transform;
            LensSettings lens = camera.Lens;
            lens.ModeOverride = LensSettings.OverrideModes.Orthographic;
            lens.OrthographicSize = 5f;
            camera.Lens = lens;
            CinemachineConfiner2D confiner = rigObject.GetComponent<CinemachineConfiner2D>();
            confiner.BoundingShape2D = boundaryObject.GetComponent<Collider2D>();
            rigObject.GetComponent<CinemachineRigBinding>().Configure(
                "launcher.main",
                camera,
                rigObject.GetComponent<CinemachineImpulseSource>(),
                confiner);

            var animationSample = new GameObject(
                "AnimationLifecycleSample",
                typeof(Animator),
                typeof(SpriteRenderer),
                typeof(SpriteSkin),
                typeof(CharacterAnimationView));
            animationSample.transform.SetParent(bindingsObject.transform, false);
            animationSample.GetComponent<CharacterAnimationView>().Configure(
                "launcher.animation-sample",
                animationSample.GetComponent<Animator>(),
                new[] { animationSample.GetComponent<SpriteSkin>() });
            animationSample.SetActive(false);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static RectTransform CreateRect(Transform parent, string name)
        {
            var child = new GameObject(name, typeof(RectTransform));
            RectTransform rect = child.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        private static TMP_Text CreateText(Transform parent, string name, string text, float size)
        {
            RectTransform rect = CreateRect(parent, name);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            return label;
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
