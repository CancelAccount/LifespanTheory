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
    /// <summary>养老任务公共工具（partial）：待接收报价的预摇性别、人称代词与老人短名（D104）。</summary>
    public static partial class LTRetirementUtility
    {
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
    }
}
