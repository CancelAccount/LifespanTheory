using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 成长条 UI：
    /// - Pawn.GetGizmos postfix：命中外星在 13 ≤ 年龄 &lt; M3 且仍为 Child 时补挂 Gizmo_GrowthTier
    ///   （原版显示条件仅 AgeBiologicalYears &lt; 13 &amp;&amp; Child）；
    /// - Gizmo_GrowthTier.GrowthTierTooltip prefix：命中外星按 M1 / M2 / M3 显示下次成长时刻，截止 M3。
    /// </summary>
    public static class Patch_AlienGrowthGizmo
    {
        /// <summary>GrowthTierTooltip 为私有方法，按名称反射缓存；child 字段用于取回绑定 pawn。</summary>
        private static readonly AccessTools.FieldRef<Gizmo_GrowthTier, Pawn> ChildRef =
            AccessTools.FieldRefAccess<Gizmo_GrowthTier, Pawn>("child");

        /// <summary>包装 Pawn.GetGizmos 返回的可枚举，在命中外星缺少成长条的年龄区间追加一个原生 Gizmo。</summary>
        [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
        public static class Patch_GetGizmosAppend
        {
            /// <summary>后缀：仅命中外星时延迟包装结果，其他 pawn 保持原枚举。</summary>
            public static void Postfix(Pawn __instance, ref IEnumerable<Gizmo> __result)
            {
                if (!LTGrowthUtility.TryGetNodes(__instance, out LTGrowthUtility.GrowthNodes nodes))
                    return;

                __result = AppendGizmo(__instance, nodes, __result);
            }

            /// <summary>延迟枚举原结果并在满足 07 追加条件时补挂 Gizmo_GrowthTier。</summary>
            private static IEnumerable<Gizmo> AppendGizmo(Pawn pawn, LTGrowthUtility.GrowthNodes nodes, IEnumerable<Gizmo> original)
            {
                foreach (Gizmo gizmo in original)
                    yield return gizmo;

                if (LTGrowthUtility.ShouldAppendGrowthGizmo(pawn, nodes))
                    yield return new Gizmo_GrowthTier(pawn);
            }
        }

        /// <summary>成长条 tooltip：命中外星按缩放节点重算「下次成长时刻」并复用原版其余文案。</summary>
        [HarmonyPatch(typeof(Gizmo_GrowthTier), "GrowthTierTooltip")]
        public static class Patch_GrowthTierTooltip
        {
            /// <summary>前缀：命中外星直接构造 tooltip 并跳过原版；其余 pawn 执行原版。</summary>
            public static bool Prefix(Gizmo_GrowthTier __instance, int tier, ref string __result)
            {
                Pawn child = ChildRef(__instance);
                if (!LTGrowthUtility.TryGetNodes(child, out LTGrowthUtility.GrowthNodes nodes))
                    return true;

                __result = BuildTooltip(child, nodes, tier);
                return false;
            }

            /// <summary>复制原版 tooltip 文案结构，仅把下次成长时刻与截止年龄换成 07 节点。</summary>
            private static string BuildTooltip(Pawn child, LTGrowthUtility.GrowthNodes nodes, int tier)
            {
                TaggedString taggedString = ("StatsReport_GrowthTier".Translate() + ": ").AsTipTitle() + tier + "\n"
                    + "StatsReport_GrowthTierDesc".Translate().Colorize(ColoredText.SubtleGrayColor) + "\n\n";
                if (child.ageTracker.AtMaxGrowthTier)
                {
                    taggedString += ("MaxTier".Translate() + ": ").AsTipTitle() + "MaxTierDesc".Translate(child.Named("PAWN"));
                }
                else
                {
                    taggedString += ("ProgressToNextGrowthTier".Translate() + ": ").AsTipTitle()
                        + Mathf.FloorToInt(child.ageTracker.growthPoints) + " / "
                        + GrowthUtility.GrowthTiers[tier + 1].pointsRequirement;
                    if (child.ageTracker.canGainGrowthPoints)
                    {
                        taggedString += $" (+{"PerDay".Translate(child.ageTracker.GrowthPointsPerDay.ToStringByStyle(ToStringStyle.FloatMaxTwo))})";
                    }
                }
                if (child.ageTracker.AgeBiologicalYears < nodes.Moment3Age)
                {
                    int next = LTGrowthUtility.NextGrowthMomentAge(child);
                    taggedString += "\n\n" + ("NextGrowthMomentAt".Translate() + ": ").AsTipTitle() + next;
                }
                GrowthUtility.GrowthTier growthTier = GrowthUtility.GrowthTiers[tier];
                taggedString += "\n\n" + ("ThisGrowthTier".Translate(tier) + ":").AsTipTitle();
                if (growthTier.passionGainsRange.TrueMax > 0)
                {
                    taggedString += "\n  - " + "NumPassionsFromOptions".Translate(growthTier.passionGainsRange.ToString(), growthTier.passionChoices);
                }
                taggedString += "\n  - " + "NumTraitsFromOptions".Translate(growthTier.traitGains, growthTier.traitChoices);
                if (!child.ageTracker.AtMaxGrowthTier)
                {
                    GrowthUtility.GrowthTier nextTier = GrowthUtility.GrowthTiers[tier + 1];
                    taggedString += "\n\n" + ("NextGrowthTier".Translate(tier + 1) + ":").AsTipTitle();
                    if (nextTier.passionGainsRange.TrueMax > 0)
                    {
                        taggedString += "\n  - " + "NumPassionsFromOptions".Translate(nextTier.passionGainsRange.ToString(), nextTier.passionChoices);
                    }
                    taggedString += "\n  - " + "NumTraitsFromOptions".Translate(nextTier.traitGains, nextTier.traitChoices);
                }
                return taggedString.Resolve();
            }
        }
    }
}
