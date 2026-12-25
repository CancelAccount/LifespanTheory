using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 成长速率（D132）：postfix 覆盖原版 Pawn_AgeTracker.BiologicalTicksPerTick。
    /// 命中外星且生物年龄小于成年锚、未在成长舱时，按 (Scale × R(bio / Scale)) / R(bio) 比例换算，
    /// 使等效年龄按原版儿童 / 青年速率曲线推进；以比例保留基因因子与其他 mod 的乘性修改。
    /// 原属性见 Verse/Pawn_AgeTracker.cs#L236-L268。
    /// </summary>
    [HarmonyPatch(typeof(Pawn_AgeTracker), nameof(Pawn_AgeTracker.BiologicalTicksPerTick), MethodType.Getter)]
    public static class Patch_AlienGrowthRate
    {
        /// <summary>Pawn_AgeTracker.pawn 为 private 字段（#L19），以只读委托访问。</summary>
        private static readonly AccessTools.FieldRef<Pawn_AgeTracker, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Pawn_AgeTracker, Pawn>("pawn");

        /// <summary>命中外星时按等效年龄包络换算速率；其余种族保持原版结果。</summary>
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn_AgeTracker __instance, ref float __result)
        {
            Pawn pawn = PawnRef(__instance);
            if (!LTGrowthUtility.TryGetNodes(pawn, out LTGrowthUtility.GrowthNodes nodes))
                return;

            __result = LTGrowthUtility.AdjustBiologicalTicksPerTick(pawn, __instance, nodes, __result);
        }
    }
}
