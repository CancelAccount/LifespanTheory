using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace LifespanTheory
{
    /// <summary>养老任务公共工具（partial）：老年病死因判定与相对年龄老年伤 / 生日病生成（D58 / D95）。</summary>
    public static partial class LTRetirementUtility
    {
        // ================= 老年病与相对年龄生成（D58 / D95） =================

        /// <summary>死因 def 是否属于该种族的 HediffGiver_Birthday 集合（D58）。</summary>
        public static bool IsOldAgeDiseaseCulprit(Pawn pawn, HediffDef? culpritDef)
        {
            if (pawn == null || culpritDef == null)
                return false;
            List<HediffGiverSetDef>? sets = pawn.RaceProps.hediffGiverSets;
            if (sets == null)
                return false;

            for (int i = 0; i < sets.Count; i++)
            {
                HediffGiverSetDef? set = sets[i];
                if (set?.hediffGivers == null)
                    continue;
                for (int j = 0; j < set.hediffGivers.Count; j++)
                {
                    if (set.hediffGivers[j] is HediffGiver_Birthday giver && giver.hediff == culpritDef)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// D95：用等效人类年龄 E 生成原版老年伤与生日病，替代 AgeInjuryUtility 的绝对年龄版本。
        /// 保留 kindDef.allowOldAgeInjuries、HAR immuneToAge、tryNotToKillPawn 钳制与 mod 新增生日病 giver。
        /// </summary>
        public static void GenerateRelativeOldAgeInjuries(Pawn pawn, bool tryNotToKillPawn)
        {
            if (pawn?.health == null || pawn.kindDef == null || !pawn.kindDef.allowOldAgeInjuries)
                return;
            if (LTAgeScaleUtility.HasAlienRaceFlag(pawn.def, "immuneToAge"))
                return;

            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            if (lifespan <= 0f)
                return;
            float equivAge = pawn.ageTracker.AgeBiologicalYearsFloat / lifespan
                * LTConstants.HumanLifeExpectancy;
            if (equivAge <= 0f)
                return;

            GeneratePermanentInjuries(pawn, equivAge, tryNotToKillPawn);
            GenerateBirthdayDiseases(pawn, equivAge, tryNotToKillPawn);
        }

        /// <summary>按等效人类年龄生成老年永久伤 / 缺肢（复刻原版永久伤步骤，步长与曲线改用人类基准）。</summary>
        private static void GeneratePermanentInjuries(Pawn pawn, float equivAge, bool tryNotToKillPawn)
        {
            float step = LTConstants.HumanLifeExpectancy / 8f;
            float maxAge = LTConstants.HumanLifeExpectancy * 1.5f;
            int injuryCount = 0;
            for (float age = step; age < Mathf.Min(equivAge, maxAge); age += step)
            {
                if (Rand.Chance(LTConstants.RetirementOldAgeInjuryChance))
                    injuryCount++;
            }

            float curve = Mathf.Clamp01(
                (equivAge - LTConstants.RetirementPermanentInjuryCurveStartAge)
                / (LTConstants.RetirementPermanentInjuryCurveEndAge - LTConstants.RetirementPermanentInjuryCurveStartAge));
            bool canAmputate = !pawn.RaceProps.Humanlike || Rand.Chance(curve);

            for (int i = 0; i < injuryCount; i++)
            {
                IEnumerable<BodyPartRecord> notMissing = pawn.health.hediffSet.GetNotMissingParts(
                    BodyPartHeight.Undefined, BodyPartDepth.Undefined, null, null);
                List<BodyPartRecord> candidates = new List<BodyPartRecord>();
                foreach (BodyPartRecord part in notMissing)
                {
                    if (part.depth != BodyPartDepth.Outside)
                        continue;
                    if (part.def.permanentInjuryChanceFactor == 0f && !part.def.pawnGeneratorCanAmputate)
                        continue;
                    if (pawn.health.hediffSet.PartOrAnyAncestorHasDirectlyAddedParts(part))
                        continue;
                    candidates.Add(part);
                }

                if (candidates.Count == 0)
                    continue;

                BodyPartRecord chosen = candidates.RandomElementByWeight(x => x.coverageAbs);
                HediffDef injuryDef = HealthUtility.GetHediffDefFromDamage(
                    HealthUtility.RandomPermanentInjuryDamageType(
                        chosen.def.frostbiteVulnerability > 0f && pawn.RaceProps.ToolUser),
                    pawn, chosen);

                if (chosen.def.pawnGeneratorCanAmputate && canAmputate && Rand.Chance(LTConstants.RetirementAmputationChance))
                {
                    Hediff_MissingPart missing = (Hediff_MissingPart)HediffMaker.MakeHediff(
                        HediffDefOf.MissingBodyPart, pawn, null);
                    missing.lastInjury = injuryDef;
                    missing.Part = chosen;
                    missing.IsFresh = false;
                    if (!tryNotToKillPawn || !pawn.health.WouldDieAfterAddingHediff(missing))
                    {
                        pawn.health.AddHediff(missing, chosen, null, null);
                        if (pawn.RaceProps.Humanlike && chosen.def == BodyPartDefOf.Leg && Rand.Chance(0.5f))
                        {
                            RecipeDefOf.InstallPegLeg.Worker.ApplyOnPawn(
                                pawn, chosen, null, new List<Thing>(), null);
                        }
                    }
                }
                else if (chosen.def.permanentInjuryChanceFactor > 0f
                    && injuryDef.HasComp(typeof(HediffComp_GetsPermanent)))
                {
                    Hediff_Injury injury = (Hediff_Injury)HediffMaker.MakeHediff(injuryDef, pawn, null);
                    injury.Severity = Rand.RangeInclusive(
                        LTConstants.RetirementPermanentInjuryMinSeverity,
                        LTConstants.RetirementPermanentInjuryMaxSeverity);
                    HediffComp_GetsPermanent? comp = injury.TryGetComp<HediffComp_GetsPermanent>();
                    if (comp != null)
                        comp.IsPermanent = true;
                    injury.Part = chosen;
                    if (!tryNotToKillPawn || !pawn.health.WouldDieAfterAddingHediff(injury))
                        pawn.health.AddHediff(injury, chosen, null, null);
                }
            }
        }

        /// <summary>按等效人类年龄逐岁掷生日病；严重度按等效人类日数模拟（D95）。</summary>
        private static void GenerateBirthdayDiseases(Pawn pawn, float equivAge, bool tryNotToKillPawn)
        {
            List<HediffGiver_Birthday> givers = new List<HediffGiver_Birthday>();
            List<HediffGiverSetDef>? sets = pawn.RaceProps.hediffGiverSets;
            if (sets != null)
            {
                for (int i = 0; i < sets.Count; i++)
                {
                    HediffGiverSetDef? set = sets[i];
                    if (set?.hediffGivers == null)
                        continue;
                    for (int j = 0; j < set.hediffGivers.Count; j++)
                    {
                        if (set.hediffGivers[j] is HediffGiver_Birthday giver)
                            givers.Add(giver);
                    }
                }
            }
            if (givers.Count == 0)
                return;

            float cancerFactor = ModsConfig.BiotechActive
                ? pawn.GetStatValue(StatDefOf.CancerRate, true, -1)
                : 1f;
            float actualBioAge = pawn.ageTracker.AgeBiologicalYearsFloat;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            int maxYear = Mathf.FloorToInt(equivAge);

            for (int year = 1; year < maxYear; year++)
            {
                float x = (float)year / LTConstants.HumanLifeExpectancy;
                for (int i = 0; i < givers.Count; i++)
                {
                    HediffGiver_Birthday giver = givers[i];
                    if (giver.hediff == null || giver.ageFractionChanceCurve == null)
                        continue;

                    // D155：模拟“等效人类 year 岁获得”时换算为实际生理年龄，未满 150 岁不发放回忆磨损。
                    if (LTOldAgeDiseaseUtility.IsMemoryWear(giver.hediff))
                    {
                        float actualAgeAtYear = (float)year / LTConstants.HumanLifeExpectancy * lifespan;
                        if (!LTOldAgeDiseaseUtility.MeetsMemoryWearAbsoluteAge(actualAgeAtYear))
                            continue;
                    }

                    float chance = giver.ageFractionChanceCurve.Evaluate(x);
                    if (ModsConfig.BiotechActive && giver.hediff == HediffDefOf.Carcinoma)
                        chance *= cancerFactor;
                    if (!Rand.Chance(chance))
                        continue;

                    // TryApplyAndSimulateSeverityChange 用 currentAge - gotAtAge 计算日数；
                    // 反推 gotAtAge 使日数等于 (equivAge - year) * 60，从而保留原版严重度模拟与生命威胁钳制。
                    float adjustedGotAtAge = actualBioAge - (equivAge - (float)year);
                    giver.TryApplyAndSimulateSeverityChange(pawn, adjustedGotAtAge, tryNotToKillPawn);
                    if (pawn.Dead)
                        return;
                }
            }
        }
    }
}
