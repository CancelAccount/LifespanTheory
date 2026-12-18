using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 衰老记忆（D24）：三条 Def 共用同一实现，由自身 def 与 otherPawn 决定当前应表达的状态。
    /// Partner / Both 按配偶独立（每个配偶各一条）；Self 合并为一条，描述里拼接全部未老配偶名。
    /// 不依赖 <see cref="Thought_Memory.permanent"/>：原版读档会清除普通永久标记
    /// （MemoryThoughtHandler 的 PostLoadInit），因此改由 <see cref="ShouldDiscard"/> 与状态同步共同维持。
    /// </summary>
    public class LTThought_Aging : Thought_Memory
    {
        /// <summary>
        /// 缓存的老年病数量；-1 表示尚未计算。
        /// 每 150 tick 由 ThoughtInterval 刷新，避免心情面板每帧遍历 hediff 列表。
        /// </summary>
        private int cachedIllnessCount = -1;

        /// <summary>Self 状态下缓存的未老配偶名单；null 表示尚未计算。</summary>
        private string? cachedUnagedNames;

        /// <summary>Self 状态下缓存的完整描述文案；随 ThoughtInterval 刷新，面板每帧读取零分配。</summary>
        private string? cachedSelfDescription;

        /// <summary>当前 def 是否仍应存在；Self 只看是否存在未老配偶，Partner/Both 看具体对象。</summary>
        public override bool ShouldDiscard
        {
            get
            {
                if (pawn == null)
                    return true;

                LTAgingState current = LTMarriageNarrative.StateFor(def);
                if (current == LTAgingState.None)
                    return true;

                // Self 合并为一条：只要仍有未老配偶就保留，锚点切换由周期对账处理。
                if (current == LTAgingState.SelfAging)
                    return !LTMarriageNarrative.HasAgingSelf(pawn);

                return LTMarriageNarrative.ComputeAgingState(pawn, otherPawn) != current;
            }
        }

        /// <summary>随原版记忆心跳刷新缓存，供 MoodOffset / Description 零分配读取。</summary>
        public override void ThoughtInterval()
        {
            base.ThoughtInterval();
            cachedIllnessCount = CountIllnessesForCurrentState();
            if (LTMarriageNarrative.StateFor(def) == LTAgingState.SelfAging)
            {
                cachedUnagedNames = LTMarriageNarrative.BuildUnagedSpouseNames(pawn);
                cachedSelfDescription = BuildSelfDescription();
            }
        }

        /// <summary>
        /// 动态数值：双方都老固定 +1；单方老按「-1 - 2 × 老年病数」实时计算。
        /// Self 统计自己的病，Partner 统计本记忆对象（伴侣）的病。
        /// </summary>
        public override float MoodOffset()
        {
            if (pawn == null || ThoughtUtility.ThoughtNullified(pawn, def))
                return 0f;

            if (LTMarriageNarrative.StateFor(def) == LTAgingState.BothAging)
                return LTConstants.AgingBothMoodOffset;

            // 首次调用（新建或读档）先补算一次，之后读取 ThoughtInterval 的缓存。
            if (cachedIllnessCount < 0)
                cachedIllnessCount = CountIllnessesForCurrentState();

            return LTConstants.AgingBaseMoodPenalty
                + LTConstants.AgingPerDiseasePenalty * cachedIllnessCount;
        }

        /// <summary>
        /// Self 状态下用拼接后的全部未老配偶名替换占位符；其余状态沿用原版格式化。
        /// 文案随 ThoughtInterval 缓存，面板每帧读取不再重建翻译字符串。
        /// </summary>
        public override string Description
        {
            get
            {
                if (LTMarriageNarrative.StateFor(def) != LTAgingState.SelfAging || pawn == null)
                    return base.Description;

                if (cachedSelfDescription == null)
                {
                    cachedUnagedNames ??= LTMarriageNarrative.BuildUnagedSpouseNames(pawn);
                    cachedSelfDescription = BuildSelfDescription();
                }

                return cachedSelfDescription ?? base.Description;
            }
        }

        /// <summary>按当前未老配偶名单构建 Self 描述；名单为空时返回 null，由调用方回落到原版描述。</summary>
        private string? BuildSelfDescription()
        {
            return string.IsNullOrEmpty(cachedUnagedNames)
                ? null
                : "LT.Aging.Self.Description".Translate(cachedUnagedNames).Resolve();
        }

        /// <summary>
        /// 取当前状态对应的病数来源：Self 看自己，Partner 看本记忆的伴侣。
        /// 伴侣缺失时回落到自己，避免读到空引用；实际该情况会被 ShouldDiscard 清理。
        /// </summary>
        private int CountIllnessesForCurrentState()
        {
            Pawn? source = LTMarriageNarrative.StateFor(def) == LTAgingState.PartnerAging
                ? otherPawn
                : pawn;
            if (source == null)
                source = pawn;
            return source != null ? LTMarriageNarrative.CountBirthdayIllnesses(source) : 0;
        }
    }
}
