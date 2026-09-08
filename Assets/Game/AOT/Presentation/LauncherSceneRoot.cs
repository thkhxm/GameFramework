using System;
using TGF.Game.Contracts;
using TGF.Game.Presentation.Runtime;
using UnityEngine;

namespace TGF.Game.Presentation
{
    /// <summary>
    /// 标识 Launcher 场景已经完成基础表现层创建。
    /// </summary>
    [DefaultExecutionOrder(-9000)]
    [DisallowMultipleComponent]
    public sealed class LauncherSceneRoot : MonoBehaviour
    {
        [SerializeField]
        private PresentationCompositionRoot presentationCompositionRoot;

        public bool IsReady { get; private set; }

        public PresentationCompositionRoot Presentation => presentationCompositionRoot;

        /// <summary>
        /// Launcher 场景显式向驻留 Bootstrap 根登记自身，避免跨场景对象查找。
        /// </summary>
        public static event Action<LauncherSceneRoot> Ready;

        public void Configure(PresentationCompositionRoot compositionRoot)
        {
            if (IsReady)
            {
                throw new InvalidOperationException("Launcher 场景就绪后不能重新配置表现层根。");
            }

            presentationCompositionRoot = compositionRoot
                ?? throw new ArgumentNullException(nameof(compositionRoot));
        }

        private void Awake()
        {
            IsReady = presentationCompositionRoot != null;
            if (IsReady)
            {
                Debug.Log(FrameworkSmokeContract.ReadyLogMarker);
            }

            Ready?.Invoke(this);
        }
    }
}
