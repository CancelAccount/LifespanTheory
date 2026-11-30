using System;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace RomanceAgePatch
{
    /// <summary>
    /// 年龄折算工具：把绝对生物年龄换算为以人类为基准的「等效年龄」。
    /// 折算方式（D5 / B1）：等效年龄 = 生物年龄 ÷ (本种族成年锚 / 人类成年锚 18)。
    /// </summary>
    public static class RAAgeScaleUtility
    {
        /// <summary>成年锚按 ThingDef 缓存：def 在运行时不可变，避免反复反射。</summary>
        private static readonly Dictionary<ThingDef, float> AnchorCache = new Dictionary<ThingDef, float>();

        /// <summary>
        /// 该 pawn 是否参与本 mod 的折算与门控。
        /// 排除机械体 / 非有机体，以及米莉安系列（D17：其生命阶段与恋爱机制由专用 mod 处理）。
        /// </summary>
        public static bool IsSupported(Pawn pawn)
        {
            if (pawn == null)
                return false;

            RaceProperties race = pawn.RaceProps;
            if (race.IsMechanoid || !race.IsFlesh)
                return false;

            return !pawn.def.defName.StartsWith(RAConstants.MilianDefPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// 计算等效年龄。人类成年锚为 18 时刻度为 1，返回值与生物年龄逐位一致。
        /// </summary>
        public static float EquivalentAge(Pawn pawn)
        {
            float actual = pawn.ageTracker.AgeBiologicalYearsFloat;
            float scale = AdultAnchor(pawn) / RAConstants.HumanAdultAnchor;
            if (scale <= 0f)
                return actual;
            return actual / scale;
        }

        /// <summary>
        /// 取本种族成年锚，按 def 缓存。优先 HAR 的 minAgeForAdulthood（D18，如米莉拉 80）；
        /// 否则回落最后一个 Adult 生命阶段的 minAge（Human 18）；无有效值时返回 0（不折算）。
        /// </summary>
        public static float AdultAnchor(Pawn pawn)
        {
            ThingDef def = pawn.def;
            if (AnchorCache.TryGetValue(def, out float cached))
                return cached;

            float anchor = ResolveAdultAnchor(pawn);
            AnchorCache[def] = anchor;
            if (anchor > 0f)
                RALogger.Debug(RALogModule.Core, $"成年锚 {def.defName} = {anchor}");
            return anchor;
        }

        /// <summary>解析成年锚：HAR 设置优先，生命阶段兜底。</summary>
        private static float ResolveAdultAnchor(Pawn pawn)
        {
            float? harAnchor = TryGetAlienRaceSetting(pawn.def, "minAgeForAdulthood");
            if (harAnchor.HasValue)
                return harAnchor.Value;

            List<LifeStageAge> stages = pawn.RaceProps.lifeStageAges;
            float anchor = 0f;
            for (int i = 0; i < stages.Count; i++)
            {
                LifeStageAge stage = stages[i];
                if (stage?.def != null && stage.def.developmentalStage.Adult())
                    anchor = stage.minAge;
            }
            return anchor;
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

        /// <summary>是否处于幼年阶段（Baby 或 Child）；该阶段一律不参与恋爱（D13）。</summary>
        public static bool IsJuvenile(Pawn pawn) => pawn.DevelopmentalStage.Juvenile();
    }
}
