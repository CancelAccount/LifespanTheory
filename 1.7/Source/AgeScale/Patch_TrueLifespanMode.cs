using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// postfix 覆盖原版 Pawn_AgeTracker.AdultAgingMultiplier：寿命论倍率（D28）大于 1 倍时，
    /// 达到种族青年起点（07 成长节点 M3：米莉拉 60、人类 13）的殖民者 / 囚犯 / 奴隶衰老倍率覆盖为设置倍率。
    /// 原属性见 RimWorld/Pawn_AgeTracker.cs#L271；基因因子由原版 BiologicalTicksPerTick 在其后相乘。
    /// </summary>
    [HarmonyPatch(typeof(Pawn_AgeTracker), nameof(Pawn_AgeTracker.AdultAgingMultiplier), MethodType.Getter)]
    public static class Patch_TrueLifespanMode
    {
        /// <summary>Pawn_AgeTracker.pawn 为 private 字段（#L19），以只读委托访问。</summary>
        private static readonly AccessTools.FieldRef<Pawn_AgeTracker, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Pawn_AgeTracker, Pawn>("pawn");

        /// <summary>
        /// 是否命中寿命论倍率的作用对象：Humanlike，身份为殖民者 / 囚犯 / 奴隶，
        /// 且生物年龄已达到种族青年起点（`LTAgeScaleUtility.YouthStartAge`，07 节点 M3）。
        /// </summary>
        private static bool IsEligible(Pawn pawn)
        {
            if (!pawn.RaceProps.Humanlike)
                return false;

            if (!pawn.IsColonist && !pawn.IsPrisonerOfColony && !pawn.IsSlaveOfColony)
                return false;

            return pawn.ageTracker.AgeBiologicalYearsFloat >= LTAgeScaleUtility.YouthStartAge(pawn);
        }

        /// <summary>
        /// 倍率大于 1 且命中对象时，将 Adult 端衰老倍率覆盖为设置倍率；1 倍不介入。
        /// 未到青年起点保留原版难度值，避免 11–13 岁插值段提前加速，也不改写难度设置。
        /// </summary>
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn_AgeTracker __instance, ref float __result)
        {
            float multiplier = LTMod.TrueLifespanMultiplier;
            if (multiplier <= LTConstants.MinTrueLifespanMultiplier)
                return;

            Pawn pawn = PawnRef(__instance);
            if (pawn == null || !IsEligible(pawn))
                return;

            __result = multiplier;
        }
    }
}
