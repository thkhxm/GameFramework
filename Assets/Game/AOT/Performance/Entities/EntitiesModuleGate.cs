namespace TGF.Game.Performance.Entities
{
    /// <summary>
    /// 阶段八仅保留编译边界。此类型出现只代表启用了治理符号，不代表 Entities 功能已实现。
    /// </summary>
    public static class EntitiesModuleGate
    {
        public const bool BuildSymbolEnabled = true;

        public const bool FunctionalImplementationAvailable = false;

        public const string EnablementRequirement =
            "需要明确业务需求、阶段7性能证据、官方包兼容验证和独立 ADR 后才能实现。";
    }
}
