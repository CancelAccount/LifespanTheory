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
    /// <summary>养老任务可用的真实派系与去重 kind 池。</summary>
    public sealed class LTRetirementFactionPool
    {
        public Faction faction = null!;
        public List<PawnKindDef> kinds = new List<PawnKindDef>();
    }

    /// <summary>养老任务公共工具：派系/种族池、客人生成、老年病死因、安全门控与路径点选择。</summary>
    public static class LTRetirementUtility
    {
        /// <summary>生成相对年龄老年伤时置位的上下文标记；Patch_LTRetirementOldAge 读取。</summary>
        public static int RelativeOldAgeGenerationDepth;

        // ================= 任务与成员查找 =================

        /// <summary>查找包含指定 pawn 的进行中养老任务 part。</summary>
        public static LTRetirementQuestPart? FindActivePartForPawn(Pawn pawn)
        {
            if (pawn == null)
                return null;

            List<Quest> quests = Find.QuestManager.QuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (quest.State != QuestState.Ongoing)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is LTRetirementQuestPart part && part.OwnsMember(pawn))
                        return part;
                }
            }
            return null;
        }

        /// <summary>查找当前进行中的养老任务 part（单实例，取第一个）。</summary>
        public static LTRetirementQuestPart? FindActivePart()
        {
            List<Quest> quests = Find.QuestManager.QuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (quest.State != QuestState.Ongoing && quest.State != QuestState.NotYetAccepted)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is LTRetirementQuestPart part)
                        return part;
                }
            }
            return null;
        }

        // ================= 派系 / 种族池（D93 / D96） =================

        /// <summary>构建真实、非敌对、非隐藏派系的可去重 kind 池（过滤后为空的派系跳过）。</summary>
        public static List<LTRetirementFactionPool> BuildFactionPools()
        {
            List<LTRetirementFactionPool> pools = new List<LTRetirementFactionPool>();
            List<Faction> factions = Find.FactionManager.AllFactionsListForReading;
            for (int i = 0; i < factions.Count; i++)
            {
                Faction faction = factions[i];
                if (faction == null || faction == Faction.OfPlayer || faction.IsPlayer)
                    continue;
                if (faction.temporary || faction.defeated || faction.Hidden)
                    continue;
                if (faction.def == null || faction.def.pawnGroupMakers == null)
                    continue;
                if (faction.HostileTo(Faction.OfPlayer))
                    continue;

                LTRetirementFactionPool pool = new LTRetirementFactionPool { faction = faction };
                HashSet<PawnKindDef> seen = new HashSet<PawnKindDef>();
                List<PawnGroupMaker> makers = faction.def.pawnGroupMakers;
                for (int m = 0; m < makers.Count; m++)
                {
                    PawnGroupMaker maker = makers[m];
                    if (maker?.options == null)
                        continue;
                    for (int o = 0; o < maker.options.Count; o++)
                    {
                        PawnGenOption option = maker.options[o];
                        if (option == null || option.selectionWeight <= 0f || option.kind == null)
                            continue;
                        PawnKindDef kind = option.kind;
                        if (!IsEligibleKind(kind))
                            continue;
                        if (seen.Add(kind))
                            pool.kinds.Add(kind);
                    }
                }

                if (pool.kinds.Count > 0)
                    pools.Add(pool);
            }
            return pools;
        }

        /// <summary>D96 种族池过滤：Humanlike、flesh、非机械、IsSupported，排除特殊人物 kind 与儿童专用。</summary>
        public static bool IsEligibleKind(PawnKindDef kind)
        {
            if (kind == null || kind.race == null)
                return false;
            if (kind.factionLeader || kind.isBoss || kind.titleRequired != null)
                return false;
            if (kind.pawnGroupDevelopmentStage.HasValue
                && kind.pawnGroupDevelopmentStage.Value != DevelopmentalStage.Adult)
                return false;

            ThingDef raceDef = kind.race;
            if (raceDef.race == null)
                return false;
            if (!raceDef.race.Humanlike || !raceDef.race.IsFlesh || raceDef.race.IsMechanoid)
                return false;
            if (!LTAgeScaleUtility.IsSupportedRace(raceDef))
                return false;
            if (raceDef.race.lifeExpectancy <= 0f)
                return false;
            return true;
        }

        /// <summary>从可用池中随机选一个派系与一个 kind（按 D96 口径：kind 池内部均匀）。</summary>
        public static bool TryPickPool(out LTRetirementFactionPool pool, out PawnKindDef kind)
        {
            pool = null!;
            kind = null!;
            List<LTRetirementFactionPool> pools = BuildFactionPools();
            if (pools.Count == 0)
                return false;

            pool = pools.RandomElement();
            if (pool.kinds.Count == 0)
                return false;
            kind = pool.kinds.RandomElement();
            return true;
        }

        // ================= 待接收报价的预摇身份（D104 / 名称引用老人名） =================

        /// <summary>报价时预摇老人性别；有性别种族在男女间均匀随机，无性别种族返回 None。</summary>
        public static Gender RollElderGender(PawnKindDef kind)
        {
            if (kind == null)
                return Gender.None;
            if (kind.fixedGender.HasValue)
                return kind.fixedGender.Value;
            if (kind.race?.race != null && !kind.race.race.hasGenders)
                return Gender.None;
            return Rand.Bool ? Gender.Male : Gender.Female;
        }

        /// <summary>
        /// 报价时按预摇性别生成人称代词，写入 slate 供规则池 [elderPronoun] / [elderPossessive] 使用；
        /// 男女沿用原版代词键，无性别种族用中性占位文案（其 / they）。
        /// </summary>
        public static void GetElderPronouns(Gender gender, out string pronoun, out string possessive)
        {
            if (gender == Gender.Male || gender == Gender.Female)
            {
                pronoun = gender.GetPronoun();
                possessive = gender.GetPossessive();
                return;
            }
            pronoun = "LT.Retirement.Pronoun.Neutral".Translate().Resolve();
            possessive = "LT.Retirement.Possessive.Neutral".Translate().Resolve();
        }

        /// <summary>报价时预摇老人短名（供任务名称/介绍引用，接受后覆盖生成的老人 Name）。</summary>
        public static string RollElderName(Faction faction, PawnKindDef kind, Gender gender)
        {
            if (kind == null || kind.race == null)
                return "?";

            try
            {
                CultureDef? culture = faction?.ideos?.PrimaryCulture;
                RulePackDef? nameGen = kind.race.race?.GetNameGenerator(gender);
                RulePackDef? kindNameMaker = kind.GetNameMaker(gender);
                Name? name = PawnBioAndNameGenerator.GenerateFullPawnName(
                    kind.race,
                    kindNameMaker,
                    null,
                    null,
                    nameGen,
                    culture,
                    false,
                    gender,
                    kind.race.race?.nameCategory ?? PawnNameCategory.HumanStandard);
                string? shortName = name?.ToStringShort;
                if (!shortName.NullOrEmpty())
                    return shortName!;
            }
            catch (Exception ex)
            {
                LTLogger.Warn(LTLogModule.Retirement, "预摇老人姓名失败，回退为 kind 标签：" + ex.Message);
            }
            return kind.GetLabelGendered(gender);
        }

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
            int maxYear = Mathf.FloorToInt(equivAge);

            for (int year = 1; year < maxYear; year++)
            {
                float x = (float)year / LTConstants.HumanLifeExpectancy;
                for (int i = 0; i < givers.Count; i++)
                {
                    HediffGiver_Birthday giver = givers[i];
                    if (giver.hediff == null || giver.ageFractionChanceCurve == null)
                        continue;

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

        // ================= 安全门控（D74 / D75 / D85） =================

        /// <summary>门控扫描结果。</summary>
        public sealed class GateState
        {
            public bool blocked;
            public float radius = LTConstants.RetirementMinGateRadius;
            public readonly List<Thing> dormantEnemies = new List<Thing>();
            public readonly List<Room> triggerRooms = new List<Room>();
            public readonly List<Thing> activeEnemies = new List<Thing>();
        }

        /// <summary>扫描指定地图：非休眠敌人是否阻断、休眠敌人、接近触发器半径与房间触发器。</summary>
        public static GateState ScanGate(Map? map)
        {
            GateState state = new GateState();
            if (map == null)
                return state;

            Faction player = Faction.OfPlayer;

            // 敌对 pawn：仅敌对派系成员/敌对生物，排除野生与狂暴动物、倒地敌人。
            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn pawn = spawned[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                if (pawn.RaceProps.Animal)
                    continue;
                if (pawn.Downed)
                    continue;

                bool hostile = pawn.HostileTo(player)
                    || (pawn.Faction != null && pawn.Faction.HostileTo(player))
                    || pawn.kindDef.hostileToAll;
                if (!hostile)
                    continue;

                if (IsPawnDormant(pawn))
                    state.dormantEnemies.Add(pawn);
                else
                {
                    state.blocked = true;
                    state.activeEnemies.Add(pawn);
                }
            }

            // 敌对建筑（含休眠集群建筑：休眠的不阻断，但纳入 R 计算）。
            List<Building> buildings = map.listerBuildings.allBuildingsNonColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building building = buildings[i];
                if (building == null || building.Destroyed)
                    continue;
                bool hostile = building.HostileTo(player)
                    || (building.Faction != null && building.Faction.HostileTo(player));
                if (!hostile)
                    continue;

                CompCanBeDormant? comp = building.TryGetComp<CompCanBeDormant>();
                if (comp != null && !comp.Awake)
                {
                    state.dormantEnemies.Add(building);
                }
                else
                {
                    state.blocked = true;
                    state.activeEnemies.Add(building);
                }
            }

            // R：所有未触发的接近触发器最大 radius（不低于下限），并收集房间级触发器房间。
            List<Thing> allThings = map.listerThings.AllThings;
            for (int i = 0; i < allThings.Count; i++)
            {
                Thing thing = allThings[i];
                if (thing == null || thing.Destroyed)
                    continue;
                CompSendSignalOnMotion? motion = thing.TryGetComp<CompSendSignalOnMotion>();
                if (motion == null || motion.Sent)
                    continue;

                if (motion.Props.triggerOnPawnInRoom)
                {
                    Room room = thing.GetRoom(RegionType.Set_All);
                    if (room != null)
                        state.triggerRooms.Add(room);
                }
                if (motion.Props.radius > state.radius)
                    state.radius = motion.Props.radius;
            }

            if (state.radius < LTConstants.RetirementMinGateRadius)
                state.radius = LTConstants.RetirementMinGateRadius;
            return state;
        }

        /// <summary>休眠判定：CompCanBeDormant 未醒，或 RestUtility.Awake 为 false（睡着、昏迷、停机）。</summary>
        public static bool IsPawnDormant(Pawn pawn)
        {
            if (pawn == null)
                return false;
            if (pawn.canBeDormant != null && !pawn.canBeDormant.Awake)
                return true;
            return !pawn.Awake();
        }

        /// <summary>指定格是否落在休眠敌人 R 格或房间级触发器禁区内。</summary>
        public static bool IsForbiddenByDormant(IntVec3 cell, Map map, GateState state)
        {
            if (state == null)
                return false;

            for (int i = 0; i < state.dormantEnemies.Count; i++)
            {
                Thing thing = state.dormantEnemies[i];
                if (thing != null && !thing.Destroyed && thing.Spawned
                    && cell.DistanceTo(thing.Position) <= state.radius)
                    return true;
            }

            for (int i = 0; i < state.triggerRooms.Count; i++)
            {
                Room room = state.triggerRooms[i];
                if (room == null)
                    continue;
                if (room.ContainsCell(cell))
                    return true;
                foreach (IntVec3 border in room.BorderCells)
                {
                    if (border == cell)
                        return true;
                }
            }

            return false;
        }

        /// <summary>安全出口：先找避开休眠敌人 R 格与房间触发器的地图边缘；全部危险则回退原版出口。</summary>
        public static bool TryFindSafeExitSpot(Pawn pawn, bool canDig, bool canBash, out IntVec3 spot)
        {
            spot = IntVec3.Invalid;
            Map map = pawn.MapHeld;
            if (map == null)
                return false;

            GateState state = ScanGate(map);
            TraverseMode mode = canDig ? TraverseMode.PassAllDestroyableThings : TraverseMode.ByPawn;
            if (state.dormantEnemies.Count == 0 && state.triggerRooms.Count == 0)
                return RCellFinder.TryFindBestExitSpot(pawn, out spot, mode, canBash);

            bool found = RCellFinder.TryFindRandomPawnEntryCell(
                out spot,
                map,
                0f,
                true,
                (IntVec3 c) =>
                    c.Standable(map)
                    && !IsForbiddenByDormant(c, map, state)
                    && pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly, canBash, false, mode));
            if (found)
                return true;

            return RCellFinder.TryFindBestExitSpot(pawn, out spot, mode, canBash);
        }

        // ================= 集合点与安葬地点 =================

        /// <summary>取一个殖民地内的集合点，供客人在逗留期靠近殖民地活动。</summary>
        public static IntVec3 FindGatherPoint(Map map)
        {
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            if (colonists.Count > 0)
                return colonists[0].Position;
            return new IntVec3(map.Size.x / 2, 0, map.Size.z / 2);
        }

        /// <summary>在 Home 区域外、不压殖民地建筑且避开休眠敌人禁区的可用格放置坟墓蓝图位置候选。</summary>
        public static bool TryFindGraveCell(Map map, GateState gate, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            if (map == null)
                return false;

            bool Valid(IntVec3 c)
            {
                if (map.areaManager.Home[c])
                    return false;
                if (!c.Standable(map))
                    return false;
                if (IsForbiddenByDormant(c, map, gate))
                    return false;
                if (c.GetEdifice(map) != null)
                    return false;
                AcceptanceReport report = GenConstruct.CanPlaceBlueprintAt(
                    ThingDefOf.Grave, c, Rot4.North, map, false, null, null, null, false, false, false);
                return report.Accepted;
            }

            if (CellFinder.TryFindRandomEdgeCellWith(Valid, map, 0f, out cell))
                return true;

            for (int i = 0; i < 400; i++)
            {
                IntVec3 random = CellFinder.RandomCell(map);
                if (Valid(random))
                {
                    cell = random;
                    return true;
                }
            }
            return false;
        }
    }
}
