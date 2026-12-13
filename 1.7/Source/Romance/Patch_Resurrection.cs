using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 复活清理（D25 补充）：复活机械液、死亡回避、灵能复活等路径最终都会调用
    /// ResurrectionUtility.TryResurrect；成功后立即移除双方的丧偶记忆并重算衰老状态。
    /// </summary>
    [HarmonyPatch(typeof(ResurrectionUtility), nameof(ResurrectionUtility.TryResurrect))]
    public static class Patch_ResurrectionUtility_TryResurrect
    {
        /// <summary>复活成功后清理丧偶记忆；失败时原方法返回 false，不做处理。</summary>
        public static void Postfix(Pawn pawn, bool __result)
        {
            if (!__result)
                return;

            LTMarriageNarrative.ReconcileAfterResurrection(pawn);
        }
    }
}
