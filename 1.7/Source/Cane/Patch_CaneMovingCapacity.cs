using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 拐杖（D30 / D136 / D139）：postfix 原版 <see cref="PawnCapacityUtility.CalculateCapacityLevel"/>，
    /// 主武器为拐杖的 Humanlike pawn 在移动能力高于行动门槛（<c>minForCapable</c>，原版 0.15）时，
    /// 把结果抬到至少 <see cref="LTConstants.CaneMovingFloor"/>（70%）。
    /// 70% 以上不变；等于或低于门槛（已倒地 / 完全瘫痪）不生效；
    /// hediff / 基因声明的 <c>setMax</c> 硬上限低于 70% 时同样不生效（D136 尊重上限）。
    /// </summary>
    [HarmonyPatch(typeof(PawnCapacityUtility), nameof(PawnCapacityUtility.CalculateCapacityLevel))]
    public static class Patch_CaneMovingCapacity
    {
        /// <summary>
        /// 仅在命中拐杖、需要抬升且不越过 <c>setMax</c> 上限时改写结果，
        /// 并登记一条影响因子，便于健康面板解释数值来源。
        /// </summary>
        public static void Postfix(
            HediffSet diffSet,
            PawnCapacityDef capacity,
            List<PawnCapacityUtility.CapacityImpactor> impactors,
            bool forTradePrice,
            ref float __result)
        {
            if (capacity != PawnCapacityDefOf.Moving)
                return;

            if (diffSet == null)
                return;

            Pawn pawn = diffSet.pawn;
            if (pawn == null || !pawn.RaceProps.Humanlike)
                return;

            if (!LTCaneUtility.HasCaneEquipped(pawn))
                return;

            // 阈值动态读取 minForCapable，不硬编码 0.15；低于门槛说明已无法行动，拐杖不救。
            if (__result <= capacity.minForCapable)
                return;

            if (__result >= LTConstants.CaneMovingFloor)
                return;

            // D136：setMax 是设计者写死的硬上限（如 PsychicBurden 0.4、Abasia 0.1），拐杖不得越过。
            if (MovingSetMaxCap(pawn, diffSet, capacity, forTradePrice) < LTConstants.CaneMovingFloor)
                return;

            __result = LTConstants.CaneMovingFloor;
            impactors?.Add(new CapacityImpactorCane());
        }

        /// <summary>
        /// 复算原版对指定能力施加的 <c>setMax</c> 最小值（默认 99999 表示无上限）。
        /// 遍历口径与原版 <c>CalculateCapacityLevel</c> 一致：hediff 的 <see cref="Hediff.CapMods"/> 与
        /// 基因的 <c>capMods</c>，均按 <see cref="PawnCapacityModifier.EvaluateSetMax"/> 取值；
        /// <paramref name="forTradePrice"/> 为真时跳过 <c>priceImpact</c> 为假的 hediff，与原版保持一致。
        /// </summary>
        private static float MovingSetMaxCap(Pawn pawn, HediffSet diffSet, PawnCapacityDef capacity, bool forTradePrice)
        {
            float cap = 99999f;

            List<Hediff> hediffs = diffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                Hediff hediff = hediffs[i];
                if (forTradePrice && !hediff.def.priceImpact)
                    continue;

                List<PawnCapacityModifier> capMods = hediff.CapMods;
                if (capMods == null)
                    continue;

                for (int j = 0; j < capMods.Count; j++)
                {
                    PawnCapacityModifier mod = capMods[j];
                    if (mod.capacity != capacity)
                        continue;

                    float setMax = mod.EvaluateSetMax(pawn);
                    if (setMax < cap)
                        cap = setMax;
                }
            }

            if (ModsConfig.BiotechActive && pawn.genes != null)
            {
                List<Gene> genes = pawn.genes.GenesListForReading;
                for (int i = 0; i < genes.Count; i++)
                {
                    Gene gene = genes[i];
                    if (!gene.Active)
                        continue;

                    List<PawnCapacityModifier> capMods = gene.def.capMods;
                    if (capMods == null)
                        continue;

                    for (int j = 0; j < capMods.Count; j++)
                    {
                        PawnCapacityModifier mod = capMods[j];
                        if (mod.capacity != capacity)
                            continue;

                        float setMax = mod.EvaluateSetMax(pawn);
                        if (setMax < cap)
                            cap = setMax;
                    }
                }
            }

            return cap;
        }
    }

    /// <summary>健康面板的影响因子条目：说明移动能力被拐杖抬到下限。</summary>
    public class CapacityImpactorCane : PawnCapacityUtility.CapacityImpactor
    {
        /// <summary>显示名取 Keyed 翻译（LT.Cane.Impactor）。</summary>
        public override string Readable(Pawn pawn) => "LT.Cane.Impactor".Translate();
    }
}
