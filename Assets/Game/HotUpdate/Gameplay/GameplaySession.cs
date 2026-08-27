using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.HotUpdate.Gameplay
{
    public enum GameplaySessionState
    {
        Created = 0,
        Starting = 1,
        Running = 2,
        Stopping = 3,
        Stopped = 4,
        Faulted = 5,
    }

    public enum GameplayStopReason
    {
        Completed = 0,
        Cancelled = 1,
        Shutdown = 2,
        Faulted = 3,
    }

    /// <summary>
    /// 描述一次玩法会话，标识和规则版本均可跨热更新版本稳定记录。
    /// </summary>
    public readonly struct GameplaySessionDescriptor : IEquatable<GameplaySessionDescriptor>
    {
        public GameplaySessionDescriptor(string sessionId, string ruleSetVersion)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                throw new ArgumentException("玩法会话标识不能为空。", nameof(sessionId));
            }

            if (string.IsNullOrWhiteSpace(ruleSetVersion))
            {
                throw new ArgumentException("玩法规则版本不能为空。", nameof(ruleSetVersion));
            }

            SessionId = sessionId.Trim();
            RuleSetVersion = ruleSetVersion.Trim();
        }

        public string SessionId { get; }

        public string RuleSetVersion { get; }

        public bool Equals(GameplaySessionDescriptor other)
        {
            return string.Equals(SessionId, other.SessionId, StringComparison.Ordinal)
                   && string.Equals(RuleSetVersion, other.RuleSetVersion, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is GameplaySessionDescriptor other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((SessionId != null ? SessionId.GetHashCode() : 0) * 397)
                       ^ (RuleSetVersion != null ? RuleSetVersion.GetHashCode() : 0);
            }
        }
    }

    /// <summary>
    /// 玩法规则只接收普通数值帧，不泄露 Unity 时间、Jobs 或原生容器。
    /// </summary>
    public readonly struct GameplayFrame
    {
        public GameplayFrame(long sequence, double elapsedSeconds, double deltaSeconds)
        {
            if (sequence < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sequence), "玩法帧序号不能为负数。");
            }

            ValidateTime(elapsedSeconds, nameof(elapsedSeconds));
            ValidateTime(deltaSeconds, nameof(deltaSeconds));
            Sequence = sequence;
            ElapsedSeconds = elapsedSeconds;
            DeltaSeconds = deltaSeconds;
        }

        public long Sequence { get; }

        public double ElapsedSeconds { get; }

        public double DeltaSeconds { get; }

        private static void ValidateTime(double value, string parameterName)
        {
            if (value < 0d || double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(parameterName, "玩法时间值必须是有限非负数。");
            }
        }
    }

    /// <summary>
    /// 玩法规则的进入、逐帧与退出顺序由 GameplaySession 统一管理。
    /// </summary>
    public interface IGameplayRule
    {
        string RuleId { get; }

        void Enter(GameplaySessionDescriptor session);

        void Tick(GameplayFrame frame);

        void Exit(GameplayStopReason reason);
    }

    /// <summary>
    /// 显式管理规则生命周期；启动失败和逐帧失败都会按逆序退出已进入的规则。
    /// </summary>
    public sealed class GameplaySession
    {
        private readonly IGameplayRule[] rules;
        private int enteredRuleCount;
        private long lastSequence = -1;
        private double lastElapsedSeconds;

        public GameplaySession(
            GameplaySessionDescriptor descriptor,
            IReadOnlyList<IGameplayRule> rules)
        {
            if (string.IsNullOrWhiteSpace(descriptor.SessionId)
                || string.IsNullOrWhiteSpace(descriptor.RuleSetVersion))
            {
                throw new ArgumentException("玩法会话描述无效。", nameof(descriptor));
            }

            if (rules == null || rules.Count == 0)
            {
                throw new ArgumentException("玩法会话至少需要一条规则。", nameof(rules));
            }

            Descriptor = descriptor;
            this.rules = new IGameplayRule[rules.Count];
            var ruleIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < rules.Count; index++)
            {
                var rule = rules[index]
                    ?? throw new ArgumentException("玩法规则集合不能包含空项。", nameof(rules));
                if (string.IsNullOrWhiteSpace(rule.RuleId))
                {
                    throw new ArgumentException("玩法规则标识不能为空。", nameof(rules));
                }

                if (!ruleIds.Add(rule.RuleId))
                {
                    throw new ArgumentException($"玩法规则标识重复：{rule.RuleId}。", nameof(rules));
                }

                this.rules[index] = rule;
            }

            State = GameplaySessionState.Created;
        }

        public GameplaySessionDescriptor Descriptor { get; }

        public GameplaySessionState State { get; private set; }

        public int RuleCount => rules.Length;

        public void Start()
        {
            EnsureState(GameplaySessionState.Created, "Gameplay.Start");
            State = GameplaySessionState.Starting;
            try
            {
                for (var index = 0; index < rules.Length; index++)
                {
                    rules[index].Enter(Descriptor);
                    enteredRuleCount++;
                }

                State = GameplaySessionState.Running;
            }
            catch (Exception exception)
            {
                var cleanupFailure = ExitEnteredRules(GameplayStopReason.Faulted);
                State = GameplaySessionState.Faulted;
                throw CreateLifecycleFailure(
                    "Gameplay.Start",
                    "玩法规则启动失败，已回滚进入完成的规则。",
                    Combine(exception, cleanupFailure));
            }
        }

        public void Advance(GameplayFrame frame)
        {
            EnsureState(GameplaySessionState.Running, "Gameplay.Advance");
            if (frame.Sequence <= lastSequence)
            {
                throw new ArgumentException("玩法帧序号必须严格递增。", nameof(frame));
            }

            if (frame.ElapsedSeconds < lastElapsedSeconds)
            {
                throw new ArgumentException("玩法累计时间不能倒退。", nameof(frame));
            }

            try
            {
                for (var index = 0; index < rules.Length; index++)
                {
                    rules[index].Tick(frame);
                }

                lastSequence = frame.Sequence;
                lastElapsedSeconds = frame.ElapsedSeconds;
            }
            catch (Exception exception)
            {
                var cleanupFailure = ExitEnteredRules(GameplayStopReason.Faulted);
                State = GameplaySessionState.Faulted;
                throw CreateLifecycleFailure(
                    "Gameplay.Advance",
                    "玩法规则执行失败，已关闭本次会话。",
                    Combine(exception, cleanupFailure));
            }
        }

        public void Stop(GameplayStopReason reason)
        {
            if (State == GameplaySessionState.Stopped)
            {
                return;
            }

            if (State == GameplaySessionState.Created)
            {
                State = GameplaySessionState.Stopped;
                return;
            }

            EnsureState(GameplaySessionState.Running, "Gameplay.Stop");
            State = GameplaySessionState.Stopping;
            var cleanupFailure = ExitEnteredRules(reason);
            if (cleanupFailure != null)
            {
                State = GameplaySessionState.Faulted;
                throw CreateLifecycleFailure(
                    "Gameplay.Stop",
                    "玩法规则退出失败。",
                    cleanupFailure);
            }

            State = GameplaySessionState.Stopped;
        }

        private Exception ExitEnteredRules(GameplayStopReason reason)
        {
            Exception firstFailure = null;
            for (var index = enteredRuleCount - 1; index >= 0; index--)
            {
                try
                {
                    rules[index].Exit(reason);
                }
                catch (Exception exception)
                {
                    firstFailure = firstFailure ?? exception;
                }
            }

            enteredRuleCount = 0;
            return firstFailure;
        }

        private void EnsureState(GameplaySessionState expected, string operation)
        {
            if (State == expected)
            {
                return;
            }

            throw CreateLifecycleFailure(
                operation,
                $"玩法会话状态 {State} 不允许执行该操作，期望状态为 {expected}。",
                null);
        }

        private static Exception Combine(Exception primary, Exception cleanup)
        {
            return cleanup == null
                ? primary
                : new AggregateException(primary, cleanup);
        }

        private static FrameworkOperationException CreateLifecycleFailure(
            string operation,
            string message,
            Exception inner)
        {
            var failure = new FrameworkFailure(
                FrameworkErrorCategory.Lifecycle,
                FrameworkErrorCode.LifecycleFailure,
                message);
            return inner == null
                ? new FrameworkOperationException(operation, failure)
                : new FrameworkOperationException(operation, failure, inner);
        }
    }
}
