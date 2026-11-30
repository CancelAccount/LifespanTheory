namespace RomanceAgePatch
{
    /// <summary>
    /// 构建类型中枢：区分调试版与发行版，由编译配置自动驱动（Debug 配置定义 DEBUG 宏）。
    /// const 使其在 Release 下可被编译器折叠，无运行时开销。
    /// </summary>
    public static class RABuildType
    {
#if DEBUG
        public const bool DebugBuild = true;
#else
        public const bool DebugBuild = false;
#endif

        /// <summary>包类型名：随编译配置切换，供启动日志辨识当前 dll 是调试版还是发行版。</summary>
        public const string Name = DebugBuild ? "调试版（Debug）" : "发行版（Release）";
    }
}
