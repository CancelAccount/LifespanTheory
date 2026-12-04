using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 丧偶叙事（D25）：原版先给存活方发放 MyHusbandDied / MyWifeDied（-20，30 天），
    /// 本补丁再按「谁先走」追加对应方向的 -5 记忆，并移除双方的衰老记忆。
    /// </summary>
    [HarmonyPatch(typeof(PawnDiedOrDownedThoughtsUtility), "TryGiveThoughts",
        new Type[] { typeof(Pawn), typeof(DamageInfo?), typeof(PawnDiedOrDownedThoughtsKind) })]
    public static class Patch_SpouseDeath
    {
        /// <summary>仅在游戏进行中、非生成态、且确实死亡时处理。</summary>
        public static void Postfix(Pawn victim, PawnDiedOrDownedThoughtsKind thoughtsKind)
        {
            if (thoughtsKind != PawnDiedOrDownedThoughtsKind.Died)
                return;
            if (Current.ProgramState != ProgramState.Playing)
                return;
            if (PawnGenerator.IsBeingGenerated(victim))
                return;

            Pawn? spouse = LTMarriageNarrative.GetSpouse(victim);
            if (spouse == null)
                return;

            LTMarriageNarrative.GiveSpouseDiedThought(victim, spouse);
            LTMarriageNarrative.RemoveAllAgingThoughts(spouse);
            LTMarriageNarrative.RemoveAllAgingThoughts(victim);
        }
    }
}
