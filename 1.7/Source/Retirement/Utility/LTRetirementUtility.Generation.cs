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
    /// <summary>养老任务公共工具（partial）：老人 / 子女生成、相对年龄与亲子关系校验（D91 / D72 / D110）。</summary>
    public static partial class LTRetirementUtility
    {
        // ================= 客人生成（D91 / D72 / D95） =================

        /// <summary>生成老人与预先摇好的 0–2 名子女；超过重试上限返回 false。</summary>
        public static bool TryGenerateGuests(
            Faction faction, PawnKindDef kind, int plannedChildrenCount,
            string preRolledElderName, Gender? fixedElderGender, Map map,
            out Pawn elder, out List<Pawn> children)
        {
            elder = null!;
            children = new List<Pawn>();

            for (int attempt = 0; attempt < LTConstants.RetirementMaxGenerationAttempts; attempt++)
            {
                List<Pawn> generated = new List<Pawn>();
                Pawn? candidateElder = GenerateCandidate(kind, faction, map,
                    LTConstants.RetirementElderMinRelativeAge, LTConstants.RetirementElderMaxRelativeAge,
                    fixedElderGender, preRolledElderName);
                if (candidateElder == null)
                    continue;

                generated.Add(candidateElder);
                if (!ValidateElder(candidateElder))
                {
                    DiscardCandidate(candidateElder);
                    continue;
                }

                int childCount = kind.race.race.hasGenders
                    ? Mathf.Clamp(plannedChildrenCount, 0, LTConstants.RetirementMaxChildren)
                    : 0;
                List<Pawn> candidateChildren = new List<Pawn>();
                bool childrenOk = true;
                ResolveChildXenotype(candidateElder, out XenotypeDef? childXenotype, out CustomXenotype? childCustomXenotype);
                // D110：子女沿用老人的 PawnKindDef（含 HAR 种族的 ThingDef 与配套设定），保证种族一致。
                PawnKindDef childKind = candidateElder.kindDef ?? kind;
                for (int c = 0; c < childCount; c++)
                {
                    Pawn? child = GenerateCandidate(childKind, faction, map,
                        LTConstants.RetirementChildMinRelativeAge, LTConstants.RetirementChildMaxRelativeAge,
                        null, null, childXenotype, childCustomXenotype);
                    if (child == null || !ValidateChild(child, candidateElder))
                    {
                        if (child != null)
                            DiscardCandidate(child);
                        childrenOk = false;
                        break;
                    }
                    candidateChildren.Add(child);
                    generated.Add(child);
                }

                if (!childrenOk)
                {
                    for (int i = 0; i < generated.Count; i++)
                        DiscardCandidate(generated[i]);
                    continue;
                }

                for (int i = 0; i < candidateChildren.Count; i++)
                    LinkParent(candidateChildren[i], candidateElder);

                elder = candidateElder;
                children = candidateChildren;
                return true;
            }

            LTLogger.Warn(LTLogModule.Retirement,
                $"客人生成超过重试上限（{LTConstants.RetirementMaxGenerationAttempts}），放弃本次任务。");
            return false;
        }

        /// <summary>按种族基础寿命 × 目标相对比例固定生物年龄生成候选 pawn。</summary>
        private static Pawn? GenerateCandidate(
            PawnKindDef kind, Faction faction, Map map, float minRelativeAge, float maxRelativeAge,
            Gender? fixedGender, string? overrideName,
            XenotypeDef? forcedXenotype = null, CustomXenotype? forcedCustomXenotype = null)
        {
            float baseLifespan = kind.race?.race?.lifeExpectancy ?? 0f;
            if (baseLifespan <= 0f)
                return null;

            float targetAge = baseLifespan * Rand.Range(minRelativeAge, maxRelativeAge);
            PawnGenerationRequest request = new PawnGenerationRequest(
                kind: kind,
                faction: faction,
                context: PawnGenerationContext.NonPlayer,
                tile: new PlanetTile?(map.Tile),
                forceGenerateNewPawn: true,
                allowDead: false,
                allowDowned: false,
                canGeneratePawnRelations: false,
                colonistRelationChanceFactor: 0f,
                allowPregnant: false,
                fixedBiologicalAge: targetAge,
                fixedGender: fixedGender,
                forcedXenotype: forcedXenotype,
                forcedCustomXenotype: forcedCustomXenotype,
                developmentalStages: DevelopmentalStage.Adult);

            Pawn? pawn = null;
            RelativeOldAgeGenerationDepth++;
            try
            {
                // 接受任务时已不在 QuestGen 上下文中，直接生成并补齐非数字名字 / 世界 pawn 登记。
                pawn = PawnGenerator.GeneratePawn(request);
                if (pawn != null)
                {
                    if (!overrideName.NullOrEmpty())
                        pawn.Name = new NameSingle(overrideName, false);
                    else if (pawn.Name == null || pawn.Name.Numerical)
                    {
                        pawn.Name = PawnBioAndNameGenerator.GeneratePawnName(
                            pawn, NameStyle.Full, null, false, pawn.genes?.Xenotype);
                    }
                    if (!pawn.IsWorldPawn())
                        Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Decide);
                }
            }
            finally
            {
                RelativeOldAgeGenerationDepth--;
            }
            return pawn;
        }

        /// <summary>老人校验：相对年龄 0.8–1.1、IsAging（D72）、Humanlike。</summary>
        private static bool ValidateElder(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.ageTracker == null)
                return false;
            if (!pawn.RaceProps.Humanlike || !LTAgeScaleUtility.IsSupported(pawn))
                return false;

            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            if (lifespan <= 0f)
                return false;
            float ratio = pawn.ageTracker.AgeBiologicalYearsFloat / lifespan;
            if (ratio < LTConstants.RetirementElderMinRelativeAge || ratio > LTConstants.RetirementElderMaxRelativeAge)
                return false;
            if (!LTAgeScaleUtility.IsAging(pawn, lifespan))
                return false;
            if (pawn.ageTracker.AgeBiologicalYearsFloat < LTAgeScaleUtility.AdultAnchor(pawn))
                return false;
            return true;
        }

        /// <summary>子女校验：相对年龄 0.3–0.5、已成年、同种族同派系（含 HAR）、同异种人（D110）。</summary>
        private static bool ValidateChild(Pawn pawn, Pawn elder)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.ageTracker == null)
                return false;
            if (!pawn.RaceProps.Humanlike || !HasSameRace(pawn, elder) || pawn.Faction != elder.Faction)
                return false;
            if (!HasSameXenotype(pawn, elder))
                return false;

            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            if (lifespan <= 0f)
                return false;
            float ratio = pawn.ageTracker.AgeBiologicalYearsFloat / lifespan;
            if (ratio < LTConstants.RetirementChildMinRelativeAge || ratio > LTConstants.RetirementChildMaxRelativeAge)
                return false;
            if (pawn.ageTracker.AgeBiologicalYearsFloat < LTAgeScaleUtility.AdultAnchor(pawn))
                return false;
            if (!pawn.DevelopmentalStage.Adult())
                return false;
            return true;
        }

        /// <summary>
        /// D110：子女与老人同种族校验。原版与 HAR 异星种族均以 PawnKindDef.race / Pawn.def 标识种族，
        /// 同 PawnKindDef 生成后仍需比对 def 与 kindDef.race，避免 mod 生成逻辑替换种族。
        /// </summary>
        private static bool HasSameRace(Pawn child, Pawn elder)
        {
            if (child.def != elder.def)
                return false;
            if (child.kindDef?.race != elder.kindDef?.race)
                return false;
            return true;
        }

        /// <summary>
        /// D110：按老人的实际异种人固定子女生成请求。标准异种人传 ForcedXenotype；
        /// 自定义 / 独特异种人传 ForcedCustomXenotype（若数据库查不到则回退 ForcedXenotype）。
        /// 对 HAR 种族配套的种族异种（如 KiiroXenotype 及其分支）同样生效；非 Biotech 或无基因组件时不限制。
        /// </summary>
        private static void ResolveChildXenotype(
            Pawn elder, out XenotypeDef? forcedXenotype, out CustomXenotype? forcedCustomXenotype)
        {
            forcedXenotype = null;
            forcedCustomXenotype = null;
            if (!ModsConfig.BiotechActive || elder.genes == null)
                return;

            if (elder.genes.UniqueXenotype)
            {
                forcedCustomXenotype = elder.genes.CustomXenotype;
                if (forcedCustomXenotype == null)
                    forcedXenotype = elder.genes.Xenotype;
                return;
            }
            forcedXenotype = elder.genes.Xenotype;
        }

        /// <summary>D110：子女与老人异种人是否一致（Biotech 禁用时视为一致）。</summary>
        private static bool HasSameXenotype(Pawn child, Pawn elder)
        {
            if (!ModsConfig.BiotechActive)
                return true;
            Pawn_GeneTracker? childGenes = child.genes;
            Pawn_GeneTracker? elderGenes = elder.genes;
            if (childGenes == null || elderGenes == null)
                return childGenes == elderGenes;
            if (childGenes.UniqueXenotype != elderGenes.UniqueXenotype)
                return false;
            if (elderGenes.UniqueXenotype)
                return string.Equals(childGenes.xenotypeName, elderGenes.xenotypeName, StringComparison.Ordinal);
            return childGenes.Xenotype == elderGenes.Xenotype;
        }

        /// <summary>按老人实际性别建立亲子关系（D94）。</summary>
        private static void LinkParent(Pawn child, Pawn elder)
        {
            if (child == null || elder == null)
                return;
            if (elder.gender == Gender.Female)
                child.SetMother(elder);
            else if (elder.gender == Gender.Male)
                child.SetFather(elder);
        }

        /// <summary>丢弃生成失败但未入图的候选 pawn。</summary>
        private static void DiscardCandidate(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed)
                return;
            try
            {
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
            }
            catch (Exception ex)
            {
                LTLogger.Warn(LTLogModule.Retirement, "丢弃候选 pawn 失败：" + ex.Message);
            }
        }
    }
}
