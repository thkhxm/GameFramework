using System;
using System.Collections.Generic;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Animation;
using TGF.Game.Presentation.Camera;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.Input;
using TGF.Game.Presentation.UI;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace TGF.Game.Presentation.Runtime
{
    /// <summary>
    /// 表现层唯一显式装配入口；Bootstrap 在 Launcher 创建后传入 IGameContext。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PresentationCompositionRoot : MonoBehaviour, IDisposable
    {
        [SerializeField]
        private Stage4PresentationSettings settings;

        [SerializeField]
        private CinemachineBrain cameraBrain;

        private readonly List<InputActionReference> uiActionReferences =
            new List<InputActionReference>();
        private GameObject createdEventSystem;
        private InputSystemUIInputModule configuredInputModule;
        private bool addedInputModule;
        private UiRoot uiRoot;
        private BuiltInPresentationTweenService tweenService;
        private InputCommandRouter inputRouter;
        private InputRebindingService rebindingService;
        private CinemachineCameraService cameraService;
        private CharacterAnimationService animationService;
        private bool initialized;
        private bool disposed;

        public IUIService UI { get; private set; }

        public IInputCommandSource Input => inputRouter;

        public IInputRebindingService Rebinding => rebindingService;

        public ICameraService Cameras => cameraService;

        public ICharacterAnimationService Animations => animationService;

        public bool IsInitialized => initialized;

        public void Configure(Stage4PresentationSettings presentationSettings, CinemachineBrain brain)
        {
            if (initialized)
            {
                throw new InvalidOperationException("表现层装配完成后不能重新配置。");
            }

            settings = presentationSettings;
            cameraBrain = brain;
        }

        public void Initialize(IGameContext gameContext)
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(PresentationCompositionRoot));
            }

            if (initialized)
            {
                throw new InvalidOperationException("表现层 Composition Root 已初始化。");
            }

            if (gameContext == null)
            {
                throw new ArgumentNullException(nameof(gameContext));
            }

            if (settings == null)
            {
                throw new InvalidOperationException("表现层 Composition Root 缺少 Stage4PresentationSettings。");
            }

            settings.ValidateOrThrow();
            try
            {
                uiRoot = Instantiate(settings.UiRootPrefab, transform, false);
                uiRoot.name = "UIRoot";
                tweenService = new BuiltInPresentationTweenService();
                var transitions = new BuiltInViewTransitionService(tweenService);
                UI = new UiService(uiRoot, new PrefabUiPanelFactory(gameContext.Resources, transitions));
                foreach (UiPanelAssetEntry entry in settings.Panels)
                {
                    UI.Register(entry.CreateRegistration());
                }

                inputRouter = InputCommandRouter.CreateRuntime(settings.InputActions);
                rebindingService = new InputRebindingService(
                    inputRouter.RuntimeActions,
                    new PlayerPrefsInputBindingStore());
                rebindingService.RestoreSavedOverrides();
                ConfigureEventSystem(inputRouter.RuntimeActions);
                inputRouter.Initialize(InputMapMode.Gameplay);

                cameraBrain = ResolveBrain(cameraBrain);
                cameraService = new CinemachineCameraService(cameraBrain);
                foreach (CinemachineRigBinding binding in
                         FindObjectsByType<CinemachineRigBinding>(FindObjectsInactive.Include))
                {
                    binding.Register(cameraService);
                }

                foreach (CameraTargetBinding binding in
                         FindObjectsByType<CameraTargetBinding>(FindObjectsInactive.Include))
                {
                    binding.Register(cameraService);
                }

                foreach (CameraBoundaryBinding binding in
                         FindObjectsByType<CameraBoundaryBinding>(FindObjectsInactive.Include))
                {
                    binding.Register(cameraService);
                }

                animationService = new CharacterAnimationService();
                foreach (CharacterAnimationView view in
                         FindObjectsByType<CharacterAnimationView>(FindObjectsInactive.Include))
                {
                    animationService.Register(view);
                }

                initialized = true;
            }
            catch
            {
                DisposeRuntime();
                throw;
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposeRuntime();
        }

        private void OnDestroy()
        {
            Dispose();
        }

        private void DisposeRuntime()
        {
            initialized = false;
            animationService?.Dispose();
            animationService = null;
            cameraService?.Dispose();
            cameraService = null;
            if (configuredInputModule != null)
            {
                configuredInputModule.actionsAsset = null;
                configuredInputModule.move = null;
                configuredInputModule.submit = null;
                configuredInputModule.cancel = null;
                configuredInputModule.point = null;
                configuredInputModule.leftClick = null;
                configuredInputModule.scrollWheel = null;
                if (addedInputModule && createdEventSystem == null)
                {
                    DestroyOwnedObject(configuredInputModule);
                }
            }

            configuredInputModule = null;
            addedInputModule = false;
            rebindingService?.Dispose();
            rebindingService = null;
            inputRouter?.Dispose();
            inputRouter = null;
            UI?.Dispose();
            UI = null;
            tweenService?.Dispose();
            tweenService = null;

            foreach (InputActionReference reference in uiActionReferences)
            {
                DestroyOwnedObject(reference);
            }

            uiActionReferences.Clear();
            if (createdEventSystem != null)
            {
                DestroyOwnedObject(createdEventSystem);
                createdEventSystem = null;
            }

            if (uiRoot != null)
            {
                DestroyOwnedObject(uiRoot.gameObject);
                uiRoot = null;
            }
        }

        private void ConfigureEventSystem(InputActionAsset runtimeActions)
        {
            EventSystem eventSystem = FindAnyObjectByType<EventSystem>(FindObjectsInactive.Include);
            InputSystemUIInputModule module;
            if (eventSystem == null)
            {
                createdEventSystem = new GameObject(
                    "EventSystem",
                    typeof(EventSystem),
                    typeof(InputSystemUIInputModule));
                createdEventSystem.transform.SetParent(transform, false);
                module = createdEventSystem.GetComponent<InputSystemUIInputModule>();
            }
            else
            {
                module = eventSystem.GetComponent<InputSystemUIInputModule>();
                if (module == null)
                {
                    module = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
                    addedInputModule = true;
                }
            }

            configuredInputModule = module;
            module.actionsAsset = runtimeActions;
            module.move = CreateReference(runtimeActions, "UI/Navigate");
            module.submit = CreateReference(runtimeActions, "UI/Submit");
            module.cancel = CreateReference(runtimeActions, "UI/Cancel");
            module.point = CreateReference(runtimeActions, "UI/Point");
            module.leftClick = CreateReference(runtimeActions, "UI/Click");
            module.scrollWheel = CreateReference(runtimeActions, "UI/ScrollWheel");
        }

        private InputActionReference CreateReference(InputActionAsset runtimeActions, string path)
        {
            InputAction action = runtimeActions.FindAction(path, false)
                ?? throw new InvalidOperationException($"UI 输入 Action 缺失：{path}。");
            InputActionReference reference = InputActionReference.Create(action);
            uiActionReferences.Add(reference);
            return reference;
        }

        private static CinemachineBrain ResolveBrain(CinemachineBrain configured)
        {
            if (configured != null)
            {
                return configured;
            }

            UnityEngine.Camera main = UnityEngine.Camera.main;
            if (main == null)
            {
                throw new InvalidOperationException("Launcher 场景缺少 Main Camera，无法创建 CinemachineBrain。");
            }

            CinemachineBrain brain = main.GetComponent<CinemachineBrain>();
            return brain != null ? brain : main.gameObject.AddComponent<CinemachineBrain>();
        }

        private static void DestroyOwnedObject(UnityEngine.Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(target);
            }
            else
            {
                DestroyImmediate(target);
            }
        }
    }
}
