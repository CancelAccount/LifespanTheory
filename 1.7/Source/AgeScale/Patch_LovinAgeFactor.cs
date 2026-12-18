using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// postfix 覆盖原版 LovinAgeFactor：用等效年龄重放原版的性别偏好窗口与成长因子。
    /// 原方法见 RimWorld/Pawn_RelationsTracker.cs#L703-L727。
    /// patch 一处即同时覆盖求偶计算链（#L680）与社交卡 tooltip（InteractionWorker_RomanceAttempt#L143）。
    /// </summary>
    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.LovinAgeFactor))]
    public static class Patch_LovinAgeFactor
    {
        /// <summary>用等效年龄替换绝对年龄后，按原版公式重算年龄因子。</summary>
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(Pawn_RelationsTracker __instance, Pawn otherPawn, ref float __result)
        {
            if (!LTMod.ScaleEnabled)
                return;

            Pawn self = LTPawnAccess.Owner(__instance);
            if (self == null || otherPawn == null)
                return;

            // 兼容排除：机械体 / 非有机体 / 米莉安系列交由其专用 mod 处理（D17）。
            if (!LTAgeScaleUtility.IsSupported(self) || !LTAgeScaleUtility.IsSupported(otherPawn))
                return;

            float eqSelf = LTAgeScaleUtility.EquivalentAge(self);
            float eqOther = LTAgeScaleUtility.EquivalentAge(otherPawn);

            // 成长因子起点随门控模式切换：默认 16（原版），放行模式前移至 13（D14）。
            float rampStart = LTMod.Settings.allowMinorRomance
                ? LTConstants.UnlockMinorGate
                : LTConstants.VanillaMinorGate;

            float window;
            if (self.gender == Gender.Male)
            {
                window = GenMath.FlatHill(
                    LTConstants.AgeFactorFloor,
                    eqSelf + LTConstants.MaleMinOffset,
                    eqSelf + LTConstants.MaleLowerOffset,
                    eqSelf + LTConstants.MaleUpperOffset,
                    eqSelf + LTConstants.MaleMaxOffset,
                    LTConstants.AgeFactorFloor,
                    eqOther);
            }
            else if (self.gender == Gender.Female)
            {
                window = GenMath.FlatHill(
                    LTConstants.AgeFactorFloor,
                    eqSelf + LTConstants.FemaleMinOffset,
                    eqSelf + LTConstants.FemaleLowerOffset,
                    eqSelf + LTConstants.FemaleUpperOffset,
                    eqSelf + LTConstants.FemaleMaxOffset,
                    LTConstants.AgeFactorFloor,
                    eqOther);
            }
            else
            {
                // 原版对无性别者不套窗口，num 保持 1。
                window = 1f;
            }

            float selfRamp = Mathf.InverseLerp(rampStart, LTConstants.RampEnd, eqSelf);
            float otherRamp = Mathf.InverseLerp(rampStart, LTConstants.RampEnd, eqOther);
            __result = window * selfRamp * otherRamp;
        }
    }
}
