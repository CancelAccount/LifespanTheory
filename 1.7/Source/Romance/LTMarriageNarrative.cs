using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>跨寿命夫妻的衰老叙事状态：三态互斥，任何时刻每人最多持有一条记忆。</summary>
    public enum LTAgingState
    {
        /// <summary>未进入衰老叙事（含非跨寿命夫妻、配偶缺失、比例未达阈值）。</summary>
        None,

        /// <summary>自己已老、伴侣未老。</summary>
        SelfAging,

        /// <summary>伴侣已老、自己未老。</summary>
        PartnerAging,

        /// <summary>双方都已老。</summary>
        BothAging
    }

    /// <summary>
    /// 夫妻叙事公共层（D23–D25）：统一处理寿命差判定、配偶查询、衰老三态同步，以及婚礼与丧偶记忆的发放。
    /// 婚礼、衰老、丧偶三条链路共用同一阈值与有效寿命口径，避免各处重复计算导致行为漂移。
    /// </summary>
    public static class LTMarriageNarrative
    {
        #region 缓存与常量

        /// <summary>按种族 def 缓存「可能通过生日获得的老年病」集合，运行时只做包含判断。</summary>
        private static readonly Dictionary<ThingDef, HashSet<HediffDef>> BirthdayIllnessCache =
            new Dictionary<ThingDef, HashSet<HediffDef>>();

        /// <summary>三条衰老记忆的 Def 名，供批量清理复用。</summary>
        private static readonly string[] AgingThoughtDefNames =
        {
            LTConstants.AgingSelfThoughtDefName,
            LTConstants.AgingPartnerThoughtDefName,
            LTConstants.AgingBothThoughtDefName
        };

        /// <summary>本 mod 是否启用（设置实例在 mod 构造后必然存在，此处仅做防御性判断）。</summary>
        private static bool Enabled => LTMod.Settings != null && LTMod.Settings.enabled;

        #endregion

        #region 寿命差与配偶

        /// <summary>
        /// 取夫妻双方的有效寿命绝对差；任一方不受支持、寿命异常或差值低于设置阈值时返回 false。
        /// </summary>
        public static bool TryGetLifespanGap(Pawn first, Pawn second, out float gap)
        {
            gap = 0f;
            if (first == null || second == null || LTMod.Settings == null)
                return false;
            // 被第三方 mod 销毁的对象不应再参与寿命计算。
            if (first.Destroyed || second.Destroyed)
                return false;
            if (!LTAgeScaleUtility.IsSupported(first) || !LTAgeScaleUtility.IsSupported(second))
                return false;

            float firstLifespan = LTAgeScaleUtility.EffectiveLifespan(first);
            float secondLifespan = LTAgeScaleUtility.EffectiveLifespan(second);
            if (firstLifespan <= 0f || secondLifespan <= 0f)
                return false;

            gap = Math.Abs(firstLifespan - secondLifespan);
            return gap >= LTMod.Settings.weddingLifespanGapThreshold;
        }

        /// <summary>
        /// 取当前配偶；无配偶、已离婚、配偶已死亡或已被第三方销毁时返回 null。
        /// 原版 Spouse 关系不带 removeOnDeath，Pawn.Destroy 后幸存方仍会持有已销毁对象的引用，
        /// 因此必须先查 Destroyed（且先于 Dead，避免 health 被清空后访问出错）。
        /// </summary>
        public static Pawn? GetSpouse(Pawn pawn)
        {
            if (pawn?.relations == null)
                return null;

            Pawn spouse = pawn.relations.GetFirstDirectRelationPawn(PawnRelationDefOf.Spouse);
            if (spouse == null || spouse.Destroyed || spouse.Dead)
                return null;
            return spouse;
        }

        /// <summary>该 pawn 的生物年龄是否已达到有效寿命的衰老阈值（0.7）。</summary>
        public static bool IsAging(Pawn pawn)
        {
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            if (lifespan <= 0f)
                return false;

            return pawn.ageTracker.AgeBiologicalYearsFloat / lifespan >= LTConstants.AgingThresholdRatio;
        }

        #endregion

        #region 衰老三态

        /// <summary>
        /// 计算该 pawn 当前的衰老叙事状态；仅对「受支持、有存活配偶、寿命差达标」的夫妻生效。
        /// </summary>
        public static LTAgingState ComputeAgingState(Pawn pawn)
        {
            if (!Enabled || pawn == null || pawn.Destroyed || !LTAgeScaleUtility.IsSupported(pawn))
                return LTAgingState.None;

            Pawn? spouse = GetSpouse(pawn);
            if (spouse == null || !TryGetLifespanGap(pawn, spouse, out _))
                return LTAgingState.None;

            bool selfAging = IsAging(pawn);
            bool spouseAging = IsAging(spouse);
            if (selfAging && spouseAging)
                return LTAgingState.BothAging;
            if (selfAging)
                return LTAgingState.SelfAging;
            if (spouseAging)
                return LTAgingState.PartnerAging;
            return LTAgingState.None;
        }

        /// <summary>把衰老状态映射为 ThoughtDef；None 返回 null。</summary>
        public static ThoughtDef? ThoughtDefFor(LTAgingState state)
        {
            string defName;
            switch (state)
            {
                case LTAgingState.SelfAging:
                    defName = LTConstants.AgingSelfThoughtDefName;
                    break;
                case LTAgingState.PartnerAging:
                    defName = LTConstants.AgingPartnerThoughtDefName;
                    break;
                case LTAgingState.BothAging:
                    defName = LTConstants.AgingBothThoughtDefName;
                    break;
                default:
                    return null;
            }
            return DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
        }

        /// <summary>把 ThoughtDef 反查为衰老状态；非衰老 Def 返回 None。</summary>
        public static LTAgingState StateFor(ThoughtDef def)
        {
            if (def == null)
                return LTAgingState.None;
            if (def.defName == LTConstants.AgingSelfThoughtDefName)
                return LTAgingState.SelfAging;
            if (def.defName == LTConstants.AgingPartnerThoughtDefName)
                return LTAgingState.PartnerAging;
            if (def.defName == LTConstants.AgingBothThoughtDefName)
                return LTAgingState.BothAging;
            return LTAgingState.None;
        }

        /// <summary>
        /// 按当前状态同步衰老记忆：移除不匹配的旧记忆并补发目标记忆。
        /// 不原地修改记忆的 def，避免分组与存档错乱。
        /// </summary>
        public static void ReconcileAgingThoughts(Pawn pawn)
        {
            if (pawn == null)
                return;

            MemoryThoughtHandler? memories = pawn.needs?.mood?.thoughts?.memories;
            if (memories == null)
                return;

            ThoughtDef? target = ThoughtDefFor(ComputeAgingState(pawn));
            RemoveAgingThoughtsExcept(memories, target);

            if (target != null && memories.GetFirstMemoryOfDef(target) == null)
                memories.TryGainMemory(target, GetSpouse(pawn));
        }

        /// <summary>同步一对夫妻的衰老记忆（婚礼等双方同时刻变化的场景）。</summary>
        public static void ReconcileAgingThoughts(Pawn first, Pawn second)
        {
            ReconcileAgingThoughts(first);
            ReconcileAgingThoughts(second);
        }

        /// <summary>移除全部衰老记忆（离婚、配偶死亡时调用）。</summary>
        public static void RemoveAllAgingThoughts(Pawn? pawn)
        {
            MemoryThoughtHandler? memories = pawn?.needs?.mood?.thoughts?.memories;
            if (memories == null)
                return;

            for (int i = 0; i < AgingThoughtDefNames.Length; i++)
            {
                ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(AgingThoughtDefNames[i]);
                if (def != null)
                    memories.RemoveMemoriesOfDef(def);
            }
        }

        /// <summary>移除与目标 Def 不一致的衰老记忆。</summary>
        private static void RemoveAgingThoughtsExcept(MemoryThoughtHandler memories, ThoughtDef? keep)
        {
            for (int i = 0; i < AgingThoughtDefNames.Length; i++)
            {
                ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(AgingThoughtDefNames[i]);
                if (def != null && def != keep)
                    memories.RemoveMemoriesOfDef(def);
            }
        }

        #endregion

        #region 婚礼与丧偶

        /// <summary>
        /// 婚礼追加心情（D23）：寿命差达标时，短寿方拿 ShortLived、长寿方拿 LongLived。
        /// </summary>
        public static void GiveWeddingThoughts(Pawn first, Pawn second)
        {
            if (!Enabled || !TryGetLifespanGap(first, second, out float gap))
                return;

            bool firstIsShorter = LTAgeScaleUtility.EffectiveLifespan(first)
                <= LTAgeScaleUtility.EffectiveLifespan(second);
            GiveWeddingThought(first, second, firstIsShorter);
            GiveWeddingThought(second, first, !firstIsShorter);

            LTLogger.Debug(LTLogModule.Patches,
                $"寿命差婚礼触发：{first.LabelShort}/{second.LabelShort}，有效寿命差 {gap:0} 年");
        }

        /// <summary>给单个 pawn 发放对应方向的婚礼记忆。</summary>
        private static void GiveWeddingThought(Pawn pawn, Pawn spouse, bool isShorter)
        {
            string defName = isShorter
                ? LTConstants.WeddingShortLivedThoughtDefName
                : LTConstants.WeddingLongLivedThoughtDefName;
            ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
            if (def == null)
            {
                LTLogger.Warn(LTLogModule.Patches, "未找到婚礼心情 Def：" + defName);
                return;
            }

            pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(def, spouse, null);
        }

        /// <summary>移除双方身上的婚礼记忆（离婚时调用）。</summary>
        public static void RemoveWeddingThoughts(Pawn first, Pawn second)
        {
            RemoveWeddingThought(first, second);
            RemoveWeddingThought(second, first);
        }

        /// <summary>移除单个 pawn 身上针对指定伴侣的婚礼记忆。</summary>
        private static void RemoveWeddingThought(Pawn pawn, Pawn other)
        {
            MemoryThoughtHandler? memories = pawn?.needs?.mood?.thoughts?.memories;
            if (memories == null || other == null)
                return;

            RemoveMemoryWhereOther(memories, LTConstants.WeddingShortLivedThoughtDefName, other);
            RemoveMemoryWhereOther(memories, LTConstants.WeddingLongLivedThoughtDefName, other);
        }

        /// <summary>按 Def 名与伴侣引用移除单条记忆。</summary>
        private static void RemoveMemoryWhereOther(MemoryThoughtHandler memories, string defName, Pawn other)
        {
            ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
            if (def != null)
                memories.RemoveMemoriesOfDefWhereOtherPawnIs(def, other);
        }

        /// <summary>
        /// 丧偶追加心情（D25）：死者较短寿时存活方拿 ShortLived，反之拿 LongLived。
        /// </summary>
        public static void GiveSpouseDiedThought(Pawn victim, Pawn survivor)
        {
            if (!Enabled || victim == null || survivor == null)
                return;
            if (!TryGetLifespanGap(victim, survivor, out _))
                return;

            bool victimWasShorter = LTAgeScaleUtility.EffectiveLifespan(victim)
                <= LTAgeScaleUtility.EffectiveLifespan(survivor);
            string defName = victimWasShorter
                ? LTConstants.SpouseDiedShortLivedThoughtDefName
                : LTConstants.SpouseDiedLongLivedThoughtDefName;
            ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
            if (def == null)
            {
                LTLogger.Warn(LTLogModule.Patches, "未找到丧偶心情 Def：" + defName);
                return;
            }

            survivor.needs?.mood?.thoughts?.memories?.TryGainMemory(def, victim, null);
        }

        #endregion

        #region 老年病计数

        /// <summary>
        /// 统计该 pawn 身上属于其种族生日病（HediffGiver_Birthday）的不同 HediffDef 数量。
        /// 同一疾病装在不同部位只计一次。
        /// </summary>
        public static int CountBirthdayIllnesses(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null)
                return 0;

            HashSet<HediffDef> candidates = BirthdayIllnessesOf(pawn.def);
            if (candidates.Count == 0)
                return 0;

            HashSet<HediffDef> counted = new HashSet<HediffDef>();
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                HediffDef def = hediffs[i].def;
                if (def != null && candidates.Contains(def))
                    counted.Add(def);
            }
            return counted.Count;
        }

        /// <summary>取（并缓存）某一种族可能通过生日获得的老年病集合。</summary>
        private static HashSet<HediffDef> BirthdayIllnessesOf(ThingDef raceDef)
        {
            if (BirthdayIllnessCache.TryGetValue(raceDef, out HashSet<HediffDef>? cached) && cached != null)
                return cached;

            HashSet<HediffDef> set = new HashSet<HediffDef>();
            List<HediffGiverSetDef>? sets = raceDef.race?.hediffGiverSets;
            if (sets != null)
            {
                for (int i = 0; i < sets.Count; i++)
                {
                    List<HediffGiver>? givers = sets[i]?.hediffGivers;
                    if (givers == null)
                        continue;

                    for (int j = 0; j < givers.Count; j++)
                    {
                        if (givers[j] is HediffGiver_Birthday birthday && birthday.hediff != null)
                            set.Add(birthday.hediff);
                    }
                }
            }

            BirthdayIllnessCache[raceDef] = set;
            return set;
        }

        #endregion
    }
}
