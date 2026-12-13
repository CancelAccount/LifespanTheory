using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 寿命差婚礼（D23）：原版 Married 在一次调用里给双方各发 GotMarried（+40，30 天），
    /// 本补丁在同一处按有效寿命长短追加 ShortLived / LongLived（各 +10），并补检衰老记忆。
    /// </summary>
    [HarmonyPatch(typeof(MarriageCeremonyUtility), nameof(MarriageCeremonyUtility.Married))]
    public static class Patch_MarriageCeremony_Married
    {
        /// <summary>婚礼完成后追加寿命差婚礼记忆，并同步双方的衰老三态。</summary>
        public static void Postfix(Pawn firstPawn, Pawn secondPawn)
        {
            if (firstPawn == null || secondPawn == null)
                return;

            LTMarriageNarrative.GiveWeddingThoughts(firstPawn, secondPawn);
            LTMarriageNarrative.ReconcileAgingThoughts(firstPawn, secondPawn);
        }
    }

    /// <summary>
    /// 离婚清理：原版 RemoveGotMarriedThoughts 只移除 GotMarried / HoneymoonPhase，
    /// 本补丁同步移除婚礼与衰老记忆，避免离婚后残留新婚加成或衰老叙事。
    /// </summary>
    [HarmonyPatch(typeof(SpouseRelationUtility), nameof(SpouseRelationUtility.RemoveGotMarriedThoughts))]
    public static class Patch_SpouseRelationUtility_RemoveGotMarriedThoughts
    {
        /// <summary>
        /// 移除双方身上针对彼此的婚礼记忆，并重算衰老记忆。
        /// 只处理这一对，多配偶下不会影响与其它配偶的叙事。
        /// </summary>
        public static void Postfix(Pawn initiator, Pawn recipient)
        {
            LTMarriageNarrative.RemoveWeddingThoughts(initiator, recipient);
            LTMarriageNarrative.ReconcileAgingThoughts(initiator);
            LTMarriageNarrative.ReconcileAgingThoughts(recipient);
        }
    }
}
