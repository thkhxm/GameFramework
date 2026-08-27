using System;
using System.Collections.Generic;
using TGF.Game.HotUpdate.Gameplay;

namespace TGF.Game.HotUpdate.Activities
{
    public enum ActivityWindowState
    {
        Upcoming = 0,
        Active = 1,
        Ended = 2,
    }

    public enum ActivityTransitionKind
    {
        Closed = 0,
        Opened = 1,
    }

    /// <summary>
    /// 使用 DateTimeOffset 定义左闭右开的活动窗口，不依赖 Unity 时间源。
    /// </summary>
    public readonly struct ActivityWindow
    {
        public ActivityWindow(DateTimeOffset startsAt, DateTimeOffset endsAt)
        {
            if (endsAt <= startsAt)
            {
                throw new ArgumentException("活动结束时间必须晚于开始时间。", nameof(endsAt));
            }

            StartsAt = startsAt;
            EndsAt = endsAt;
        }

        public DateTimeOffset StartsAt { get; }

        public DateTimeOffset EndsAt { get; }

        public ActivityWindowState Evaluate(DateTimeOffset time)
        {
            if (time < StartsAt)
            {
                return ActivityWindowState.Upcoming;
            }

            return time < EndsAt
                ? ActivityWindowState.Active
                : ActivityWindowState.Ended;
        }
    }

    /// <summary>
    /// 把活动窗口与玩法会话描述显式绑定，活动层不直接创建 Unity 对象。
    /// </summary>
    public sealed class ActivityDefinition
    {
        public ActivityDefinition(
            string activityId,
            ActivityWindow window,
            int priority,
            GameplaySessionDescriptor gameplaySession)
        {
            if (string.IsNullOrWhiteSpace(activityId))
            {
                throw new ArgumentException("活动标识不能为空。", nameof(activityId));
            }

            if (string.IsNullOrWhiteSpace(gameplaySession.SessionId))
            {
                throw new ArgumentException("活动必须绑定有效的玩法会话描述。", nameof(gameplaySession));
            }

            if (window.EndsAt <= window.StartsAt)
            {
                throw new ArgumentException("活动窗口无效。", nameof(window));
            }

            ActivityId = activityId.Trim();
            Window = window;
            Priority = priority;
            GameplaySession = gameplaySession;
        }

        public string ActivityId { get; }

        public ActivityWindow Window { get; }

        public int Priority { get; }

        public GameplaySessionDescriptor GameplaySession { get; }
    }

    public readonly struct ActivityTransition
    {
        public ActivityTransition(
            ActivityDefinition activity,
            ActivityTransitionKind kind,
            DateTimeOffset effectiveAt)
        {
            Activity = activity ?? throw new ArgumentNullException(nameof(activity));
            Kind = kind;
            EffectiveAt = effectiveAt;
        }

        public ActivityDefinition Activity { get; }

        public ActivityTransitionKind Kind { get; }

        public DateTimeOffset EffectiveAt { get; }
    }

    /// <summary>
    /// 依据普通时间值计算活动可用性，并按确定性顺序编排打开和关闭事件。
    /// </summary>
    public sealed class ActivityTimeline
    {
        private readonly ActivityDefinition[] activities;
        private DateTimeOffset cursor;
        private bool initialized;

        public ActivityTimeline(IReadOnlyList<ActivityDefinition> activities)
        {
            if (activities == null)
            {
                throw new ArgumentNullException(nameof(activities));
            }

            this.activities = new ActivityDefinition[activities.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < activities.Count; index++)
            {
                var activity = activities[index]
                    ?? throw new ArgumentException("活动集合不能包含空项。", nameof(activities));
                if (!ids.Add(activity.ActivityId))
                {
                    throw new ArgumentException(
                        $"活动标识重复：{activity.ActivityId}。",
                        nameof(activities));
                }

                this.activities[index] = activity;
            }

            Array.Sort(this.activities, CompareDefinitionIdentity);
        }

        public bool IsInitialized => initialized;

        public DateTimeOffset Cursor
        {
            get
            {
                if (!initialized)
                {
                    throw new InvalidOperationException("活动时间线尚未初始化。");
                }

                return cursor;
            }
        }

        public IReadOnlyList<ActivityDefinition> Initialize(DateTimeOffset time)
        {
            if (initialized)
            {
                throw new InvalidOperationException("活动时间线已经初始化。");
            }

            initialized = true;
            cursor = time;
            return GetActive(time);
        }

        public ActivityWindowState Evaluate(string activityId, DateTimeOffset time)
        {
            if (string.IsNullOrWhiteSpace(activityId))
            {
                throw new ArgumentException("活动标识不能为空。", nameof(activityId));
            }

            for (var index = 0; index < activities.Length; index++)
            {
                if (string.Equals(
                        activities[index].ActivityId,
                        activityId,
                        StringComparison.Ordinal))
                {
                    return activities[index].Window.Evaluate(time);
                }
            }

            throw new KeyNotFoundException($"活动不存在：{activityId}。");
        }

        public IReadOnlyList<ActivityDefinition> GetActive(DateTimeOffset time)
        {
            var active = new List<ActivityDefinition>();
            for (var index = 0; index < activities.Length; index++)
            {
                if (activities[index].Window.Evaluate(time) == ActivityWindowState.Active)
                {
                    active.Add(activities[index]);
                }
            }

            active.Sort(CompareActivePriority);
            return active.ToArray();
        }

        /// <summary>
        /// 返回区间 (当前游标, 目标时间] 内发生的转换，避免相邻推进重复派发边界。
        /// </summary>
        public IReadOnlyList<ActivityTransition> AdvanceTo(DateTimeOffset time)
        {
            if (!initialized)
            {
                throw new InvalidOperationException("活动时间线尚未初始化。");
            }

            if (time < cursor)
            {
                throw new ArgumentOutOfRangeException(nameof(time), "活动时间线不能倒退。");
            }

            var transitions = new List<ActivityTransition>();
            for (var index = 0; index < activities.Length; index++)
            {
                var activity = activities[index];
                if (activity.Window.StartsAt > cursor && activity.Window.StartsAt <= time)
                {
                    transitions.Add(new ActivityTransition(
                        activity,
                        ActivityTransitionKind.Opened,
                        activity.Window.StartsAt));
                }

                if (activity.Window.EndsAt > cursor && activity.Window.EndsAt <= time)
                {
                    transitions.Add(new ActivityTransition(
                        activity,
                        ActivityTransitionKind.Closed,
                        activity.Window.EndsAt));
                }
            }

            transitions.Sort(CompareTransition);
            cursor = time;
            return transitions.ToArray();
        }

        private static int CompareDefinitionIdentity(
            ActivityDefinition left,
            ActivityDefinition right)
        {
            return string.CompareOrdinal(left.ActivityId, right.ActivityId);
        }

        private static int CompareActivePriority(
            ActivityDefinition left,
            ActivityDefinition right)
        {
            var priority = right.Priority.CompareTo(left.Priority);
            return priority != 0
                ? priority
                : string.CompareOrdinal(left.ActivityId, right.ActivityId);
        }

        private static int CompareTransition(ActivityTransition left, ActivityTransition right)
        {
            var time = left.EffectiveAt.CompareTo(right.EffectiveAt);
            if (time != 0)
            {
                return time;
            }

            var kind = left.Kind.CompareTo(right.Kind);
            return kind != 0
                ? kind
                : string.CompareOrdinal(left.Activity.ActivityId, right.Activity.ActivityId);
        }
    }
}
