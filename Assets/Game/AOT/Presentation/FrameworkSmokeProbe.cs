using TGF.Game.Contracts;
using UnityEngine;

namespace TGF.Game.Presentation
{
    /// <summary>
    /// 在 Launcher 完成首帧初始化时输出统一标记；最终退出由 Bootstrap 完整就绪门禁负责。
    /// </summary>
    [DefaultExecutionOrder(-8000)]
    [DisallowMultipleComponent]
    public sealed class FrameworkSmokeProbe : MonoBehaviour
    {
        public bool HasEmittedReadyMarker { get; private set; }

        private void Start()
        {
            Debug.Log(FrameworkSmokeContract.ReadyLogMarker);
            HasEmittedReadyMarker = true;
        }
    }
}
