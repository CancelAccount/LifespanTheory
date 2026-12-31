using System.Collections.Generic;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 风湿（D152 / D156 / D157）：重写 <see cref="Hediff.CurStage"/>，在医疗护理有效期间返回一份缓存 stage，
    /// 将当前阶段的疼痛与能力惩罚减半。这样无需单独的“药物护理” Hediff，健康面板只显示风湿本身且数值实时反映护理效果。
    /// </summary>
    public class Hediff_LTRheumatism : HediffWithComps
    {
        private HediffStage? tendedStage;
        private HediffStage? tendedStageSource;
        private bool? lastTendedState;

        /// <summary>当前是否处于原版 Tending 有效期内（HediffComp_TendDuration.IsTended）。</summary>
        private bool IsMedicallyTended()
        {
            HediffComp_TendDuration? tend = this.TryGetComp<HediffComp_TendDuration>();
            return tend != null && tend.IsTended;
        }

        /// <summary>
        /// 护理开始时原版 CompTended 会 Notify_HediffChanged，但护理到期（tendTicksLeft 归零）不会；
        /// 这里检测 IsTended 翻转并主动通知，确保 CurStage 切回原 stage 时疼痛 / 能力缓存同步失效。
        /// </summary>
        public override void PostTick()
        {
            base.PostTick();
            bool tended = IsMedicallyTended();
            if (lastTendedState.HasValue && lastTendedState.Value != tended && pawn != null)
                pawn.health.Notify_HediffChanged(this);
            lastTendedState = tended;
        }

        /// <summary>
        /// 未护理时直接返回原版 stage；护理期间返回按 0.5 倍补偿后的缓存 stage；
        /// 风湿 severity 跨阶段后 base.CurStage 会换对象，缓存自动重建。
        /// </summary>
        public override HediffStage? CurStage
        {
            get
            {
                HediffStage? source = base.CurStage;
                if (source == null || !IsMedicallyTended())
                    return source;

                if (tendedStage == null || !ReferenceEquals(tendedStageSource, source))
                {
                    tendedStageSource = source;
                    tendedStage = BuildTendedStage(source);
                }
                return tendedStage;
            }
        }

        /// <summary>构造护理期间的 stage 副本：仅复制风湿实际使用的字段（label / painOffset / capMods），疼痛偏移与能力 offset 减半。</summary>
        private static HediffStage BuildTendedStage(HediffStage source)
        {
            HediffStage copy = new HediffStage
            {
                label = source.label,
                overrideLabel = source.overrideLabel,
                untranslatedLabel = source.untranslatedLabel,
                painOffset = source.painOffset * LTConstants.RheumatismCarePenaltyFactor,
                painFactor = source.painFactor,
                capMods = new List<PawnCapacityModifier>()
            };

            if (source.capMods != null)
            {
                for (int i = 0; i < source.capMods.Count; i++)
                {
                    PawnCapacityModifier mod = source.capMods[i];
                    copy.capMods.Add(new PawnCapacityModifier
                    {
                        capacity = mod.capacity,
                        offset = mod.offset * LTConstants.RheumatismCarePenaltyFactor,
                        postFactor = mod.postFactor,
                        setMax = mod.setMax,
                        setMaxCurveOverride = mod.setMaxCurveOverride,
                        setMaxCurveEvaluateStat = mod.setMaxCurveEvaluateStat
                    });
                }
            }
            return copy;
        }
    }
}
