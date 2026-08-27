namespace TGF.Game.Contracts
{
    /// <summary>
    /// 集中定义 Player 启动冒烟使用的命令行开关与就绪标记。
    /// </summary>
    public static class FrameworkSmokeContract
    {
        public const string CommandLineSwitch = "-framework-smoke";
        public const string ReadyLogMarker = "[FRAMEWORK_SMOKE_READY]";
        public const string FullReadyLogMarker = "[FRAMEWORK_SMOKE_FULL_READY]";
    }
}
