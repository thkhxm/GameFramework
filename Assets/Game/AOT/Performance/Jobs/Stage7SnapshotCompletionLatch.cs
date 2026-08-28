using System;

namespace TGF.Game.Performance.Jobs
{
    /// <summary>
    /// 阶段七快照原生回调的记录结果。
    /// </summary>
    internal enum Stage7SnapshotCallbackResult
    {
        Accepted = 0,
        Duplicate = 1,
        Stale = 2,
        Closed = 3,
    }

    /// <summary>
    /// 原生回调产生的不可变快照完成记录。
    /// </summary>
    internal sealed class Stage7SnapshotCompletion
    {
        public Stage7SnapshotCompletion(
            long requestId,
            int requestedPhase,
            int requestedSequence,
            string finalPath,
            string temporaryPath,
            string reportedPath,
            bool succeeded,
            long callbackLoopSequence,
            DateTimeOffset callbackUtc)
        {
            RequestId = requestId;
            RequestedPhase = requestedPhase;
            RequestedSequence = requestedSequence;
            FinalPath = finalPath;
            TemporaryPath = temporaryPath;
            ReportedPath = reportedPath;
            Succeeded = succeeded;
            CallbackLoopSequence = callbackLoopSequence;
            CallbackUtc = callbackUtc;
        }

        public long RequestId { get; }

        public int RequestedPhase { get; }

        public int RequestedSequence { get; }

        public string FinalPath { get; }

        public string TemporaryPath { get; }

        public string ReportedPath { get; }

        public bool Succeeded { get; }

        public long CallbackLoopSequence { get; }

        public DateTimeOffset CallbackUtc { get; }
    }

    /// <summary>
    /// 把 Memory Profiler 原生回调与 Player 主循环最终化隔离至少一个循环。
    /// </summary>
    internal sealed class Stage7SnapshotCompletionLatch
    {
        private readonly object syncRoot = new object();
        private bool isClosed;
        private bool hasActiveRequest;
        private bool callbackAccepted;
        private long activeRequestId;
        private Stage7SnapshotCompletion pendingCompletion;

        /// <summary>
        /// 开始跟踪一个新请求。前一个请求必须已被下一循环取走。
        /// </summary>
        public void Begin(long requestId)
        {
            lock (syncRoot)
            {
                if (isClosed)
                {
                    throw new ObjectDisposedException(
                        nameof(Stage7SnapshotCompletionLatch),
                        "阶段七快照完成闩锁已经关闭。");
                }

                if (hasActiveRequest && !callbackAccepted)
                {
                    throw new InvalidOperationException("阶段七快照请求仍在等待原生回调。");
                }

                if (pendingCompletion != null)
                {
                    throw new InvalidOperationException("阶段七快照回调尚未由后续主循环消费。");
                }

                activeRequestId = requestId;
                hasActiveRequest = true;
                callbackAccepted = false;
            }
        }

        /// <summary>
        /// 记录回调首结果；重复、过期或关闭后的回调不会改变已记录内容。
        /// </summary>
        public Stage7SnapshotCallbackResult RecordCallback(
            long requestId,
            int requestedPhase,
            int requestedSequence,
            string finalPath,
            string temporaryPath,
            string reportedPath,
            bool succeeded,
            long callbackLoopSequence,
            DateTimeOffset callbackUtc)
        {
            lock (syncRoot)
            {
                if (isClosed)
                {
                    return Stage7SnapshotCallbackResult.Closed;
                }

                if (!hasActiveRequest || requestId != activeRequestId)
                {
                    return Stage7SnapshotCallbackResult.Stale;
                }

                if (callbackAccepted)
                {
                    return Stage7SnapshotCallbackResult.Duplicate;
                }

                pendingCompletion = new Stage7SnapshotCompletion(
                    requestId,
                    requestedPhase,
                    requestedSequence,
                    finalPath,
                    temporaryPath,
                    reportedPath,
                    succeeded,
                    callbackLoopSequence,
                    callbackUtc);
                callbackAccepted = true;
                return Stage7SnapshotCallbackResult.Accepted;
            }
        }

        /// <summary>
        /// 仅允许原生回调之后的 Player 循环取得完成记录。
        /// </summary>
        public bool TryTake(
            long currentLoopSequence,
            out Stage7SnapshotCompletion completion)
        {
            lock (syncRoot)
            {
                if (pendingCompletion == null ||
                    currentLoopSequence <= pendingCompletion.CallbackLoopSequence)
                {
                    completion = null;
                    return false;
                }

                completion = pendingCompletion;
                pendingCompletion = null;
                return true;
            }
        }

        /// <summary>
        /// 幂等关闭闩锁，并清除活动请求与尚未消费的完成记录。
        /// </summary>
        public void Close()
        {
            lock (syncRoot)
            {
                isClosed = true;
                hasActiveRequest = false;
                callbackAccepted = false;
                activeRequestId = default;
                pendingCompletion = null;
            }
        }
    }
}
