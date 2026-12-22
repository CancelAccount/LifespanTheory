using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LifespanTheory
{
    /// <summary>养老任务公共工具（partial）：M17 子女加入请求的隐藏任务轮询与入场。</summary>
    public static partial class LTRetirementUtility
    {
        /// <summary>
        /// 轮询所有进行中的隐藏子女加入任务（QuestPart_LTRetirementJoinOffer），
        /// 由 LTRetirementComponent 每 250 tick 调用，用于窗口超时与失效引用清理（D121 / D123）。
        /// </summary>
        public static void PollJoinOffers(int now)
        {
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = quests.Count - 1; i >= 0; i--)
            {
                Quest quest = quests[i];
                if (quest == null || quest.State != QuestState.Ongoing)
                    continue;
                if (quest.root == null || quest.root.defName != LTConstants.RetirementJoinOfferQuestDefName)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = parts.Count - 1; j >= 0; j--)
                {
                    if (parts[j] is QuestPart_LTRetirementJoinOffer offer)
                        offer.Poll(now);
                }
            }
        }

        /// <summary>
        /// D122：接受加入的子女入场。优先按原版 EdgeWalkIn 从地图边缘步行入场，
        /// 失败时退回随机可行走边缘格 / 贸易落点；极端异常时把未入场的子女退回世界 pawn 避免丢失。
        /// </summary>
        public static bool TryArriveJoinedChild(Pawn pawn, Map map)
        {
            if (pawn == null || map == null)
                return false;

            try
            {
                SpawnJoinedChild(pawn, map);
            }
            catch (Exception ex)
            {
                LTLogger.Error(LTLogModule.Retirement, "子女加入入场异常：" + ex);
                if (!pawn.Spawned && !pawn.Destroyed)
                {
                    try
                    {
                        GenSpawn.Spawn(pawn, DropCellFinder.TradeDropSpot(map), map);
                    }
                    catch (Exception fallbackEx)
                    {
                        LTLogger.Error(LTLogModule.Retirement, "子女加入入场兜底失败：" + fallbackEx);
                    }
                }
            }

            if (!pawn.Spawned && !pawn.IsWorldPawn() && !pawn.Destroyed)
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Decide);
            return pawn.Spawned;
        }

        /// <summary>用原版 EdgeWalkIn 模式把子女生成到玩家地图边缘；不可用或解析落点失败时退回安全落点。</summary>
        private static void SpawnJoinedChild(Pawn pawn, Map map)
        {
            if (pawn.Spawned)
                return;

            IncidentParms parms = new IncidentParms
            {
                target = map,
                spawnCenter = IntVec3.Invalid
            };
            PawnsArrivalModeDef mode = PawnsArrivalModeDefOf.EdgeWalkIn;
            if (mode.Worker.CanUseOnMap(map) && mode.Worker.TryResolveRaidSpawnCenter(parms))
            {
                mode.Worker.Arrive(new List<Pawn> { pawn }, parms);
                if (pawn.Spawned)
                    return;
            }

            IntVec3 cell = CellFinder.TryFindRandomEdgeCellWith(
                (IntVec3 c) => c.Walkable(map) && !c.Roofed(map),
                map, CellFinder.EdgeRoadChance_Hostile, out IntVec3 edgeCell)
                ? edgeCell
                : DropCellFinder.TradeDropSpot(map);
            GenSpawn.Spawn(pawn, cell, map);
        }
    }
}
