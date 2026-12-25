using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 成长时刻与成长点（D132）：
    /// - TryChildGrowthMoment：命中外星只认 M1 / M2 / M3，原版 7 / 10 / 13 岁返回 0；
    /// - TrySimulateGrowthPoints：命中外星按缩放节点与现实天数模拟；
    /// - GrowthPointsFactor：命中外星 0.75 门槛从 &lt; 7 改为 &lt; M1；
    /// - BirthdayBiological：命中外星先刷新生命阶段，保证缩放后的生日边界与 flag2 顺序正确。
    /// </summary>
    public static class Patch_AlienGrowthMoment
    {
        /// <summary>Pawn_AgeTracker.pawn 为 private 字段（#L19），以只读委托访问。</summary>
        private static readonly AccessTools.FieldRef<Pawn_AgeTracker, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Pawn_AgeTracker, Pawn>("pawn");

        /// <summary>原版私有方法 RecalculateLifeStageIndex（#L538），生日前刷新阶段时调用。</summary>
        private static readonly MethodInfo RecalculateLifeStageMethod =
            AccessTools.Method(typeof(Pawn_AgeTracker), "RecalculateLifeStageIndex");

        /// <summary>
        /// 成长时刻判定：命中外星在 birthdayAge 为 M1 / M2 / M3 时按当前成长评级计算选项与热情增量，
        /// 其他年龄返回全 0；未命中外星继续执行原版逻辑。
        /// </summary>
        [HarmonyPatch(typeof(Pawn_AgeTracker), nameof(Pawn_AgeTracker.TryChildGrowthMoment))]
        public static class Patch_TryChildGrowthMoment
        {
            /// <summary>前缀：命中外星直接产出结果并跳过原版（原版只认 7 / 10 / 13）。</summary>
            public static bool Prefix(Pawn_AgeTracker __instance, int birthdayAge,
                ref int newPassionOptions, ref int newTraitOptions, ref int passionGainsCount)
            {
                Pawn pawn = PawnRef(__instance);
                if (!LTGrowthUtility.TryGetNodes(pawn, out _))
                    return true;

                newPassionOptions = 0;
                newTraitOptions = 0;
                passionGainsCount = 0;

                if (!ModsConfig.BiotechActive)
                    return false;
                if (!LTGrowthUtility.IsGrowthMomentAge(pawn, birthdayAge))
                    return false;

                int growthTier = __instance.GrowthTier;
                newPassionOptions = GrowthUtility.GrowthTiers[growthTier].passionChoices;
                newTraitOptions = GrowthUtility.GrowthTiers[growthTier].traitChoices;

                int upgradablePassions = 0;
                if (pawn.skills?.skills != null)
                {
                    for (int i = 0; i < pawn.skills.skills.Count; i++)
                    {
                        if ((int)pawn.skills.skills[i].passion < 2)
                            upgradablePassions++;
                    }
                }
                passionGainsCount = Mathf.Min(upgradablePassions, GrowthUtility.GrowthTiers[growthTier].PassionGainFor(pawn));
                return false;
            }
        }

        /// <summary>成长点模拟：命中外星按缩放节点与现实天数模拟，跳过原版。</summary>
        [HarmonyPatch(typeof(Pawn_AgeTracker), nameof(Pawn_AgeTracker.TrySimulateGrowthPoints))]
        public static class Patch_TrySimulateGrowthPoints
        {
            /// <summary>前缀：命中外星执行 07 模拟实现并跳过原版。</summary>
            public static bool Prefix(Pawn_AgeTracker __instance)
            {
                Pawn pawn = PawnRef(__instance);
                if (!LTGrowthUtility.TryGetNodes(pawn, out LTGrowthUtility.GrowthNodes nodes))
                    return true;

                LTGrowthUtility.SimulateGrowthPoints(__instance, pawn, nodes);
                return false;
            }
        }

        /// <summary>成长点系数：命中外星把 0.75 门槛从原版 &lt; 7 改为 &lt; M1。</summary>
        [HarmonyPatch(typeof(Pawn_AgeTracker), "GrowthPointsFactor", MethodType.Getter)]
        public static class Patch_GrowthPointsFactor
        {
            /// <summary>后缀：命中外星按 M1 阈值覆盖原版系数。</summary>
            public static void Postfix(Pawn_AgeTracker __instance, ref float __result)
            {
                Pawn pawn = PawnRef(__instance);
                if (!LTGrowthUtility.TryGetNodes(pawn, out _))
                    return;

                __result = LTGrowthUtility.GrowthPointsFactorFor(pawn, __result);
            }
        }

        /// <summary>
        /// 生日刷新：命中外星在生日逻辑执行前先调用一次 RecalculateLifeStageIndex。
        /// 缩放后的生物年边界不再与 240 tick 检查对齐，若阶段停留在上一阶段，
        /// 原版 flag2（Child 发育阶段 &amp;&amp; birthdayAge == CurLifeStageRace.minAge）会误判并生成多余成长信。
        /// </summary>
        [HarmonyPatch(typeof(Pawn_AgeTracker), "BirthdayBiological")]
        public static class Patch_BirthdayLifeStageRefresh
        {
            /// <summary>前缀：命中外星刷新阶段后继续执行原版生日逻辑。</summary>
            public static bool Prefix(Pawn_AgeTracker __instance)
            {
                Pawn pawn = PawnRef(__instance);
                if (!LTGrowthUtility.TryGetNodes(pawn, out _))
                    return true;

                if (RecalculateLifeStageMethod != null)
                    RecalculateLifeStageMethod.Invoke(__instance, null);
                return true;
            }
        }
    }
}
