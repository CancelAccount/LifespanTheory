using System.Collections;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 07 成长进度工具：为显式声明 HAR 成年锚且童年骨架标准的外星 Humanlike 种族计算缩放后的成长时间轴，
    /// 启动时改写内存中的生命阶段 / 工作门限 minAge，并提供速率换算、成长点模拟与生成 / UI 判定助手。
    /// 节点公式（D131 / D134）：Scale = 显式成年锚 / 18；Scale > 1 按阶段间隔向上取整（B1=ceil(3S)、
    /// M1=B1+ceil(4S)、M2=M1+ceil(3S)、M3=M2+ceil(3S)）；Scale < 1 绝对就近取整（B1=round(3S)、
    /// M1=round(7S)、M2=round(10S)、M3=round(13S)）；成年锚保持原值。自定义童年阶段逻辑的种族保护跳过。
    /// </summary>
    public static class LTGrowthUtility
    {
        /// <summary>
        /// 命中外星种族的成长节点（按 def 缓存；仅在显式声明且通过标准童年骨架 / 成长配置 / 节点校验的种族上启用）。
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

        /// <summary>判断 pawn 是否为命中外星并返回其成长节点；人类、未声明成年锚、自定义童年逻辑与校验失败种族返回 false。</summary>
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
        /// 青年起点 / 儿童阶段结束年龄：命中外星返回 M3（米莉拉 60；显式 13 标准骨架种族压缩为 9），
        /// 人类与未命中 / 被保护跳过的种族返回原版 13。供 06 加速起点统一使用。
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
        /// 成长段年龄速率换算（D132 / D134）：生物年龄 &lt; 成年锚且不在成长舱内时，
        /// 把原版结果按 (Scale × R(bio / Scale)) / R(bio) 比例换算，使等效年龄按原版曲线推进；
        /// 以比例保留基因因子与其他 mod 的乘性修改。生物年龄 ≥ 成年锚后统一按成年倍率：
        /// 比例 AdultAgingMultiplier / R(bio)，成年锚 ≥ 20 时等价原版，成年锚 &lt; 20 时移除原版
        /// 按原始生物年龄残留的 11–20 岁儿童→成人 ramp，避免显式 13 岁等种族成年后仍以约 3.67× 加速衰老。
        /// </summary>
        public static float AdjustBiologicalTicksPerTick(Pawn pawn, Pawn_AgeTracker tracker, GrowthNodes nodes, float vanillaResult)
        {
            if (pawn.ParentHolder is Building_GrowthVat)
                return vanillaResult;

            float bioAge = tracker.AgeBiologicalYearsFloat;
            float childRate = tracker.ChildAgingMultiplier;
            float adultRate = tracker.AdultAgingMultiplier;

            if (bioAge >= nodes.AdultAnchor)
            {
                float rawRate = VanillaAgingRate(bioAge, childRate, adultRate);
                if (adultRate <= 0f || rawRate <= 0f)
                    return vanillaResult;

                return vanillaResult * (adultRate / rawRate);
            }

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
        /// 构建种族节点：仅支持显式声明 HAR 成年锚（D133，≠18）且通过标准童年骨架、
        /// 标准 HAR 成长配置与节点合法性校验的外星 Humanlike；自定义童年逻辑种族保护跳过（D134）。
        /// </summary>
        private static CacheEntry BuildEntry(ThingDef def)
        {
            if (def?.race == null || def == ThingDefOf.Human || def.defName == "Human")
                return new CacheEntry(false, default);
            if (!LTAgeScaleUtility.IsSupportedRace(def) || !def.race.Humanlike)
                return new CacheEntry(false, default);

            // 仅显式声明的 HAR 成年锚参与 07；未声明 / 回退锚属于种族自有阶段逻辑，直接跳过。
            if (!LTAlienAnchorCapture.TryGetDeclaredAnchor(def, out float anchor))
                return new CacheEntry(false, default);
            if (anchor <= 0f || Mathf.Abs(anchor - LTConstants.HumanAdultAnchor) < LTConstants.StageAgeMatchTolerance)
                return new CacheEntry(false, default);

            // 先让 01 缓存原始成年锚，再执行后面的生命阶段改写。
            LTAgeScaleUtility.AdultAnchorOfRace(def);

            List<LifeStageAge> stages = def.race.lifeStageAges;
            if (stages == null || stages.Count == 0)
                return Skip(def, "无生命阶段");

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

            if (!HasStandardChildhoodLayout(stages, babyIndex, firstChild, lastChild, firstAdult, lastAdult))
                return Skip(def, "自定义童年阶段布局");
            if (!HasStandardGrowthSettings(def))
                return Skip(def, "自定义成长时刻 / 成长系数配置");

            float scale = anchor / LTConstants.HumanAdultAnchor;
            int babyEnd;
            int moment1;
            int moment2;
            int moment3;
            if (scale > 1f)
            {
                // D131：成年锚 > 18，按阶段间隔向上取整，延长等效成长时间。
                babyEnd = Mathf.CeilToInt(LTConstants.HumanBabyStageEndAge * scale);
                moment1 = babyEnd + Mathf.CeilToInt((LTConstants.HumanGrowthMoment1Age - LTConstants.HumanBabyStageEndAge) * scale);
                moment2 = moment1 + Mathf.CeilToInt((LTConstants.HumanGrowthMoment2Age - LTConstants.HumanGrowthMoment1Age) * scale);
                moment3 = moment2 + Mathf.CeilToInt((LTConstants.HumanChildStageEndAge - LTConstants.HumanGrowthMoment2Age) * scale);
            }
            else
            {
                // D134：显式成年锚 < 18，绝对就近取整，贴近人类 3 / 7 / 10 / 13 对应现实时间。
                babyEnd = RoundAge(LTConstants.HumanBabyStageEndAge * scale);
                moment1 = RoundAge(LTConstants.HumanGrowthMoment1Age * scale);
                moment2 = RoundAge(LTConstants.HumanGrowthMoment2Age * scale);
                moment3 = RoundAge(LTConstants.HumanChildStageEndAge * scale);
            }

            if (!AreNodesValid(babyEnd, moment1, moment2, moment3, anchor))
                return Skip(def, $"节点校验失败（{babyEnd}/{moment1}/{moment2}/{moment3}/{anchor:0.##}）");

            int preTeenAge = 0;
            if (lastChild > firstChild && TryGetStageMinAge(stages, lastChild, out float rawPreTeenAge))
            {
                int scaledPreTeen = scale > 1f
                    ? Mathf.CeilToInt(rawPreTeenAge * scale)
                    : RoundAge(rawPreTeenAge * scale);
                preTeenAge = Mathf.Clamp(scaledPreTeen, babyEnd + 1, moment3 - 1);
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

        /// <summary>正数四舍五入（half-up / 远离零）；用于 Scale &lt; 1 的节点与 PreTeen 外观边界。</summary>
        private static int RoundAge(float value)
        {
            return Mathf.FloorToInt(value + 0.5f);
        }

        /// <summary>
        /// 标准童年骨架校验（D134）：4 或 5 个阶段，顺序为 Baby(0) → Child(3) → [PreTeen(3&lt;x&lt;13)] →
        /// Teen(Adult,13) → Adult(Adult,18)，不允许额外阶段（Elder / Ancient）或自定义边界；防止压缩自带童年设计的种族。
        /// </summary>
        private static bool HasStandardChildhoodLayout(
            List<LifeStageAge> stages,
            int babyIndex,
            int firstChild,
            int lastChild,
            int firstAdult,
            int lastAdult)
        {
            if (stages.Count < 4 || stages.Count > 5)
                return false;
            if (babyIndex != 0 || firstChild != 1)
                return false;
            if (lastChild != firstChild && lastChild != firstChild + 1)
                return false;
            if (firstAdult != lastChild + 1 || lastAdult != firstAdult + 1 || lastAdult != stages.Count - 1)
                return false;

            if (!TryGetStageMinAge(stages, 0, out float babyMinAge) || !Approximately(babyMinAge, 0f))
                return false;
            if (!TryGetStageMinAge(stages, firstChild, out float childMinAge)
                || !Approximately(childMinAge, LTConstants.HumanBabyStageEndAge))
                return false;
            if (!TryGetStageMinAge(stages, firstAdult, out float teenMinAge)
                || !Approximately(teenMinAge, LTConstants.HumanChildStageEndAge))
                return false;
            if (!TryGetStageMinAge(stages, lastAdult, out float adultMinAge)
                || !Approximately(adultMinAge, LTConstants.HumanAdultAnchor))
                return false;

            if (lastChild > firstChild)
            {
                if (!TryGetStageMinAge(stages, lastChild, out float preTeenMinAge))
                    return false;
                if (preTeenMinAge <= LTConstants.HumanBabyStageEndAge || preTeenMinAge >= LTConstants.HumanChildStageEndAge)
                    return false;
            }

            return true;
        }

        /// <summary>浮点边界比较：使用统一容差，避免 XML 小数表示误差。</summary>
        private static bool Approximately(float value, float expected)
        {
            return Mathf.Abs(value - expected) <= LTConstants.StageAgeMatchTolerance;
        }

        /// <summary>读取指定阶段 minAge；阶段或其 def 缺失时返回 false。</summary>
        private static bool TryGetStageMinAge(List<LifeStageAge> stages, int index, out float minAge)
        {
            LifeStageAge? stage = stages[index];
            if (stage == null)
            {
                minAge = 0f;
                return false;
            }

            minAge = stage.minAge;
            return true;
        }

        /// <summary>
        /// 标准 HAR 成长配置校验（D134）：`growthAges` 为空或恰为 {7,10,13}，
        /// `growthFactorByAge` 为空；自定义成长时刻 / 成长系数曲线（如 Gerzee、Monolyn）视为自带童年逻辑并跳过。
        /// </summary>
        private static bool HasStandardGrowthSettings(ThingDef def)
        {
            object? alienRace = LTAgeScaleUtility.ReadMember(def, "alienRace");
            object? generalSettings = LTAgeScaleUtility.ReadMember(alienRace, "generalSettings");
            if (generalSettings == null)
                return true;

            if (LTAgeScaleUtility.ReadMember(generalSettings, "growthFactorByAge") != null)
                return false;

            object? growthAges = LTAgeScaleUtility.ReadMember(generalSettings, "growthAges");
            if (growthAges == null)
                return true;
            if (!(growthAges is IEnumerable ages))
                return false;

            int expected1 = Mathf.RoundToInt(LTConstants.HumanGrowthMoment1Age);
            int expected2 = Mathf.RoundToInt(LTConstants.HumanGrowthMoment2Age);
            int expected3 = Mathf.RoundToInt(LTConstants.HumanChildStageEndAge);
            int index = 0;
            foreach (object? item in ages)
            {
                if (!(item is int age))
                    return false;

                int expected = index == 0 ? expected1 : index == 1 ? expected2 : index == 2 ? expected3 : -1;
                if (age != expected)
                    return false;
                index++;
            }

            return index == 3;
        }

        /// <summary>节点合法性校验（D134）：正整数、严格递增、M3 不超过成年锚，并覆盖生成器与文案的最低年龄门槛。</summary>
        private static bool AreNodesValid(int babyEnd, int moment1, int moment2, int moment3, float anchor)
        {
            if (babyEnd < 1)
                return false;
            if (moment1 <= babyEnd || moment2 <= moment1 || moment3 <= moment2)
                return false;
            if (moment3 >= anchor)
                return false;
            if (moment1 < Mathf.RoundToInt(LTConstants.HumanBabyStageEndAge))
                return false;
            if (moment3 < Mathf.RoundToInt(LTConstants.HumanGrowthMoment1Age))
                return false;

            return true;
        }

        /// <summary>记录并跳过不适用 07 的候选种族（仅显式声明且经基础筛选后的种族会走到这里）。</summary>
        private static CacheEntry Skip(ThingDef def, string reason)
        {
            LTLogger.Debug(LTLogModule.Core, $"跳过 07 成长缩放 {def.defName}：{reason}");
            return new CacheEntry(false, default);
        }

        /// <summary>把生命阶段的原始 minAge 映射为缩放后的值：标准骨架各角色精确对应节点，其余边界按 Scale 分支取整。</summary>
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
