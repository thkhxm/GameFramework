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
        public bool IsReady { get; private set; }

        private void Awake()
        {
            IsReady = true;
        }
    }
}
