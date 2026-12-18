using System;
using System.Collections.Generic;
using System.Text;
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

        /// <summary>
        /// 衰老与丧偶 ThoughtDef 静态缓存：Def 在运行期不变，避免周期对账反复查 DefDatabase。
        /// </summary>
        private static ThoughtDef? agingSelfDef;
        private static ThoughtDef? agingPartnerDef;
        private static ThoughtDef? agingBothDef;
        private static ThoughtDef? widowShortDef;
        private static ThoughtDef? widowLongDef;

        /// <summary>按需解析并缓存一个 ThoughtDef；Def 缺失时每次重试（返回 null）。</summary>
        private static ThoughtDef? ResolveDef(ref ThoughtDef? cache, string defName)
        {
            return cache ??= DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
        }

        /// <summary>本 mod 是否启用（设置实例在 mod 构造后必然存在，此处仅做防御性判断）。</summary>
        private static bool Enabled => LTMod.ScaleEnabled;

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
        /// 判断一条直接关系是否指向仍健在的配偶；过滤 Destroyed 且先于 Dead，
        /// 避免被第三方 mod 销毁的配偶（原版 Spouse 关系不带 removeOnDeath）被误当成存活。
        /// </summary>
        private static bool IsLiveSpouse(DirectPawnRelation relation, out Pawn? spouse)
        {
            spouse = null;
            if (relation.def != PawnRelationDefOf.Spouse)
                return false;

            Pawn? other = relation.otherPawn;
            if (other == null || other.Destroyed || other.Dead)
                return false;

            spouse = other;
            return true;
        }

        /// <summary>
        /// 取全部存活配偶（多配偶文化下可能有多人）。
        /// 每次返回新列表：调用方可能在遍历期间触发记忆增删。周期对账等高频路径直接遍历 DirectRelations，不走本方法。
        /// </summary>
        public static List<Pawn> GetSpouses(Pawn? pawn)
        {
            var result = new List<Pawn>();
            if (pawn?.relations == null)
                return result;

            List<DirectPawnRelation> relations = pawn.relations.DirectRelations;
            for (int i = 0; i < relations.Count; i++)
            {
                if (IsLiveSpouse(relations[i], out Pawn? other) && other != null)
                    result.Add(other);
            }
            return result;
        }

        // IsAging 已上移到 LTAgeScaleUtility（04 的实施约定），供 03 与 04 共用，行为不变。

        #endregion

        #region 衰老三态

        /// <summary>
        /// 计算该 pawn 相对指定配偶的衰老叙事状态。
        /// 多配偶文化下每个配偶独立判定，同一 pawn 可同时持有多条不同对象的记忆。
        /// 必须校验对方仍是当前配偶，否则离婚后双方仍在世时会继续被判为 Both。
        /// </summary>
        public static LTAgingState ComputeAgingState(Pawn? pawn, Pawn? spouse)
        {
            if (!Enabled || pawn == null || pawn.Destroyed || !LTAgeScaleUtility.IsSupported(pawn))
                return LTAgingState.None;
            if (spouse == null || spouse.Destroyed || spouse.Dead)
                return LTAgingState.None;
            if (pawn.relations == null
                || !pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, spouse))
                return LTAgingState.None;
            if (!LTAgeScaleUtility.IsSupported(spouse))
                return LTAgingState.None;

            // 与 TryGetLifespanGap 同口径，但有效寿命只取一次并复用于 IsAging，减少重复 GetStatValue。
            float pawnLifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            float spouseLifespan = LTAgeScaleUtility.EffectiveLifespan(spouse);
            if (pawnLifespan <= 0f || spouseLifespan <= 0f)
                return LTAgingState.None;
            if (!(Math.Abs(pawnLifespan - spouseLifespan) >= LTMod.Settings.weddingLifespanGapThreshold))
                return LTAgingState.None;

            bool selfAging = LTAgeScaleUtility.IsAging(pawn, pawnLifespan);
            bool spouseAging = LTAgeScaleUtility.IsAging(spouse, spouseLifespan);
            if (selfAging && spouseAging)
                return LTAgingState.BothAging;
            if (selfAging)
                return LTAgingState.SelfAging;
            if (spouseAging)
                return LTAgingState.PartnerAging;
            return LTAgingState.None;
        }

        /// <summary>把衰老状态映射为 ThoughtDef；None 返回 null。Def 解析结果静态缓存。</summary>
        public static ThoughtDef? ThoughtDefFor(LTAgingState state)
        {
            switch (state)
            {
                case LTAgingState.SelfAging:
                    return ResolveDef(ref agingSelfDef, LTConstants.AgingSelfThoughtDefName);
                case LTAgingState.PartnerAging:
                    return ResolveDef(ref agingPartnerDef, LTConstants.AgingPartnerThoughtDefName);
                case LTAgingState.BothAging:
                    return ResolveDef(ref agingBothDef, LTConstants.AgingBothThoughtDefName);
                default:
                    return null;
            }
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
        /// 同步衰老记忆：Partner / Both 按配偶各一条；Self 合并为一条（锚定第一个未老配偶），
        /// 文案由 LTThought_Aging 拼接全部未老配偶名，避免多配偶下出现多条重复的「我日渐憔悴」。
        /// 不原地修改记忆的 def，避免分组与存档错乱。
        /// </summary>
        public static void ReconcileAgingThoughts(Pawn? pawn)
        {
            if (pawn == null)
                return;

            MemoryThoughtHandler? memories = pawn.needs?.mood?.thoughts?.memories;
            if (memories == null)
                return;

            // 直接遍历 DirectRelations，避免每轮为 GetSpouses 分配新列表（周期对账每 150 tick 调用）。
            List<DirectPawnRelation>? relations = pawn.relations?.DirectRelations;
            bool enabled = Enabled;

            // Self 锚点：第一个处于「自己老、对方未老」状态的配偶。
            Pawn? selfAnchor = null;
            if (enabled && relations != null)
            {
                for (int i = 0; i < relations.Count; i++)
                {
                    if (!IsLiveSpouse(relations[i], out Pawn? spouse) || spouse == null)
                        continue;

                    if (ComputeAgingState(pawn, spouse) == LTAgingState.SelfAging)
                    {
                        selfAnchor = spouse;
                        break;
                    }
                }
            }

            // 1) 清理：对象失效、状态不符；Self 只保留锚定那一条。
            // 关闭折算时 enabled=false、selfAnchor 为 null，已有衰老记忆会被一并清理。
            List<Thought_Memory> all = memories.Memories;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Thought_Memory memory = all[i];
                LTAgingState current = StateFor(memory.def);
                if (current == LTAgingState.None)
                    continue;

                if (current == LTAgingState.SelfAging)
                {
                    if (selfAnchor == null || memory.otherPawn != selfAnchor)
                        memories.RemoveMemory(memory);
                    continue;
                }

                LTAgingState desired = memory.otherPawn != null
                    ? ComputeAgingState(pawn, memory.otherPawn)
                    : LTAgingState.None;
                if (desired == LTAgingState.None || desired != current)
                    memories.RemoveMemory(memory);
            }

            if (!enabled || relations == null)
                return;

            // 2) 补发 Self（单条）。
            if (selfAnchor != null)
            {
                ThoughtDef? selfDef = ThoughtDefFor(LTAgingState.SelfAging);
                if (selfDef != null && !HasAgingMemory(memories, selfDef, selfAnchor))
                    memories.TryGainMemory(selfDef, selfAnchor);
            }

            // 3) 补发 Partner / Both（逐配偶）。
            for (int i = 0; i < relations.Count; i++)
            {
                if (!IsLiveSpouse(relations[i], out Pawn? spouse) || spouse == null)
                    continue;

                LTAgingState state = ComputeAgingState(pawn, spouse);
                if (state != LTAgingState.PartnerAging && state != LTAgingState.BothAging)
                    continue;

                ThoughtDef? def = ThoughtDefFor(state);
                if (def != null && !HasAgingMemory(memories, def, spouse))
                    memories.TryGainMemory(def, spouse);
            }
        }

        /// <summary>是否存在至少一个未老配偶（即 Self 记忆应存在）。直接遍历 DirectRelations，零列表分配。</summary>
        public static bool HasAgingSelf(Pawn? pawn)
        {
            if (pawn?.relations == null)
                return false;

            List<DirectPawnRelation> relations = pawn.relations.DirectRelations;
            for (int i = 0; i < relations.Count; i++)
            {
                if (!IsLiveSpouse(relations[i], out Pawn? spouse) || spouse == null)
                    continue;

                if (ComputeAgingState(pawn, spouse) == LTAgingState.SelfAging)
                    return true;
            }
            return false;
        }

        /// <summary>拼接全部未老配偶的短名，供 Self 描述使用；无对象时返回空串。仅在确有未老配偶时分配。</summary>
        public static string BuildUnagedSpouseNames(Pawn? pawn)
        {
            if (pawn?.relations == null)
                return string.Empty;

            List<DirectPawnRelation> relations = pawn.relations.DirectRelations;
            StringBuilder? builder = null;
            string? separator = null;
            for (int i = 0; i < relations.Count; i++)
            {
                if (!IsLiveSpouse(relations[i], out Pawn? spouse) || spouse == null)
                    continue;

                if (ComputeAgingState(pawn, spouse) != LTAgingState.SelfAging)
                    continue;

                if (builder == null)
                {
                    builder = new StringBuilder();
                    separator = "LT.Aging.Self.Separator".Translate().Resolve();
                }
                else
                {
                    builder.Append(separator);
                }
                builder.Append(spouse.LabelShort);
            }
            return builder == null ? string.Empty : builder.ToString();
        }

        /// <summary>同步一对夫妻的衰老记忆（婚礼等双方同时刻变化的场景）。</summary>
        public static void ReconcileAgingThoughts(Pawn first, Pawn second)
        {
            ReconcileAgingThoughts(first);
            ReconcileAgingThoughts(second);
        }

        /// <summary>该 pawn 是否已持有针对指定配偶的指定衰老记忆。</summary>
        private static bool HasAgingMemory(MemoryThoughtHandler memories, ThoughtDef def, Pawn spouse)
        {
            List<Thought_Memory> all = memories.Memories;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].def == def && all[i].otherPawn == spouse)
                    return true;
            }
            return false;
        }

        /// <summary>移除该 pawn 身上针对指定配偶的衰老记忆（离婚、配偶死亡时调用）。</summary>
        public static void RemoveAgingThoughtsFor(Pawn? pawn, Pawn? other)
        {
            MemoryThoughtHandler? memories = pawn?.needs?.mood?.thoughts?.memories;
            if (memories == null || other == null)
                return;

            for (int i = 0; i < AgingThoughtDefNames.Length; i++)
            {
                ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(AgingThoughtDefNames[i]);
                if (def != null)
                    memories.RemoveMemoriesOfDefWhereOtherPawnIs(def, other);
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

        /// <summary>
        /// 配偶复活后的即时清理：按每个配偶移除双方的丧偶记忆，并立即重算衰老状态。
        /// 复活机械液、死亡回避等路径最终都会调用 ResurrectionUtility.TryResurrect。
        /// </summary>
        public static void ReconcileAfterResurrection(Pawn resurrected)
        {
            if (resurrected == null)
                return;

            List<Pawn> spouses = GetSpouses(resurrected);
            for (int i = 0; i < spouses.Count; i++)
            {
                Pawn spouse = spouses[i];
                RemoveWidowThoughts(resurrected, spouse);
                RemoveWidowThoughts(spouse, resurrected);
                ReconcileAgingThoughts(spouse);
            }

            ReconcileAgingThoughts(resurrected);
        }

        /// <summary>
        /// 周期兜底：逐条检查丧偶记忆，若其对象已复活且仍是配偶则移除。
        /// 按记忆自身的 otherPawn 判断，多配偶下不会误清其它配偶的记录。
        /// </summary>
        public static void ReconcileWidowThoughts(Pawn? pawn)
        {
            if (pawn == null)
                return;

            MemoryThoughtHandler? memories = pawn.needs?.mood?.thoughts?.memories;
            if (memories == null)
                return;

            ThoughtDef? shortDef = ResolveDef(ref widowShortDef, LTConstants.SpouseDiedShortLivedThoughtDefName);
            ThoughtDef? longDef = ResolveDef(ref widowLongDef, LTConstants.SpouseDiedLongLivedThoughtDefName);
            if (shortDef == null && longDef == null)
                return;

            List<Thought_Memory> all = memories.Memories;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Thought_Memory memory = all[i];
                bool isWidow = (shortDef != null && memory.def == shortDef)
                    || (longDef != null && memory.def == longDef);
                if (!isWidow)
                    continue;

                Pawn? other = memory.otherPawn;
                if (other != null && !other.Destroyed && !other.Dead
                    && pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, other))
                {
                    memories.RemoveMemory(memory);
                }
            }
        }

        /// <summary>移除 pawn 身上针对指定伴侣的两条丧偶记忆。</summary>
        private static void RemoveWidowThoughts(Pawn pawn, Pawn? other)
        {
            MemoryThoughtHandler? memories = pawn?.needs?.mood?.thoughts?.memories;
            if (memories == null || other == null)
                return;

            RemoveMemoryWhereOther(memories, LTConstants.SpouseDiedShortLivedThoughtDefName, other);
            RemoveMemoryWhereOther(memories, LTConstants.SpouseDiedLongLivedThoughtDefName, other);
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
