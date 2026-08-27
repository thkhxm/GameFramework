using System;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Foundation
{
    /// <summary>
    /// 统一收口 Unity 事件入口触发的后台异步任务。
    /// </summary>
    public static class UniTaskSafetyExtensions
    {
        public static void ForgetLogged(
            this UniTask task,
            ILogService log,
            string operation,
            string category = "Async")
        {
            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }

            task.Forget(exception => HandleException(exception, log, category, operation));
        }

        public static void ForgetLogged<T>(
            this UniTask<T> task,
            ILogService log,
            string operation,
            string category = "Async")
        {
            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }

            task.Forget(exception => HandleException(exception, log, category, operation));
        }

        private static void HandleException(
            Exception exception,
            ILogService log,
            string category,
            string operation)
        {
            if (exception is OperationCanceledException)
            {
                log.Information(category, operation, "异步操作已取消。");
                return;
            }

            log.Error(exception, category, operation);
        }
    }
}
