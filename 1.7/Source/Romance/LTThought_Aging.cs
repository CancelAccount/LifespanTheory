using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 衰老记忆（D24）：三条 Def 共用同一实现，由自身 def 决定当前应表达的状态。
    /// 不依赖 <see cref="Thought_Memory.permanent"/>：原版读档会清除普通永久标记
    /// （MemoryThoughtHandler 的 PostLoadInit），因此改由 <see cref="ShouldDiscard"/> 与状态同步共同维持。
    /// </summary>
    public class LTThought_Aging : Thought_Memory
    {
        /// <summary>当前 def 是否仍与 pawn 的衰老状态一致；不一致即丢弃。</summary>
        public override bool ShouldDiscard
        {
            get
            {
                if (pawn == null)
                    return true;

                return LTMarriageNarrative.ComputeAgingState(pawn)
                    != LTMarriageNarrative.StateFor(def);
            }
        }

        /// <summary>
        /// 动态数值：双方都老固定 +1；单方老按「-1 - 2 × 老年病数」实时计算。
        /// </summary>
        public override float MoodOffset()
        {
            if (pawn == null || ThoughtUtility.ThoughtNullified(pawn, def))
                return 0f;

            if (LTMarriageNarrative.StateFor(def) == LTAgingState.BothAging)
                return LTConstants.AgingBothMoodOffset;

            return LTConstants.AgingBaseMoodPenalty
                + LTConstants.AgingPerDiseasePenalty * LTMarriageNarrative.CountBirthdayIllnesses(pawn);
        }
    }
}
