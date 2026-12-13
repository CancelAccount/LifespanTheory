using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终死因的复活清理（D59）：复活机械液、死亡回避、灵能复活等路径最终都会调用
    /// ResurrectionUtility.TryResurrect；成功后移除善终死因 Hediff。
    /// 不清理的话，复活的 pawn 身上会一直留着死因，后续任何死亡都会被 IsNaturalDeathVictim 误判为善终
    /// （心情替换与死因都会错），所以这一步是功能必需而非纯显示问题。
    /// </summary>
    [HarmonyPatch(typeof(ResurrectionUtility), nameof(ResurrectionUtility.TryResurrect))]
    public static class Patch_NaturalDeathResurrection
    {
        /// <summary>复活成功后移除死因 Hediff；失败时原方法返回 false，不做处理。</summary>
        public static void Postfix(Pawn pawn, bool __result)
        {
            if (!__result || pawn?.health == null)
                return;

            HediffDef? def = DefDatabase<HediffDef>.GetNamedSilentFail(LTConstants.NaturalDeathHediffDefName);
            if (def == null)
                return;

            // GetFirstHediffOfDef 默认不要求可见；隐藏 Hediff 仍能取到。
            Hediff? hediff = pawn.health.hediffSet.GetFirstHediffOfDef(def);
            if (hediff == null)
                return;

            pawn.health.RemoveHediff(hediff);
            LTLogger.Debug(LTLogModule.NaturalDeath, "复活清理：已移除善终死因 Hediff：" + pawn.LabelShort);
        }
    }
}
