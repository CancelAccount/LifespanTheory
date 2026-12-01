using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 在社交卡「恋爱可能性」tooltip 末尾追加相对生命周期与等效年龄差距。
    /// 原版 RomanceFactors 只列出各因子倍率，不交代折算后的年龄信息；
    /// 调用点见 RimWorld/SocialCardUtility.cs#L1083（RomanceExplanation）。
    /// </summary>
    [HarmonyPatch(typeof(InteractionWorker_RomanceAttempt), nameof(InteractionWorker_RomanceAttempt.RomanceFactors))]
    public static class Patch_RomanceFactors
    {
        /// <summary>追加「两人等效年龄 + 差距」一行；仅在本 mod 生效且双方均受支持时显示。</summary>
        public static void Postfix(Pawn romancer, Pawn romanceTarget, ref string __result)
        {
            if (!RAMod.Settings.enabled || __result == null)
                return;

            if (romancer == null || romanceTarget == null)
                return;

            if (!RAAgeScaleUtility.IsSupported(romancer) || !RAAgeScaleUtility.IsSupported(romanceTarget))
                return;

            float romancerAge = RAAgeScaleUtility.EquivalentAge(romancer);
            float targetAge = RAAgeScaleUtility.EquivalentAge(romanceTarget);
            string line = "RA.RomanceFactors.EquivalentAge".Translate(
                romancer.LabelShort,
                romancerAge.ToString("0.0"),
                romanceTarget.LabelShort,
                targetAge.ToString("0.0"),
                Mathf.Abs(romancerAge - targetAge).ToString("0.0"));

            __result = __result.TrimEnd('\r', '\n') + System.Environment.NewLine + " - " + line;
        }
    }
}
