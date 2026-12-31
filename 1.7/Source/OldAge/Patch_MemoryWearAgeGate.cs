using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// D155：回忆磨损双阈值中的绝对年龄门槛。HediffGiver_Birthday 的曲线只能表达
    /// “年龄 / 有效寿命”的相对比例，这里在应用与生成模拟两个入口统一过滤生理年龄 &lt; 150 的情况。
    /// </summary>
    [HarmonyPatch(typeof(HediffGiver), nameof(HediffGiver.TryApply))]
    public static class Patch_MemoryWearTryApplyAgeGate
    {
        public static bool Prefix(HediffGiver __instance, Pawn pawn, ref bool __result)
        {
            if (!LTOldAgeDiseaseUtility.IsMemoryWear(__instance?.hediff))
                return true;
            if (LTOldAgeDiseaseUtility.MeetsMemoryWearAbsoluteAge(pawn))
                return true;
            __result = false;
            return false;
        }
    }

    /// <summary>D155：生成老人时模拟“某岁获得”同样要求该绝对年龄 ≥150，避免高龄生成绕过门槛。</summary>
    [HarmonyPatch(typeof(HediffGiver_Birthday), nameof(HediffGiver_Birthday.TryApplyAndSimulateSeverityChange))]
    public static class Patch_MemoryWearSimulationAgeGate
    {
        public static bool Prefix(HediffGiver_Birthday __instance, Pawn pawn, float gotAtAge)
        {
            if (!LTOldAgeDiseaseUtility.IsMemoryWear(__instance?.hediff))
                return true;
            if (!LTOldAgeDiseaseUtility.MeetsMemoryWearAbsoluteAge(pawn))
                return false;
            return LTOldAgeDiseaseUtility.MeetsMemoryWearAbsoluteAge(gotAtAge);
        }
    }
}
