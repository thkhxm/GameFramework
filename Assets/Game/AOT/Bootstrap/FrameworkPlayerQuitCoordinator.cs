using System;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 将多个退出请求合并为一次可等待的有序关闭，并在关闭结果确定后才调用平台退出。
    /// </summary>
    public sealed class FrameworkPlayerQuitCoordinator
    {
        private readonly object syncRoot = new object();
        private readonly Func<UniTask> orderedShutdown;
        private readonly Action<string> writeMarker;
        private readonly Action<Exception> reportFailure;
        private readonly Action<int> quit;
        private readonly UniTaskCompletionSource completion = new UniTaskCompletionSource();
        private bool started;
        private bool completed;
        private bool exitDecisionFinalized;
        private bool smokeShutdownMarkerRequested;
        private int requestedExitCode;

        public FrameworkPlayerQuitCoordinator(
            Func<UniTask> orderedShutdown,
            Action<string> writeMarker,
            Action<Exception> reportFailure,
            Action<int> quit)
        {
            this.orderedShutdown = orderedShutdown
                ?? throw new ArgumentNullException(nameof(orderedShutdown));
            this.writeMarker = writeMarker
                ?? throw new ArgumentNullException(nameof(writeMarker));
            this.reportFailure = reportFailure
                ?? throw new ArgumentNullException(nameof(reportFailure));
            this.quit = quit ?? throw new ArgumentNullException(nameof(quit));
        }

        public bool HasStarted
        {
            get
            {
                lock (syncRoot)
                {
                    return started;
                }
            }
        }

        public bool IsCompleted
        {
            get
            {
                lock (syncRoot)
                {
                    return completed;
                }
            }
        }

        public UniTask Completion => completion.Task;

        /// <summary>
        /// 首次调用启动关闭；后续调用只允许把成功退出升级为非零失败退出，不会重复关闭。
        /// </summary>
        public bool TryRequestQuit(int exitCode, bool emitSmokeShutdownReady)
        {
            lock (syncRoot)
            {
                if (started)
                {
                    if (!exitDecisionFinalized
                        && requestedExitCode == 0
                        && exitCode != 0)
                    {
                        requestedExitCode = exitCode;
                    }

                    if (!exitDecisionFinalized)
                    {
                        smokeShutdownMarkerRequested |= emitSmokeShutdownReady;
                    }

                    return false;
                }

                started = true;
                requestedExitCode = exitCode;
                smokeShutdownMarkerRequested = emitSmokeShutdownReady;
            }

            RunAsync().Forget();
            return true;
        }

        private async UniTask RunAsync()
        {
            Exception shutdownFailure = null;
            try
            {
                await orderedShutdown();
            }
            catch (Exception exception)
            {
                shutdownFailure = exception;
            }

            int exitCode;
            bool emitShutdownReady;
            lock (syncRoot)
            {
                exitDecisionFinalized = true;
                exitCode = requestedExitCode;
                emitShutdownReady = smokeShutdownMarkerRequested;
            }

            if (shutdownFailure != null)
            {
                TryReportFailure(shutdownFailure);
                TryWriteMarker(
                    $"{FrameworkSmokeContract.FailedLogMarker} "
                    + $"component=Shutdown errorType={shutdownFailure.GetType().Name}");
                if (exitCode == 0)
                {
                    exitCode = 1;
                }
            }
            else if (emitShutdownReady && exitCode == 0)
            {
                TryWriteMarker(FrameworkSmokeContract.ShutdownReadyLogMarker);
            }

            // 避开 Application.wantsToQuit 的同步派发栈，防止递归 Application.Quit 被外层 false 抵消。
            await UniTask.Yield();

            Exception quitFailure = null;
            try
            {
                quit(exitCode);
            }
            catch (Exception exception)
            {
                quitFailure = exception;
                TryReportFailure(exception);
                TryWriteMarker(
                    $"{FrameworkSmokeContract.FailedLogMarker} "
                    + $"component=PlatformQuit errorType={exception.GetType().Name}");
            }

            lock (syncRoot)
            {
                completed = true;
            }

            if (quitFailure == null)
            {
                completion.TrySetResult();
            }
            else
            {
                completion.TrySetException(quitFailure);
            }
        }

        private void TryReportFailure(Exception exception)
        {
            try
            {
                reportFailure(exception);
            }
            catch
            {
                // 失败上报不得阻断非零退出与主失败标记。
            }
        }

        private void TryWriteMarker(string marker)
        {
            try
            {
                writeMarker(marker);
            }
            catch (Exception exception)
            {
                TryReportFailure(exception);
            }
        }
    }
}
