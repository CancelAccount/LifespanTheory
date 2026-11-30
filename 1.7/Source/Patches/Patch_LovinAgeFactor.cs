using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RomanceAgePatch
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
        public static void Postfix(Pawn_RelationsTracker __instance, Pawn otherPawn, ref float __result)
        {
            if (!RAMod.Settings.enabled)
                return;

            Pawn self = RAPawnAccess.Owner(__instance);
            if (self == null || otherPawn == null)
                return;

            // 兼容排除：机械体 / 非有机体 / 米莉安系列交由其专用 mod 处理（D17）。
            if (!RAAgeScaleUtility.IsSupported(self) || !RAAgeScaleUtility.IsSupported(otherPawn))
                return;

            float eqSelf = RAAgeScaleUtility.EquivalentAge(self);
            float eqOther = RAAgeScaleUtility.EquivalentAge(otherPawn);

            // 成长因子起点随门控模式切换：默认 16（原版），放行模式前移至 13（D14）。
            float rampStart = RAMod.Settings.allowMinorRomance
                ? RAConstants.UnlockMinorGate
                : RAConstants.VanillaMinorGate;

            float window;
            if (self.gender == Gender.Male)
            {
                window = GenMath.FlatHill(
                    RAConstants.AgeFactorFloor,
                    eqSelf + RAConstants.MaleMinOffset,
                    eqSelf + RAConstants.MaleLowerOffset,
                    eqSelf + RAConstants.MaleUpperOffset,
                    eqSelf + RAConstants.MaleMaxOffset,
                    RAConstants.AgeFactorFloor,
                    eqOther);
            }
            else if (self.gender == Gender.Female)
            {
                window = GenMath.FlatHill(
                    RAConstants.AgeFactorFloor,
                    eqSelf + RAConstants.FemaleMinOffset,
                    eqSelf + RAConstants.FemaleLowerOffset,
                    eqSelf + RAConstants.FemaleUpperOffset,
                    eqSelf + RAConstants.FemaleMaxOffset,
                    RAConstants.AgeFactorFloor,
                    eqOther);
            }
            else
            {
                // 原版对无性别者不套窗口，num 保持 1。
                window = 1f;
            }

            float selfRamp = Mathf.InverseLerp(rampStart, RAConstants.RampEnd, eqSelf);
            float otherRamp = Mathf.InverseLerp(rampStart, RAConstants.RampEnd, eqOther);
            __result = window * selfRamp * otherRamp;
        }
    }
}
