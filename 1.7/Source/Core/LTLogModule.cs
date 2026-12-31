namespace LifespanTheory
{
    /// <summary>
    /// 日志模块前缀常量：集中管理各功能模块的日志标签（日志分包）。
    /// Player.log 中靠模块前缀区分来源，新增模块时只改这一处。
    /// </summary>
    public static class LTLogModule
    {
        /// <summary>核心基础设施与 mod 级事件（初始化、构建/包信息、年龄折算）。</summary>
        public const string Core = "Core";

        /// <summary>Harmony 补丁与求偶链路改写。</summary>
        public const string Patches = "Patches";

        /// <summary>设置项与彩蛋（放行未成年、闪电风暴）。</summary>
        public const string Options = "Options";

        /// <summary>善终机制（判定、挂起、触发、心情替换）。</summary>
        public const string NaturalDeath = "NaturalDeath";

        /// <summary>养老任务（发放、客人生成、门控、送葬、奖励）。</summary>
        public const string Retirement = "Retirement";

        /// <summary>拐杖（移动能力下限、装备变更缓存失效）。</summary>
        public const string Cane = "Cane";
    }
}
