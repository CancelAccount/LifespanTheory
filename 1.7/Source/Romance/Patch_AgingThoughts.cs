using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 衰老记忆周期同步（D24）：Need_Mood.NeedInterval 每 150 tick 执行一次，
    /// 覆盖年龄逆转、生体塑形、不老基因、设置阈值调整等非生日变化。
    /// </summary>
    [HarmonyPatch(typeof(Need_Mood), nameof(Need_Mood.NeedInterval))]
    public static class Patch_NeedMood_Aging
    {
        /// <summary>Need.pawn 为 protected 字段，通过 FieldRef 只读访问。</summary>
        private static readonly AccessTools.FieldRef<Need, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Need, Pawn>("pawn");

        /// <summary>每次需求间隔结束时重新评估衰老状态，并兜底清理已复活配偶的丧偶记忆。</summary>
        public static void Postfix(Need_Mood __instance)
        {
            Pawn pawn = PawnRef(__instance);
            LTMarriageNarrative.ReconcileAgingThoughts(pawn);
            LTMarriageNarrative.ReconcileWidowThoughts(pawn);
        }
    }

    /// <summary>
    /// 衰老记忆即时同步：生日当天重新评估，避免最长 150 tick 的延迟。
    /// 原方法为 private（Pawn_AgeTracker 的 BirthdayBiological），通过 AccessTools 定位。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_AgeTracker_BirthdayBiological
    {
        /// <summary>Pawn_AgeTracker.pawn 为 private 字段，通过 FieldRef 只读访问。</summary>
        private static readonly AccessTools.FieldRef<Pawn_AgeTracker, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Pawn_AgeTracker, Pawn>("pawn");

        /// <summary>定位私有的生日方法。</summary>
        public static System.Reflection.MethodBase TargetMethod()
            => AccessTools.Method(typeof(Pawn_AgeTracker), "BirthdayBiological");

        /// <summary>生日结束后立即同步衰老状态。</summary>
        public static void Postfix(Pawn_AgeTracker __instance)
        {
            LTMarriageNarrative.ReconcileAgingThoughts(PawnRef(__instance));
        }
    }
}
