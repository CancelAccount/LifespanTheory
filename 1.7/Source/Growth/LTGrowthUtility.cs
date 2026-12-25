using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 成长进度工具：为成年锚大于 18 的外星 Humanlike 种族计算拉伸后的成长时间轴，
    /// 启动时改写内存中的生命阶段 / 工作门限 minAge，并提供速率换算、成长点模拟与生成 / UI 判定助手。
    /// 节点公式（D131，各阶段间隔向上取整）：B1 = ceil(3×Scale)、M1 = B1 + ceil(4×Scale)、
    /// M2 = M1 + ceil(3×Scale)、M3 = M2 + ceil(3×Scale)，成年锚保持原值；Scale = 成年锚 / 18。
    /// </summary>
    public static class LTGrowthUtility
    {
        /// <summary>
        /// 命中外星种族的成长节点（按 def 缓存；仅在 AdultAnchor 大于 18 的外星 Humanlike 上启用）。
        /// PreTeenAge 仅用于存在多个 Child 阶段时的外观边界，不参与成长点与成长时刻。
        /// </summary>
        public readonly struct GrowthNodes
        {
            public readonly float Scale;
            public readonly float AdultAnchor;
            public readonly int BabyEndAge;
            public readonly int Moment1Age;
            public readonly int Moment2Age;
            public readonly int Moment3Age;
            public readonly int PreTeenAge;
            public readonly int BabyStageIndex;
            public readonly int FirstChildStageIndex;
            public readonly int LastChildStageIndex;
            public readonly int YouthStageIndex;
            public readonly int AdultStageIndex;

            /// <summary>是否存在多个 Child 阶段（用于决定是否启用 PreTeenager 外观阶段）。</summary>
            public bool HasPreTeenStage => LastChildStageIndex != FirstChildStageIndex;

            /// <summary>构造节点；由 BuildEntry 在启动映射前按原始 lifeStageAges 计算。</summary>
            public GrowthNodes(float scale, float adultAnchor, int babyEndAge, int moment1Age, int moment2Age,
                int moment3Age, int preTeenAge, int babyStageIndex, int firstChildStageIndex, int lastChildStageIndex,
                int youthStageIndex, int adultStageIndex)
            {
                Scale = scale;
                AdultAnchor = adultAnchor;
                BabyEndAge = babyEndAge;
                Moment1Age = moment1Age;
                Moment2Age = moment2Age;
                Moment3Age = moment3Age;
                PreTeenAge = preTeenAge;
                BabyStageIndex = babyStageIndex;
                FirstChildStageIndex = firstChildStageIndex;
                LastChildStageIndex = lastChildStageIndex;
                YouthStageIndex = youthStageIndex;
                AdultStageIndex = adultStageIndex;
            }
        }

        /// <summary>按 def 缓存的判定结果：非适用种族 Active 为 false，Nodes 为 default。</summary>
        private readonly struct CacheEntry
        {
            public readonly bool Active;
            public readonly GrowthNodes Nodes;

            /// <summary>保存启用状态与节点。</summary>
            public CacheEntry(bool active, GrowthNodes nodes)
            {
                Active = active;
                Nodes = nodes;
            }
        }

        private static readonly Dictionary<ThingDef, CacheEntry> Cache = new Dictionary<ThingDef, CacheEntry>();

        /// <summary>
        /// 启动时一次性把命中外星种族的生命阶段与工作门限 minAge 改写为缩放后的节点值（仅内存态，不写 XML / 存档）。
        /// 先按原始数据构建并缓存全部节点，再执行改写，避免共享对象被二次缩放。返回命中的种族数量。
        /// </summary>
        public static int ApplyRaceScaling()
        {
            List<ThingDef> activeDefs = new List<ThingDef>();
            List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < allDefs.Count; i++)
            {
                ThingDef def = allDefs[i];
                if (def?.race == null)
                    continue;

                CacheEntry entry = GetOrBuildEntry(def);
                if (entry.Active)
                    activeDefs.Add(def);
            }

            HashSet<LifeStageAge> mutatedStages = new HashSet<LifeStageAge>();
            HashSet<LifeStageWorkSettings> mutatedWorkSettings = new HashSet<LifeStageWorkSettings>();
            for (int i = 0; i < activeDefs.Count; i++)
            {
                ThingDef def = activeDefs[i];
                CacheEntry entry = GetOrBuildEntry(def);
                MutateLifeStageAges(def, entry.Nodes, mutatedStages);
                MutateWorkSettings(def, entry.Nodes, mutatedWorkSettings);
                LTLogger.Debug(LTLogModule.Core,
                    $"成长时间轴已缩放 {def.defName}：Scale={entry.Nodes.Scale:0.###}，" +
                    $"节点 {entry.Nodes.BabyEndAge}/{entry.Nodes.Moment1Age}/{entry.Nodes.Moment2Age}/{entry.Nodes.Moment3Age}，" +
                    $"成年锚 {entry.Nodes.AdultAnchor:0.##}");
            }
            return activeDefs.Count;
        }

        /// <summary>判断 pawn 是否为命中外星并返回其成长节点；人类、成年锚 ≤ 18 与排除种族返回 false。</summary>
        public static bool TryGetNodes(Pawn pawn, out GrowthNodes nodes)
        {
            nodes = default;
            return pawn != null && TryGetNodes(pawn.def, out nodes);
        }

        /// <summary>按种族 def 取成长节点；结果按 def 缓存，供频繁调用的速率 / 工作判定使用。</summary>
        public static bool TryGetNodes(ThingDef def, out GrowthNodes nodes)
        {
            nodes = default;
            if (def?.race == null)
                return false;

            CacheEntry entry = GetOrBuildEntry(def);
            if (!entry.Active)
                return false;

            nodes = entry.Nodes;
            return true;
        }

        /// <summary>
        /// 青年起点 / 儿童阶段结束年龄：命中外星返回 M3（米莉拉 60），
        /// 人类与成年锚 ≤ 18 的种族返回原版 13。供 06 加速起点统一使用。
        /// </summary>
        public static float YouthStartAge(Pawn pawn)
        {
            if (TryGetNodes(pawn, out GrowthNodes nodes))
                return nodes.Moment3Age;

            return LTConstants.HumanChildStageEndAge;
        }

        /// <summary>生日是否命中外星的成长时刻（M1 / M2 / M3）；未命中外星回落原版 7 / 10 / 13 判定。</summary>
        public static bool IsGrowthMomentAge(Pawn pawn, int birthdayAge)
        {
            if (TryGetNodes(pawn, out GrowthNodes nodes))
            {
                return birthdayAge == nodes.Moment1Age
                    || birthdayAge == nodes.Moment2Age
                    || birthdayAge == nodes.Moment3Age;
            }
            return GrowthUtility.IsGrowthBirthday(birthdayAge);
        }

        /// <summary>
        /// Transpiler 助手：参数顺序 (int birthdayAge, Pawn pawn)，替换 PawnGenerator 中的
        /// GrowthUtility.IsGrowthBirthday(int) 调用（调用前压入 pawn，保留年龄参数栈顺序）。
        /// </summary>
        public static bool IsGrowthBirthdayForPawn(int birthdayAge, Pawn pawn)
        {
            return IsGrowthMomentAge(pawn, birthdayAge);
        }

        /// <summary>
        /// Transpiler 助手：命中外星返回 M3，其余返回原版儿童结束 13，
        /// 替换 PawnGenerator.GenerateSkills 中年龄分支比较的 13 常量。
        /// </summary>
        public static int GetGrowthEndAgeFor(Pawn pawn)
        {
            return TryGetNodes(pawn, out GrowthNodes nodes)
                ? nodes.Moment3Age
                : (int)LTConstants.HumanChildStageEndAge;
        }

        /// <summary>成长点系数：命中外星在第一个成长时刻 M1 前取 0.75，其后取 1；未命中外星保留原值。</summary>
        public static float GrowthPointsFactorFor(Pawn pawn, float vanillaFactor)
        {
            if (!TryGetNodes(pawn, out GrowthNodes nodes))
                return vanillaFactor;

            return pawn.ageTracker.AgeBiologicalYears < nodes.Moment1Age
                ? LTConstants.VanillaGrowthPointsFactorYoung
                : LTConstants.VanillaGrowthPointsFactorNormal;
        }

        /// <summary>
        /// 成长段年龄速率换算（D132）：生物年龄 &lt; 成年锚且不在成长舱内时，
        /// 把原版结果按 (Scale × R(bio / Scale)) / R(bio) 比例换算，使等效年龄按原版曲线推进；
        /// 以比例保留基因因子与其他 mod 的乘性修改，成年锚之后回落原版。
        /// </summary>
        public static float AdjustBiologicalTicksPerTick(Pawn pawn, Pawn_AgeTracker tracker, GrowthNodes nodes, float vanillaResult)
        {
            if (pawn.ParentHolder is Building_GrowthVat)
                return vanillaResult;

            float bioAge = tracker.AgeBiologicalYearsFloat;
            if (bioAge >= nodes.AdultAnchor)
                return vanillaResult;

            float childRate = tracker.ChildAgingMultiplier;
            float adultRate = tracker.AdultAgingMultiplier;
            float humanRate = VanillaAgingRate(bioAge / nodes.Scale, childRate, adultRate);
            float vanillaRate = VanillaAgingRate(bioAge, childRate, adultRate);
            if (humanRate <= 0f || vanillaRate <= 0f)
                return vanillaResult;

            return vanillaResult * (nodes.Scale * humanRate / vanillaRate);
        }

        /// <summary>
        /// 原版 BiologicalTicksPerTick 的速率包络：≤11 用儿童倍率，11–20 线性过渡到成年倍率，≥20 用成年倍率。
        /// </summary>
        private static float VanillaAgingRate(float age, float childRate, float adultRate)
        {
            if (age <= LTConstants.VanillaChildAgingRampStart)
                return childRate;
            if (age >= LTConstants.VanillaChildAgingRampEnd)
                return adultRate;

            float t = Mathf.InverseLerp(LTConstants.VanillaChildAgingRampStart, LTConstants.VanillaChildAgingRampEnd, age);
            return Mathf.Lerp(childRate, adultRate, t);
        }

        /// <summary>
        /// 原版年龄包络下从 0 岁成长到等效年龄 e 所需的现实年数 H(e) = ∫ de / R(e)。
        /// 11 岁前为线性；11–20 对线性速率作对数积分（adult 与 child 相等时退化为线性）。
        /// </summary>
        public static float HumanRealYearsToReachGrowthAge(float equivalentAge, float childRate, float adultRate)
        {
            if (equivalentAge <= 0f)
                return 0f;

            float start = LTConstants.VanillaChildAgingRampStart;
            float end = LTConstants.VanillaChildAgingRampEnd;
            float span = end - start;
            float total = 0f;

            float childPart = Mathf.Min(equivalentAge, start);
            if (childRate > 0f)
                total += childPart / childRate;

            if (equivalentAge <= start)
                return total;

            float upper = Mathf.Min(equivalentAge, end);
            if (childRate <= 0f)
                return total;

            float slope = (adultRate - childRate) / span;
            if (Mathf.Abs(slope) < 1e-6f)
            {
                total += (upper - start) / childRate;
                return total;
            }

            float rEnd = childRate + slope * (upper - start);
            if (rEnd > 0f)
                total += Mathf.Log(rEnd / childRate) / slope;

            return total;
        }

        /// <summary>
        /// 成长点模拟（D132）：按缩放后的节点 B1 / M1 / M2 / M3 与等效年龄反推现实天数，
        /// 每日产出沿用原版（不乘 Scale），且不再叠加原版 0.25 生成折扣。
        /// </summary>
        public static void SimulateGrowthPoints(Pawn_AgeTracker tracker, Pawn pawn, GrowthNodes nodes)
        {
            if (!ModsConfig.BiotechActive || pawn == null || !pawn.RaceProps.Humanlike)
                return;

            // 与原版一致：青年起点（外星 M3）之后不再模拟，保留调用方原值。
            if (tracker.AgeBiologicalYears >= nodes.Moment3Age)
                return;

            float childRate = tracker.ChildAgingMultiplier;
            if (childRate <= 0f)
            {
                tracker.growthPoints = 0f;
                return;
            }

            float adultRate = tracker.AdultAgingMultiplier;
            float learningLevel = Rand.Range(LTConstants.SimulatedLearningLevelMin, LTConstants.SimulatedLearningLevelMax);

            tracker.growthPoints = 0f;
            int ageYears = tracker.AgeBiologicalYears;

            int lastMoment;
            if (ageYears >= nodes.Moment2Age)
                lastMoment = nodes.Moment2Age;
            else if (ageYears >= nodes.Moment1Age)
                lastMoment = nodes.Moment1Age;
            else if (ageYears >= nodes.BabyEndAge)
                lastMoment = nodes.BabyEndAge;
            else
                return;

            float factor = lastMoment == nodes.BabyEndAge
                ? LTConstants.VanillaGrowthPointsFactorYoung
                : LTConstants.VanillaGrowthPointsFactorNormal;
            float pointsPerDay = learningLevel * factor * childRate;
            float equivalentNow = tracker.AgeBiologicalYearsFloat / nodes.Scale;
            float equivalentMoment = lastMoment / nodes.Scale;
            float realYears = HumanRealYearsToReachGrowthAge(equivalentNow, childRate, adultRate)
                - HumanRealYearsToReachGrowthAge(equivalentMoment, childRate, adultRate);
            if (realYears <= 0f)
                return;

            float realDays = LTConstants.DaysPerYear * realYears;
            tracker.growthPoints = Mathf.Max(0f, pointsPerDay * realDays);
        }

        /// <summary>成长条下一次成长时刻：命中外星返回大于当前年龄的最小节点（M1 / M2 / M3），无则返回 0。</summary>
        public static int NextGrowthMomentAge(Pawn pawn)
        {
            if (!TryGetNodes(pawn, out GrowthNodes nodes))
                return 0;

            int age = pawn.ageTracker.AgeBiologicalYears;
            if (age < nodes.Moment1Age)
                return nodes.Moment1Age;
            if (age < nodes.Moment2Age)
                return nodes.Moment2Age;
            if (age < nodes.Moment3Age)
                return nodes.Moment3Age;
            return 0;
        }

        /// <summary>
        /// 是否需要为命中外星补挂 Gizmo_GrowthTier：原版仅对 AgeBiologicalYears &lt; 13 且 Child 添加；
        /// 缩放后在 13 ≤ 年龄 &lt; M3 仍为 Child 的区间需要补挂，并沿用原版选中 / 未征召门槛。
        /// </summary>
        public static bool ShouldAppendGrowthGizmo(Pawn pawn, GrowthNodes nodes)
        {
            if (pawn.RaceProps == null || !pawn.RaceProps.Humanlike)
                return false;
            if (pawn.Drafted || Find.Selector.SelectedPawns.Count >= 2)
                return false;
            if (!pawn.DevelopmentalStage.Child())
                return false;

            int age = pawn.ageTracker.AgeBiologicalYears;
            return age >= (int)LTConstants.HumanChildStageEndAge && age < nodes.Moment3Age;
        }

        /// <summary>取 def 的缓存结果；首次访问时按原始 lifeStageAges 构建节点。</summary>
        private static CacheEntry GetOrBuildEntry(ThingDef def)
        {
            if (Cache.TryGetValue(def, out CacheEntry cached))
                return cached;

            CacheEntry entry = BuildEntry(def);
            Cache[def] = entry;
            return entry;
        }

        /// <summary>
        /// 构建种族节点：仅支持成年锚 &gt; 18 的外星 Humanlike，且生命阶段含 Baby、Child、Adult 三类。
        /// </summary>
        private static CacheEntry BuildEntry(ThingDef def)
        {
            if (def?.race == null || def == ThingDefOf.Human || def.defName == "Human")
                return new CacheEntry(false, default);
            if (!LTAgeScaleUtility.IsSupportedRace(def) || !def.race.Humanlike)
                return new CacheEntry(false, default);

            float anchor = LTAgeScaleUtility.AdultAnchorOfRace(def);
            if (anchor <= LTConstants.HumanAdultAnchor)
                return new CacheEntry(false, default);

            List<LifeStageAge> stages = def.race.lifeStageAges;
            if (stages == null || stages.Count == 0)
                return new CacheEntry(false, default);

            int babyIndex = -1;
            int firstChild = -1;
            int lastChild = -1;
            int firstAdult = -1;
            int lastAdult = -1;
            for (int i = 0; i < stages.Count; i++)
            {
                LifeStageDef? stageDef = stages[i]?.def;
                if (stageDef == null)
                    continue;

                DevelopmentalStage developmentalStage = stageDef.developmentalStage;
                if (babyIndex < 0 && (developmentalStage.Baby() || developmentalStage.Newborn()))
                    babyIndex = i;
                if (developmentalStage.Child())
                {
                    if (firstChild < 0)
                        firstChild = i;
                    lastChild = i;
                }
                if (developmentalStage.Adult())
                {
                    if (firstAdult < 0)
                        firstAdult = i;
                    lastAdult = i;
                }
            }

            if (babyIndex < 0 || firstChild < 0 || firstAdult < 0 || lastAdult < firstAdult)
                return new CacheEntry(false, default);

            float scale = anchor / LTConstants.HumanAdultAnchor;
            int babyEnd = Mathf.CeilToInt(LTConstants.HumanBabyStageEndAge * scale);
            int moment1 = babyEnd + Mathf.CeilToInt((LTConstants.HumanGrowthMoment1Age - LTConstants.HumanBabyStageEndAge) * scale);
            int moment2 = moment1 + Mathf.CeilToInt((LTConstants.HumanGrowthMoment2Age - LTConstants.HumanGrowthMoment1Age) * scale);
            int moment3 = moment2 + Mathf.CeilToInt((LTConstants.HumanChildStageEndAge - LTConstants.HumanGrowthMoment2Age) * scale);

            int preTeenAge = 0;
            if (lastChild > firstChild)
            {
                float rawPreTeenAge = stages[lastChild].minAge;
                preTeenAge = Mathf.Clamp(Mathf.CeilToInt(rawPreTeenAge * scale), babyEnd + 1, moment3 - 1);
            }

            GrowthNodes nodes = new GrowthNodes(
                scale,
                anchor,
                babyEnd,
                moment1,
                moment2,
                moment3,
                preTeenAge,
                babyIndex,
                firstChild,
                lastChild,
                firstAdult,
                lastAdult);
            return new CacheEntry(true, nodes);
        }

        /// <summary>把生命阶段的原始 minAge 映射为缩放后的值：确认节点精确对应，其余视觉边界按 ceil(原值×Scale)。</summary>
        private static float MapStageMinAge(GrowthNodes nodes, int index, float originalMinAge)
        {
            if (index == nodes.FirstChildStageIndex)
                return nodes.BabyEndAge;
            if (nodes.HasPreTeenStage && index == nodes.LastChildStageIndex)
                return nodes.PreTeenAge;
            if (nodes.YouthStageIndex == nodes.AdultStageIndex && index == nodes.AdultStageIndex)
                return nodes.Moment3Age;
            if (index == nodes.YouthStageIndex)
                return nodes.Moment3Age;
            if (index == nodes.AdultStageIndex)
                return nodes.AdultAnchor;

            if (originalMinAge <= 0f)
                return 0f;

            return Mathf.Ceil(originalMinAge * nodes.Scale);
        }

        /// <summary>就地改写一个 def 的生命阶段 minAge，并保证严格递增；共享对象只处理一次。</summary>
        private static void MutateLifeStageAges(ThingDef def, GrowthNodes nodes, HashSet<LifeStageAge> mutated)
        {
            List<LifeStageAge> stages = def.race.lifeStageAges;
            float previousMinAge = -1f;
            for (int i = 0; i < stages.Count; i++)
            {
                LifeStageAge stage = stages[i];
                if (stage == null)
                    continue;

                if (!mutated.Add(stage))
                {
                    previousMinAge = stage.minAge;
                    continue;
                }

                float mapped = MapStageMinAge(nodes, i, stage.minAge);
                if (i > 0 && mapped <= previousMinAge)
                    mapped = previousMinAge + 1f;
                stage.minAge = mapped;
                previousMinAge = mapped;
            }
        }

        /// <summary>就地改写一个 def 的工作解锁 minAge：按节点分段线性映射后向上取整；共享对象只处理一次。</summary>
        private static void MutateWorkSettings(ThingDef def, GrowthNodes nodes, HashSet<LifeStageWorkSettings> mutated)
        {
            List<LifeStageWorkSettings> settings = def.race.lifeStageWorkSettings;
            if (settings == null)
                return;

            for (int i = 0; i < settings.Count; i++)
            {
                LifeStageWorkSettings setting = settings[i];
                if (setting == null || !mutated.Add(setting))
                    continue;

                setting.minAge = ScaleHumanAgeToBioInt(nodes, setting.minAge);
            }
        }

        /// <summary>
        /// 工作门限映射：原版 3 / 7 / 10 / 13 精确落到 B1 / M1 / M2 / M3；
        /// 其他年龄按节点分段线性映射后向上取整。
        /// </summary>
        private static int ScaleHumanAgeToBioInt(GrowthNodes nodes, int humanAge)
        {
            if (humanAge <= 0)
                return 0;

            float human = humanAge;
            float bio;
            if (human <= LTConstants.HumanBabyStageEndAge)
            {
                bio = human * nodes.BabyEndAge / LTConstants.HumanBabyStageEndAge;
            }
            else if (human <= LTConstants.HumanGrowthMoment1Age)
            {
                bio = nodes.BabyEndAge
                    + (human - LTConstants.HumanBabyStageEndAge)
                    / (LTConstants.HumanGrowthMoment1Age - LTConstants.HumanBabyStageEndAge)
                    * (nodes.Moment1Age - nodes.BabyEndAge);
            }
            else if (human <= LTConstants.HumanGrowthMoment2Age)
            {
                bio = nodes.Moment1Age
                    + (human - LTConstants.HumanGrowthMoment1Age)
                    / (LTConstants.HumanGrowthMoment2Age - LTConstants.HumanGrowthMoment1Age)
                    * (nodes.Moment2Age - nodes.Moment1Age);
            }
            else if (human <= LTConstants.HumanChildStageEndAge)
            {
                bio = nodes.Moment2Age
                    + (human - LTConstants.HumanGrowthMoment2Age)
                    / (LTConstants.HumanChildStageEndAge - LTConstants.HumanGrowthMoment2Age)
                    * (nodes.Moment3Age - nodes.Moment2Age);
            }
            else if (human <= LTConstants.HumanAdultAnchor)
            {
                bio = nodes.Moment3Age
                    + (human - LTConstants.HumanChildStageEndAge)
                    / (LTConstants.HumanAdultAnchor - LTConstants.HumanChildStageEndAge)
                    * (nodes.AdultAnchor - nodes.Moment3Age);
            }
            else
            {
                bio = nodes.AdultAnchor + (human - LTConstants.HumanAdultAnchor) * nodes.Scale;
            }

            return Mathf.CeilToInt(bio);
        }
    }
}
