using System;
using TGF.Game.Contracts;
using UnityEngine;

namespace TGF.Game.Presentation
{
    /// <summary>
    /// 在 Launcher 完成首帧初始化时输出统一标记，并支持 Player 自动冒烟退出。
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

            if (Application.isEditor || !HasSmokeArgument())
            {
                return;
            }

            Application.Quit(0);
        }

        private static bool HasSmokeArgument()
        {
            return Array.Exists(
                Environment.GetCommandLineArgs(),
                argument => string.Equals(
                    argument,
                    FrameworkSmokeContract.CommandLineSwitch,
                    StringComparison.Ordinal));
        }
    }
}
