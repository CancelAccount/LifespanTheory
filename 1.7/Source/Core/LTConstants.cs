using System;
using System.Collections.Generic;

namespace LifespanTheory
{
    /// <summary>
    /// 模块内共用常量，集中管理折算基准与门控数值，避免散落的魔法数字。
    /// </summary>
    internal static class LTConstants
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
        /// 寿命差婚礼：双方有效寿命绝对差的默认触发阈值（年）。
        /// 本机已装种族实测分层为 70–100 / 200 / 750–850 / 2000+，
        /// 取 100 年可覆盖常规层与中长寿及以上种族的全部跨层组合。
        /// </summary>
        public const float DefaultWeddingLifespanGapThreshold = 100f;

        /// <summary>寿命差婚礼阈值滑条下限（年）。</summary>
        public const float MinWeddingLifespanGapThreshold = 50f;

        /// <summary>寿命差婚礼阈值滑条上限（年）。</summary>
        public const float MaxWeddingLifespanGapThreshold = 500f;

        /// <summary>角色信息页等效年龄行的额外高度。</summary>
        public const float CharacterTabExtraHeight = 24f;

        /// <summary>
        /// 寿命差婚礼额外心情的 ThoughtDef 名：短寿方与长寿方各一条。
        /// 定义见 Defs/ThoughtDefs/Thoughts_MarriageLifespan.xml（各 +10，30 天，与原版 GotMarried 叠加）。
        /// </summary>
        public const string WeddingShortLivedThoughtDefName = "LT_GotMarried_Wedding_ShortLived";
        public const string WeddingLongLivedThoughtDefName = "LT_GotMarried_Wedding_LongLived";

        /// <summary>衰老判定阈值：生物年龄 / 有效寿命 达到该比例即进入衰老叙事（与原版老年病曲线同一横轴）。</summary>
        public const float AgingThresholdRatio = 0.7f;

        /// <summary>衰老三态互斥记忆：自己老、伴侣老、双方都老。</summary>
        public const string AgingSelfThoughtDefName = "LT_Aging_Self";
        public const string AgingPartnerThoughtDefName = "LT_Aging_Partner";
        public const string AgingBothThoughtDefName = "LT_Aging_Both";

        /// <summary>衰老心情基础惩罚（Self / Partner）。</summary>
        public const int AgingBaseMoodPenalty = -1;

        /// <summary>每多一种老年病的额外惩罚（Self / Partner）。</summary>
        public const int AgingPerDiseasePenalty = -2;

        /// <summary>双方都进入衰老期时的心情：共同迟暮反而减轻对未来的恐惧（+1）。</summary>
        public const int AgingBothMoodOffset = 1;

        /// <summary>丧偶心情：短寿方先走 / 长寿方先走，各一条，固定 -5。</summary>
        public const string SpouseDiedShortLivedThoughtDefName = "LT_Died_ShortLived";
        public const string SpouseDiedLongLivedThoughtDefName = "LT_Died_LongLived";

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

        /// <summary>善终概率起点：年龄 / 有效寿命达到该比例后概率开始上升（D26）。</summary>
        public const float NaturalDeathStartRatio = 0.9f;

        /// <summary>善终概率满值：比例达到该值后必然善终（D26）。</summary>
        public const float NaturalDeathFullRatio = 1.2f;

        /// <summary>入睡后到掷骰的最短 / 最长等待（游戏内小时，含两端；D66）。</summary>
        public const int NaturalDeathMinDelayHours = 1;
        public const int NaturalDeathMaxDelayHours = 3;

        /// <summary>无睡眠需求种族两次掷骰之间的冷却（游戏内小时，含两端；D67）。</summary>
        public const int NaturalDeathNoSleepMinCooldownHours = 20;
        public const int NaturalDeathNoSleepMaxCooldownHours = 28;

        /// <summary>无睡眠种族被征召拦截后的重试冷却（游戏内小时，含两端；D68）。</summary>
        public const int NaturalDeathDraftRetryMinHours = 1;
        public const int NaturalDeathDraftRetryMaxHours = 3;

        /// <summary>善终死因 HediffDef 名（D26）。</summary>
        public const string NaturalDeathHediffDefName = "LT_NaturalDeath";

        /// <summary>善终提示 LetterDef 名（D26）。</summary>
        public const string NaturalDeathLetterDefName = "LT_Letter_NaturalDeath";

        /// <summary>善终两档心情的 ThoughtDef 名（D63）：朋友 / 远亲 -2，血亲 -3。</summary>
        public const string NaturalDeathThoughtFriendDefName = "LT_NaturalDeath_Friend";
        public const string NaturalDeathThoughtKinDefName = "LT_NaturalDeath_Kin";

        // ==== 05 养老任务（M16） ====

