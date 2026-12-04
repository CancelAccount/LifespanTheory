using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// postfix 补回被原版两道硬门拦掉的求偶机会：
    /// 1. 绝对 16 岁未成年门 → 改按等效年龄判定；
    /// 2. 跨物种门（def 不等即 0）→ 仅放行双方均为 Humanlike 的组合，并乘跨种族系数。
    /// 仅当原结果为 0 时介入，非 0 结果完全保持原版。
    /// 原方法见 RimWorld/Pawn_RelationsTracker.cs#L649-L681。
    /// </summary>
    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.SecondaryLovinChanceFactor))]
    public static class Patch_SecondaryLovinChanceFactor
    {
        /// <summary>识别并放行「仅因绝对年龄门或 Humanlike 跨物种门被拦」的合法组合。</summary>
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn_RelationsTracker __instance, Pawn otherPawn, ref float __result)
        {
            if (!LTMod.Settings.enabled || __result > 0f)
                return;

            Pawn self = LTPawnAccess.Owner(__instance);
            if (self == null || otherPawn == null || self == otherPawn)
                return;

            // 兼容排除：机械体 / 非有机体 / 米莉安系列交由其专用 mod 处理（D17）。
            if (!LTAgeScaleUtility.IsSupported(self) || !LTAgeScaleUtility.IsSupported(otherPawn))
                return;

            bool sameSpecies = self.def == otherPawn.def;
            // 跨物种只放行双方均为 Humanlike 的组合（D15），其余保持原版 0。
            if (!sameSpecies && !(self.RaceProps.Humanlike && otherPawn.RaceProps.Humanlike))
                return;

            bool blockedByMinorGate =
                self.ageTracker.AgeBiologicalYearsFloat < LTConstants.VanillaMinorGate ||
                otherPawn.ageTracker.AgeBiologicalYearsFloat < LTConstants.VanillaMinorGate;
            // 同族且双方均已成年：0 来自成长因子或性取向，无需重算，保持原版。
            if (sameSpecies && !blockedByMinorGate)
                return;

            // 性取向在未成年门之前判定，被性取向拦掉的不救。
            if (!PassesOrientation(self, otherPawn))
                return;

            // D13：无论是否放行，Baby / Child 阶段一律不参与恋爱。
            if (LTAgeScaleUtility.IsJuvenile(self) || LTAgeScaleUtility.IsJuvenile(otherPawn))
                return;

            float gate = LTMod.Settings.allowMinorRomance
                ? LTConstants.UnlockMinorGate
                : LTConstants.VanillaMinorGate;
            if (LTAgeScaleUtility.EquivalentAge(self) < gate ||
                LTAgeScaleUtility.EquivalentAge(otherPawn) < gate)
                return;

            float factor = self.relations.LovinAgeFactor(otherPawn) * self.relations.PrettinessFactor(otherPawn);
            if (!sameSpecies)
                factor *= Mathf.Clamp(LTMod.Settings.crossSpeciesFactor, LTConstants.MinCrossSpeciesFactor, 1f);
            __result = factor;
        }

        /// <summary>复刻原版性取向过滤（Pawn_RelationsTracker#L655-L675）。</summary>
        private static bool PassesOrientation(Pawn self, Pawn other)
        {
            if (self.story == null || self.story.traits == null)
                return true;

            if (self.story.traits.HasTrait(TraitDefOf.Asexual))
                return false;

            if (!self.story.traits.HasTrait(TraitDefOf.Bisexual))
            {
                if (self.story.traits.HasTrait(TraitDefOf.Gay))
                    return other.gender == self.gender;
                return other.gender != self.gender;
            }
            return true;
        }
    }
}
