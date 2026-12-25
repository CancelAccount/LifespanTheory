using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 年龄折算工具：把绝对生物年龄换算为以人类为基准的「等效年龄」。
    /// 折算方式（D20，三段映射；比例尺 Scale = 成年锚 / 18）：
    ///   儿童段：0–13×Scale         → 0–13；
    ///   青年段：13×Scale–成年锚    → 13–18；
    ///   成年段：成年锚–有效寿命     → 18–80。
    /// 人类（成年 18 / 寿命 80，Scale = 1）为恒等映射；寿命缺失或与成年锚矛盾时回落到单段映射。
    /// </summary>
    public static class LTAgeScaleUtility
    {
        /// <summary>折算基准：成年锚 + 基础寿命，按 def 缓存（def 运行时不可变）。</summary>
        private struct Scale
        {
            public float Adult;
            public float Lifespan;
        }

        private static readonly Dictionary<ThingDef, Scale> Cache = new Dictionary<ThingDef, Scale>();

        /// <summary>
        /// 原始成年锚缓存：07 启动时会改写命中外星种族的 lifeStageAges.minAge（仅有一个 Adult 阶段时会提前到 M3），
        /// 因此成年锚必须在改写前计算并缓存，供后续折算与 07 速率判定继续使用原始锚。
        /// </summary>
        private static readonly Dictionary<ThingDef, float> AdultAnchorCache = new Dictionary<ThingDef, float>();

        /// <summary>
        /// 该 pawn 是否参与本 mod 的折算与门控。
        /// 排除机械体 / 非有机体，以及米莉安系列（D17：其生命阶段与恋爱机制由专用 mod 处理）。
        /// </summary>
        public static bool IsSupported(Pawn pawn)
        {
            return pawn != null && IsSupportedRace(pawn.def);
        }

        /// <summary>按种族 def 判断是否受支持；供任务种族池过滤复用，避免先造 pawn 再校验。</summary>
        public static bool IsSupportedRace(ThingDef def)
        {
            if (def?.race == null)
                return false;

            RaceProperties race = def.race;
            if (race.IsMechanoid || !race.IsFlesh)
                return false;

            return !def.defName.StartsWith(LTConstants.MilianDefPrefix, StringComparison.Ordinal);
        }

        /// <summary>反射读取 HAR 的布尔开关；用于 D95 保留 immuneToAge 等原版/HAR 行为。</summary>
        public static bool HasAlienRaceFlag(ThingDef def, string memberName)
        {
            object? alienRace = ReadMember(def, "alienRace");
            if (alienRace == null)
                return false;

            object? generalSettings = ReadMember(alienRace, "generalSettings");
            object? value = ReadMember(generalSettings, memberName) ?? ReadMember(alienRace, memberName);
            return value is bool flag && flag;
        }

        /// <summary>
        /// 计算等效年龄：三段线性映射（D20，2026-12-25 增加青年段拐点）。人类（18 / 80）返回原值；
        /// 米莉拉（成年 80 / 寿命 750）57.8 岁 → 13（儿童→青年），80 岁 → 18，168 岁 → 约 26 岁。
        /// 有效寿命 = 种族基础寿命 × 个体 LifespanFactor（D21，基因/hediff 可改）。
        /// </summary>
        public static float EquivalentAge(Pawn pawn)
        {
            float actual = pawn.ageTracker.AgeBiologicalYearsFloat;
            Scale scale = ScaleOf(pawn);
            float lifespan = EffectiveLifespan(pawn, scale.Lifespan);

            // 正常情形：成年锚 < 寿命，按儿童段 → 青年段 → 成年段映射到人类 0–13、13–18、18–80。
            if (scale.Adult > 0f && lifespan > scale.Adult)
            {
                // 比例尺：成年锚对应人类成年锚（18 岁）；儿童结束/青年起点按同一比例对应 13 岁。
                float growthScale = scale.Adult / LTConstants.HumanAdultAnchor;
                float childStageEnd = LTConstants.HumanChildStageEndAge * growthScale;

                if (actual <= childStageEnd)
                    return actual / growthScale;

                if (actual <= scale.Adult)
                    return LTConstants.HumanChildStageEndAge
                        + (actual - childStageEnd) / (scale.Adult - childStageEnd)
                        * (LTConstants.HumanAdultAnchor - LTConstants.HumanChildStageEndAge);

                return LTConstants.HumanAdultAnchor
                    + (actual - scale.Adult) / (lifespan - scale.Adult)
                    * (LTConstants.HumanLifeExpectancy - LTConstants.HumanAdultAnchor);
            }

            // 寿命缺失/可疑时优先用成年锚单段折算，最后才用寿命单段折算。
            if (scale.Adult > 0f)
                return actual / scale.Adult * LTConstants.HumanAdultAnchor;

            if (lifespan > 0f)
                return actual / lifespan * LTConstants.HumanLifeExpectancy;

            return actual;
        }

        /// <summary>
        /// 个体有效寿命：种族基础寿命 × LifespanFactor（原版 Instability_Mild 0.8 / Major 0.6）。
        /// 因子异常（≤0）时回落到基础寿命。
        /// </summary>
        private static float EffectiveLifespan(Pawn pawn, float baseLifespan)
        {
            if (baseLifespan <= 0f)
                return 0f;

            float factor = pawn.GetStatValue(StatDefOf.LifespanFactor, true, -1);
            return factor > 0f ? baseLifespan * factor : baseLifespan;
        }

        /// <summary>个体有效寿命（种族基础寿命 × LifespanFactor），供婚礼等模块复用。</summary>
        public static float EffectiveLifespan(Pawn pawn) => EffectiveLifespan(pawn, ScaleOf(pawn).Lifespan);

        /// <summary>取本种族成年锚（HAR 字段优先，生命阶段兜底）。</summary>
        public static float AdultAnchor(Pawn pawn) => ScaleOf(pawn).Adult;

        /// <summary>
        /// 按种族 def 取成年锚（HAR 优先、最后一个 Adult 阶段 minAge 兜底）。
        /// 供 07 在启动时计算成长节点并改写阶段 minAge 时复用，不依赖 Pawn 实例。
        /// </summary>
        internal static float AdultAnchorOfRace(ThingDef def)
        {
            if (def?.race == null)
                return 0f;

            if (AdultAnchorCache.TryGetValue(def, out float cached))
                return cached;

            float? harAnchor = TryGetAlienRaceSetting(def, "minAgeForAdulthood");
            float anchor;
            if (harAnchor.HasValue)
            {
                anchor = harAnchor.Value;
            }
            else
            {
                anchor = 0f;
                List<LifeStageAge> stages = def.race.lifeStageAges;
                for (int i = 0; i < stages.Count; i++)
                {
                    LifeStageAge stage = stages[i];
                    if (stage?.def != null && stage.def.developmentalStage.Adult())
                        anchor = stage.minAge;
                }
            }

            AdultAnchorCache[def] = anchor;
            return anchor;
        }

        /// <summary>
        /// 成长比例尺 = 成年锚 / 人类成年锚（18）；成年锚缺失时按 1（人类）处理。
        /// 把原版人类成长节点等比映射到目标种族，供 06 青年起点与 07 成长缩放复用。
        /// </summary>
        public static float GrowthScale(Pawn pawn)
        {
            float adult = ScaleOf(pawn).Adult;
            return adult > 0f ? adult / LTConstants.HumanAdultAnchor : 1f;
        }

        /// <summary>
        /// 青年起点 / 儿童阶段结束年龄：委托 07 成长节点 M3（命中外星返回各阶段间隔向上取整后的 M3，
        /// 如米莉拉 60；人类与成年锚不高于 18 的种族返回原版 13），供 06 加速起点统一使用。
        /// </summary>
        public static float YouthStartAge(Pawn pawn) => LTGrowthUtility.YouthStartAge(pawn);

        /// <summary>取折算基准（成年锚 + 寿命），按 def 缓存并输出一次调试日志。</summary>
        private static Scale ScaleOf(Pawn pawn)
        {
            ThingDef def = pawn.def;
            if (Cache.TryGetValue(def, out Scale cached))
                return cached;

            Scale scale = new Scale
            {
                Adult = AdultAnchorOfRace(def),
                Lifespan = pawn.RaceProps.lifeExpectancy
            };
            Cache[def] = scale;
            LTLogger.Debug(LTLogModule.Core,
                $"折算基准 {def.defName}：成年 {scale.Adult:0.##} / 基础寿命 {scale.Lifespan:0.##}");
            return scale;
        }

        /// <summary>
        /// 反射读取 HAR 的 alienRace.generalSettings 下同名字段 / 属性。
        /// 不硬引用 AlienRace.dll，未安装 HAR 或字段缺失时返回 null，回落到生命阶段锚。
        /// </summary>
        private static float? TryGetAlienRaceSetting(ThingDef def, string memberName)
        {
            object? alienRace = ReadMember(def, "alienRace");
            object? generalSettings = ReadMember(alienRace, "generalSettings");
            object? value = ReadMember(generalSettings, memberName);

            if (value is int intValue && intValue > 0)
                return intValue;
            if (value is float floatValue && floatValue > 0f)
                return floatValue;
            return null;
        }

        /// <summary>按名称（忽略大小写）读取 public 实例字段或属性。</summary>
        private static object? ReadMember(object? target, string name)
        {
            if (target == null)
                return null;

            Type type = target.GetType();
            FieldInfo? field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field != null)
                return field.GetValue(target);

            PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property != null && property.CanRead)
                return property.GetValue(target);

            return null;
        }

        /// <summary>
        /// 该 pawn 的生物年龄是否已达到有效寿命的衰老阈值（0.7）。
        /// 生物年龄停止增长者（如 Biotech 不老基因在 18.5 岁后把 tick 因子降为 0）不再衰老，
        /// 即使当前比例已过阈值也不进入衰老叙事。
        /// 由 03 的 LTMarriageNarrative 上移至此，供 03 与 04 共用（04 的实施约定）。
        /// </summary>
        public static bool IsAging(Pawn pawn)
        {
            return IsAging(pawn, EffectiveLifespan(pawn));
        }

        /// <summary>
        /// 使用已算好的有效寿命判定衰老状态；供一次对账中复用同一结果、避免重复 GetStatValue。
        /// </summary>
        public static bool IsAging(Pawn pawn, float lifespan)
        {
            if (pawn?.ageTracker == null)
                return false;

            // 覆盖不老基因、以及其它把生物年龄增长因子压到 0 的来源。
            if (pawn.ageTracker.BiologicalTicksPerTick <= 0f)
                return false;

            if (lifespan <= 0f)
                return false;

            return pawn.ageTracker.AgeBiologicalYearsFloat / lifespan >= LTConstants.AgingThresholdRatio;
        }

        /// <summary>是否处于幼年阶段（Baby 或 Child）；该阶段一律不参与恋爱（D13）。</summary>
        public static bool IsJuvenile(Pawn pawn) => pawn.DevelopmentalStage.Juvenile();
    }
}
