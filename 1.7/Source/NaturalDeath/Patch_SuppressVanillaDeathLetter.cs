using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终时压掉原版的死亡信封（D70）：原版 `LetterDefOf.Death` 与本 mod 的善终 Letter 内容重复，
    /// 且语气偏负面；善终是「寿终正寝」，只需本 mod 的中性 Letter 说明死因。
    /// 只拦这一封：文化 / 任务等其它信封不动。
    /// </summary>
    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
        new Type[]
        {
            typeof(TaggedString), typeof(TaggedString), typeof(LetterDef), typeof(LookTargets),
            typeof(Faction), typeof(Quest), typeof(List<ThingDef>), typeof(string), typeof(int), typeof(bool)
        })]
    public static class Patch_SuppressVanillaDeathLetter
    {
        /// <summary>死者带善终死因 Hediff 时跳过原版死亡信封；其余一律放行。</summary>
        public static bool Prefix(LetterDef textLetterDef, LookTargets lookTargets)
        {
            if (textLetterDef != LetterDefOf.Death)
                return true;

            Pawn? pawn = lookTargets?.TryGetPrimaryTarget().Thing as Pawn;
            return !LTNaturalDeath.IsNaturalDeathVictim(pawn);
        }
    }
}
