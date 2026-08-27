using System;
using UnityEngine;

namespace TGF.Game.Foundation
{
    public interface ITimeService
    {
        DateTimeOffset UtcNow { get; }

        double RealtimeSinceStartup { get; }

        float DeltaTime { get; }

        float UnscaledDeltaTime { get; }
    }

    /// <summary>
    /// 将 Unity 帧时间与系统 UTC 时间收口到可替换接口。
    /// </summary>
    public sealed class UnityTimeService : ITimeService
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public double RealtimeSinceStartup => Time.realtimeSinceStartupAsDouble;

        public float DeltaTime => Time.deltaTime;

        public float UnscaledDeltaTime => Time.unscaledDeltaTime;
    }
}
