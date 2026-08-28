using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TGF.Game.Foundation
{
    /// <summary>
    /// 统一承接框架内部的 Player 退出请求，使组合根能够在 Unity 销毁场景对象前完成有序关闭。
    /// </summary>
    public static class FrameworkApplicationLifetime
    {
        private static readonly object SyncRoot = new object();
        private static Func<int, bool> quitHandler;

        /// <summary>
        /// 指示当前是否已有唯一的框架退出处理器，用于生命周期泄漏诊断。
        /// </summary>
        public static bool HasRegisteredQuitHandler
        {
            get
            {
                lock (SyncRoot)
                {
                    return quitHandler != null;
                }
            }
        }

        /// <summary>
        /// 注册退出拦截器。返回 true 表示退出请求已被接管，调用方不得直接结束 Player。
        /// </summary>
        public static void RegisterQuitHandler(Func<int, bool> handler)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            lock (SyncRoot)
            {
                if (quitHandler == null)
                {
                    quitHandler = handler;
                    return;
                }

                if (!quitHandler.Equals(handler))
                {
                    throw new InvalidOperationException(
                        "框架退出边界已经注册了另一个处理器，拒绝覆盖或形成多播链。");
                }
            }
        }

        public static void UnregisterQuitHandler(Func<int, bool> handler)
        {
            if (handler == null)
            {
                return;
            }

            lock (SyncRoot)
            {
                if (quitHandler != null && quitHandler.Equals(handler))
                {
                    quitHandler = null;
                }
            }
        }

        /// <summary>
        /// 请求以指定退出码结束 Player；没有运行时接管时退回 Unity 原生退出。
        /// </summary>
        public static void RequestQuit(int exitCode)
        {
            if (!PlayerLoopHelper.IsMainThread)
            {
                UniTask.Post(() => RequestQuit(exitCode));
                return;
            }

            Func<int, bool> handler;
            lock (SyncRoot)
            {
                handler = quitHandler;
            }

            if (handler != null && handler.Invoke(exitCode))
            {
                return;
            }

            Application.Quit(exitCode);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            lock (SyncRoot)
            {
                quitHandler = null;
            }
        }
    }
}