        /// <summary>养老任务 QuestScriptDef / QuestNode 根节点类型与相关 defName。</summary>
        public const string RetirementQuestScriptDefName = "LT_Retirement";
        public const string RetirementExitDutyDefName = "LT_RetirementExit";
        public const string RetirementBurialDutyDefName = "LT_RetirementBurial";
        public const string RetirementMemberQuestTag = "LT_RetirementMember";

        /// <summary>养老期持续天数（含两端随机）与基础冷却天数。</summary>
        public const int RetirementMinStayDays = 10;
        public const int RetirementMaxStayDays = 25;
        public const int RetirementCooldownBaseDays = 5;

        /// <summary>离开门控超时（D76）、安葬放弃时限（审查默认值）。</summary>
        public const int RetirementGateTimeoutDays = 3;
        public const int RetirementBurialTimeoutTicks = 60000;

        /// <summary>老人 / 子女相对年龄区间（D91）。</summary>
        public const float RetirementElderMinRelativeAge = 0.8f;
        public const float RetirementElderMaxRelativeAge = 1.1f;
        public const float RetirementChildMinRelativeAge = 0.3f;
        public const float RetirementChildMaxRelativeAge = 0.5f;

        /// <summary>子女数量上限（D27）与生成重试上限。</summary>
        public const int RetirementMaxChildren = 2;
        public const int RetirementMaxGenerationAttempts = 20;

        /// <summary>门控半径下限（D75）。</summary>
        public const float RetirementMinGateRadius = 6f;

        /// <summary>心情采样 / 奖励换算常量（D73）：delta = Round((-5 + 20 * avg))。</summary>
        public const float RetirementRewardBase = -5f;
        public const float RetirementRewardScale = 20f;
        public const float RetirementRewardDefaultAverage = 0.5f;

        /// <summary>相对年龄老年伤生成的等效人类基准（D95）。</summary>
        public const float RetirementEquivalentHumanLifeExpectancy = HumanLifeExpectancy;
        public const float RetirementOldAgeInjuryChance = 0.15f;
        public const float RetirementAmputationChance = 0.3f;
        public const float RetirementPermanentInjuryCurveStartAge = 13f;
        public const float RetirementPermanentInjuryCurveEndAge = 25f;
        public const int RetirementPermanentInjuryMinSeverity = 2;
        public const int RetirementPermanentInjuryMaxSeverity = 6;

        /// <summary>调试 / 提示文案 Keyed。</summary>
        public const string RetirementLetterArrivedLabelKey = "LT.Retirement.Letter.Arrived.Label";
        public const string RetirementLetterArrivedTextKey = "LT.Retirement.Letter.Arrived.Text";
        public const string RetirementLetterCompletedLabelKey = "LT.Retirement.Letter.Completed.Label";
        public const string RetirementLetterCompletedTextKey = "LT.Retirement.Letter.Completed.Text";
        public const string RetirementLetterFailedLabelKey = "LT.Retirement.Letter.Failed.Label";
        public const string RetirementLetterFailedTextKey = "LT.Retirement.Letter.Failed.Text";
        public const string RetirementLetterNeutralLabelKey = "LT.Retirement.Letter.Neutral.Label";
        public const string RetirementLetterNeutralTextKey = "LT.Retirement.Letter.Neutral.Text";
        public const string RetirementCannotRecruitMessageKey = "LT.Retirement.Message.CannotRecruit";
        public const string RetirementGateBlockedMessageKey = "LT.Retirement.Message.GateBlocked";
        public const string RetirementTrappedMessageKey = "LT.Retirement.Message.Trapped";
        /// <summary>选中养老任务成员时的离开倒计时标记（{0}=剩余时间，D107）。</summary>
        public const string RetirementMarkerInspectKey = "LT.Retirement.Marker.Inspect";
        /// <summary>已住满 / 获准离开后的“即将离开”标记（D107）。</summary>
        public const string RetirementMarkerLeavingKey = "LT.Retirement.Marker.Leaving";

        /// <summary>
        /// Humans Alien Races 的程序集名前缀（AlienRace.dll）。
        /// 它同样改写 LovinAgeFactor / SecondaryLovinChanceFactor，属预期同点 patch，兼容检查不告警。
        /// </summary>
        public const string HumanAlienRacesAssemblyPrefix = "AlienRace";

        /// <summary>
        /// 已知与恋爱链路可能竞合的模组：packageId（小写、不含 Steam 后缀）→ 提示说明。
        /// 仅作友好提示，真正的冲突检测走 Harmony 补丁表，因此不必穷举。
        /// Way Better Romance：divinederivative.romance（来源：其 GitHub 仓库 divineDerivative/WayBetterRomance）。
        /// No Age-Gap Romance Debuff（工坊 3796822550）以 transpiler + postfix 改写 LovinAgeFactor，
        /// 由补丁表检测覆盖，无需在此登记。
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> KnownConflictMods =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["divinederivative.romance"] =
                    "Way Better Romance 也会改写恋爱判定；本 mod 的跨种族系数与其设置可能叠加，请按需只保留一处。",
            };
    }
}
