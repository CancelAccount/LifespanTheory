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

    /// <summary>养老任务公共工具：派系/种族池、客人生成、老年病死因、送葬轻量门控与墓地选址。</summary>
    public static partial class LTRetirementUtility
    {
        /// <summary>生成相对年龄老年伤时置位的上下文标记；Patch_LTRetirementOldAge 读取。</summary>
        public static int RelativeOldAgeGenerationDepth;

        // ================= 任务与成员查找 =================

        /// <summary>查找包含指定 pawn 的进行中养老任务 part（只扫活跃任务，跳过历史任务）。</summary>
        public static LTRetirementQuestPart? FindActivePartForPawn(Pawn pawn)
        {
            if (pawn == null)
                return null;

            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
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

        /// <summary>查找当前进行中的养老任务 part（单实例，取第一个；只扫活跃任务，跳过历史任务）。</summary>
        public static LTRetirementQuestPart? FindActivePart()
        {
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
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

        /// <summary>D129：查找当前正在送葬、目标墓地格与地图匹配的养老任务 part（供坟墓建成瞬间锁定墓主）。</summary>
        public static LTRetirementQuestPart? FindBurialPartAt(Map map, IntVec3 cell)
        {
            if (map == null || !cell.IsValid)
                return null;

            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (quest.State != QuestState.Ongoing)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is LTRetirementQuestPart part
                        && !part.settled
                        && part.burialPending
                        && part.graveCell == cell
                        && part.mapParent?.Map == map)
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
    }
}
