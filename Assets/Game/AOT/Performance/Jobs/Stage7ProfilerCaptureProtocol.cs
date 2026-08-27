using System;
using System.Runtime.InteropServices;

namespace TGF.Game.Performance.Jobs
{
    /// <summary>
    /// 阶段七 Player 与 Editor 间原始 Profiler 帧元数据协议。
    /// 该协议中的结构必须保持可复制的非托管布局；变更时必须同时升级版本与导入校验。
    /// </summary>
    public static class Stage7ProfilerCaptureProtocol
    {
        public const int SchemaVersion = 1;
        public const int SessionTag = 7101;
        public const int FrameTag = 7102;

        public static readonly Guid StreamId = new Guid("b65b6c61-4f9c-4c7e-9d50-e8b42be3b89f");
    }

    /// <summary>
    /// 整个采集会话只写入一次的身份元数据。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Stage7ProfilerSessionMetadata
    {
        public int schemaVersion;
        public int captureIdPart0;
        public int captureIdPart1;
        public int captureIdPart2;
        public int captureIdPart3;
        public int requestedMeasurementFrames;
        public int entityCount;
    }

    /// <summary>
    /// 每个测量帧只写入一次的连续编号元数据。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Stage7ProfilerFrameMetadata
    {
        public int schemaVersion;
        public int captureIdPart0;
        public int captureIdPart1;
        public int captureIdPart2;
        public int captureIdPart3;
        public int measurementSequence;
        public int unityFrame;
    }
}
