using Verse;

namespace LifespanTheory
{
    /// <summary>老年病公共工具：回忆磨损绝对年龄门槛（D155）。风湿的护理减半由 Hediff_LTRheumatism 自身处理（D157）。</summary>
    public static class LTOldAgeDiseaseUtility
    {
        /// <summary>判断 HediffDef 是否为回忆磨损。</summary>
        public static bool IsMemoryWear(HediffDef? def)
        {
            return def != null && def.defName == LTConstants.MemoryWearHediffDefName;
        }

        /// <summary>回忆磨损绝对年龄门槛：生理年龄 ≥150 年（相对年龄 0.70 由生日曲线控制）。</summary>
        public static bool MeetsMemoryWearAbsoluteAge(float absoluteAgeYears)
        {
            return absoluteAgeYears >= LTConstants.MemoryWearMinAbsoluteAgeYears;
        }

        /// <summary>判断 pawn 当前生理年龄是否达到回忆磨损绝对年龄门槛。</summary>
        public static bool MeetsMemoryWearAbsoluteAge(Pawn? pawn)
        {
            return pawn?.ageTracker != null && MeetsMemoryWearAbsoluteAge(pawn.ageTracker.AgeBiologicalYearsFloat);
        }
    }
}
