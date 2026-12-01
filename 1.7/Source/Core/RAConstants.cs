namespace LifespanTheory
{
    /// <summary>
    /// 模块内共用常量，集中管理折算基准与门控数值，避免散落的魔法数字。
    /// </summary>
    internal static class RAConstants
    {
        /// <summary>人类成年锚（HumanlikeAdult 的 minAge），分段映射的未成年段终点。</summary>
        public const float HumanAdultAnchor = 18f;

        /// <summary>人类寿命（Human race lifeExpectancy），分段映射的成年段终点。</summary>
        public const float HumanLifeExpectancy = 80f;

        /// <summary>原版未成年保护门与成长因子起点（岁）。</summary>
        public const float VanillaMinorGate = 16f;

        /// <summary>放行模式下限：HumanlikeTeenager 的 minAge，即原版 Adult 位起点。</summary>
        public const float UnlockMinorGate = 13f;

        /// <summary>成长因子终点（岁）；起点随门控模式在 16 与 13 之间切换。</summary>
        public const float RampEnd = 18f;

        /// <summary>原版 LovinAgeFactor 的窗口外保底值（Pawn_RelationsTracker#L714、#L722）。</summary>
        public const float AgeFactorFloor = 0.2f;

        /// <summary>男性偏好窗口：以自身年龄为基准的四个偏移（原版 #L710-L713）。</summary>
        public const float MaleMinOffset = -30f;
        public const float MaleLowerOffset = -10f;
        public const float MaleUpperOffset = 3f;
        public const float MaleMaxOffset = 10f;

        /// <summary>女性偏好窗口：以自身年龄为基准的四个偏移（原版 #L718-L721）。</summary>
        public const float FemaleMinOffset = -10f;
        public const float FemaleLowerOffset = -3f;
        public const float FemaleUpperOffset = 10f;
        public const float FemaleMaxOffset = 30f;

        /// <summary>
        /// Humanlike 跨种族求偶系数的默认值：100%，即不再额外压概率。
        /// 原版除 def 硬门外没有任何物种惩罚；HAR 种族若带 gene patch，基因惩罚由原版叠加。
        /// </summary>
        public const float DefaultCrossSpeciesFactor = 1f;

        /// <summary>跨种族系数下限，避免滑条拖到 0 导致完全无机会。</summary>
        public const float MinCrossSpeciesFactor = 0.05f;

        /// <summary>
        /// 闪电风暴彩蛋的真实时间冷却时长（分钟）。冷却窗口内反复开关设置不再触发风暴与警告信，
        /// 避免玩家通过反复勾选刷出多场风暴或重复投递警告信。
        /// </summary>
        public const int StormCooldownMinutes = 30;

        /// <summary>
        /// 兼容排除：米莉安（Milian）系列种族 defName 前缀（Milian_Race / Milian_Mechanoid_*）。
        /// 该系列是带自定义生命阶段（成年锚 75）的人形机械，且社区有专门的人格化 / 恋爱 mod
        /// 自行处理其关系逻辑（如「米莉安：化身为人」），本 mod 不介入以免覆盖其机制。
        /// </summary>
        public const string MilianDefPrefix = "Milian_";
    }
}
