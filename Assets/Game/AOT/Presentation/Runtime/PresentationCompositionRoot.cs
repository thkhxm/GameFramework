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

        [SerializeField]
        private CinemachineRigBinding[] cameraRigBindings = Array.Empty<CinemachineRigBinding>();

        [SerializeField]
        private CameraTargetBinding[] cameraTargetBindings = Array.Empty<CameraTargetBinding>();

        [SerializeField]
        private CameraBoundaryBinding[] cameraBoundaryBindings = Array.Empty<CameraBoundaryBinding>();

        [SerializeField]
        private CharacterAnimationView[] animationViews = Array.Empty<CharacterAnimationView>();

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

        /// <summary>
        /// 只向热更新入口提供稳定表现门面；热更新不得取得具体服务或 Unity 对象。
        /// </summary>
        public IHotUpdatePresentationFacade HotUpdateFacade { get; private set; }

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

        /// <summary>
        /// 场景生成器显式写入所有表现绑定，运行时不得扫描场景对象补齐依赖。
        /// </summary>
        public void ConfigureBindings(
            CinemachineRigBinding[] rigs,
            CameraTargetBinding[] targets,
            CameraBoundaryBinding[] boundaries,
            CharacterAnimationView[] animations)
        {
            if (initialized)
            {
                throw new InvalidOperationException("表现层装配完成后不能重新配置场景绑定。");
            }

            cameraRigBindings = CopyAndValidate(rigs, nameof(rigs));
            cameraTargetBindings = CopyAndValidate(targets, nameof(targets));
            cameraBoundaryBindings = CopyAndValidate(boundaries, nameof(boundaries));
            animationViews = CopyAndValidate(animations, nameof(animations));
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
            EnsureBindingsConfigured();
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

                cameraBrain = RequireBrain(cameraBrain);
                cameraService = new CinemachineCameraService(cameraBrain);
                foreach (CinemachineRigBinding binding in cameraRigBindings)
                {
                    binding.Register(cameraService);
                }

                foreach (CameraTargetBinding binding in cameraTargetBindings)
                {
                    binding.Register(cameraService);
                }

                foreach (CameraBoundaryBinding binding in cameraBoundaryBindings)
                {
                    binding.Register(cameraService);
                }

                animationService = new CharacterAnimationService();
                foreach (CharacterAnimationView view in animationViews)
                {
                    animationService.Register(view);
                }

                if (!UI.IsRegistered(new UiPanelId("ui.stage4.demo")))
                {
                    throw new InvalidOperationException("表现层未注册阶段4演示面板。");
                }

                HotUpdateFacade = new PresentationHotUpdateFacade(
                    UI,
                    inputRouter,
                    cameraService,
                    animationService);
                if (!HotUpdateFacade.IsReady)
                {
                    throw new InvalidOperationException("表现层热更新门面未达到可用状态。");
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
            HotUpdateFacade?.Dispose();
            HotUpdateFacade = null;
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
            createdEventSystem = new GameObject(
                "Stage4EventSystem",
                typeof(EventSystem),
                typeof(InputSystemUIInputModule));
            createdEventSystem.transform.SetParent(transform, false);
            InputSystemUIInputModule module =
                createdEventSystem.GetComponent<InputSystemUIInputModule>();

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

        private static CinemachineBrain RequireBrain(CinemachineBrain configured)
        {
            if (configured == null)
            {
                throw new InvalidOperationException(
                    "Launcher 场景未显式配置 CinemachineBrain，无法初始化表现层。");
            }

            return configured;
        }

        private static T[] CopyAndValidate<T>(T[] source, string parameterName)
            where T : UnityEngine.Object
        {
            if (source == null || source.Length == 0)
            {
                throw new ArgumentException("表现层绑定集合不能为空。", parameterName);
            }

            var copy = (T[])source.Clone();
            for (var index = 0; index < copy.Length; index++)
            {
                if (copy[index] == null)
                {
                    throw new ArgumentException("表现层绑定集合不能包含空项。", parameterName);
                }
            }

            return copy;
        }

        private void EnsureBindingsConfigured()
        {
            if (cameraBrain == null)
            {
                throw new InvalidOperationException("表现层缺少显式 CinemachineBrain 绑定。");
            }

            ValidateBindings(cameraRigBindings, nameof(cameraRigBindings));
            ValidateBindings(cameraTargetBindings, nameof(cameraTargetBindings));
            ValidateBindings(cameraBoundaryBindings, nameof(cameraBoundaryBindings));
            ValidateBindings(animationViews, nameof(animationViews));
        }

        private static void ValidateBindings<T>(T[] bindings, string fieldName)
            where T : UnityEngine.Object
        {
            if (bindings == null || bindings.Length == 0)
            {
                throw new InvalidOperationException($"表现层缺少显式 {fieldName} 绑定。");
            }

            for (var index = 0; index < bindings.Length; index++)
            {
                if (bindings[index] == null)
                {
                    throw new InvalidOperationException($"表现层 {fieldName} 包含空绑定。");
                }
            }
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
