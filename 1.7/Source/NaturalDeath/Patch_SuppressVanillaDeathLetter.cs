using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终时压掉原版的死亡信封（D70）：原版 `LetterDefOf.Death` 与本 mod 的善终 Letter 内容重复，
    /// 且语气偏负面；善终是「寿终正寝」，只需本 mod 的中性 Letter 说明死因。
    /// 只拦这一封：文化 / 任务等其它信封不动。
    /// prefix 挂在终结重载 ReceiveLetter(Letter, string, int, bool) 上：10 参 / 6 参重载都会转发到此，
    /// 因此同时覆盖全部重载路径与直接构造 ChoiceLetter 的调用方。
    /// </summary>
    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
        new Type[] { typeof(Letter), typeof(string), typeof(int), typeof(bool) })]
    public static class Patch_SuppressVanillaDeathLetter
    {
        /// <summary>死者带善终死因 Hediff 时跳过原版死亡信封；其余一律放行。</summary>
        public static bool Prefix(Letter let)
        {
            if (let?.def != LetterDefOf.Death)
                return true;

            Pawn? pawn = let.lookTargets?.TryGetPrimaryTarget().Thing as Pawn;
            return !LTNaturalDeath.IsNaturalDeathVictim(pawn);
        }
    }
}
