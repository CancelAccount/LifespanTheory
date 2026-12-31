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
        /// 轮询进行中的隐藏延迟奖励任务（QuestPart_LTRetirementDelayedReward），
        /// 由 LTRetirementComponent 每 TickLongInterval（2000 tick）调用：到期且存在玩家家园地图后
        /// 发送触发信号，由任务内已有 QuestPart_DropPods 与 QuestPart_QuestEnd 完成空投与结束。
        /// </summary>
        public static void PollDelayedRewards(int now)
        {
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = quests.Count - 1; i >= 0; i--)
            {
                Quest quest = quests[i];
                if (quest == null || quest.State != QuestState.Ongoing || quest.root == null)
                    continue;
                if (quest.root.defName != LTConstants.RetirementDelayedRewardQuestDefName)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = parts.Count - 1; j >= 0; j--)
                {
                    if (parts[j] is QuestPart_LTRetirementDelayedReward delayed)
                        delayed.TryTrigger(now);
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

            IncidentParms parms = new()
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
            // 极端封闭 / 无 TradeDropSpot 的箱庭地图：再退到原版随机落点，仍无效则只记录警告，
            // 避免以 IntVec3.Invalid 调 GenSpawn；专门适配留待实际反馈。
            if (!cell.IsValid)
                cell = DropCellFinder.RandomDropSpot(map);
            if (!cell.IsValid)
            {
                LTLogger.Warn(LTLogModule.Retirement, "子女加入入场：地图无可用落点，跳过生成。");
                return;
            }

            GenSpawn.Spawn(pawn, cell, map);
        }

        /// <summary>
        /// D122 / D126：按固定市场价值生成 Reward_ItemsStandard 物资包并散落到指定地图格附近地面；
        /// 子女加入带入财产与低心情失败住宿费共用。生成结果为空时跳过不报错。
        /// </summary>
        public static void SpawnItemPackNear(Map map, IntVec3 cell, float marketValue, string logContext)
        {
            if (map == null || marketValue <= 0f)
                return;

            ThingSetMakerParams parms = new()
            {
                totalMarketValueRange = new FloatRange(marketValue, marketValue),
                qualityGenerator = QualityGenerator.Reward
            };
            List<Thing> items = ThingSetMakerDefOf.Reward_ItemsStandard.root.Generate(parms);
            if (items == null || items.Count == 0)
                return;

            for (int i = 0; i < items.Count; i++)
            {
                Thing item = items[i];
                if (item == null || item.Destroyed)
                    continue;
                if (!GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near) && !item.Destroyed)
                    GenSpawn.Spawn(item, cell, map);
            }
            LTLogger.Msg(LTLogModule.Retirement, $"{logContext}：生成 {items.Count} 件物资（市场价值 {marketValue:0.#}）。");
        }
        /// <summary>
        /// D122：按固定市场价值生成 Reward_ItemsStandard 物资并放入指定 pawn 的物品栏；
        /// 个别物品无法放入物品栏时退回散落到 pawn 所在格附近地面，避免丢失。
        /// </summary>
        public static void GiveItemPackToPawn(Pawn pawn, float marketValue, string logContext)
        {
            if (pawn == null || marketValue <= 0f)
                return;

            ThingSetMakerParams parms = new()
            {
                totalMarketValueRange = new FloatRange(marketValue, marketValue),
                qualityGenerator = QualityGenerator.Reward
            };
            List<Thing> items = ThingSetMakerDefOf.Reward_ItemsStandard.root.Generate(parms);
            if (items == null || items.Count == 0)
                return;

            int added = 0;
            int dropped = 0;
            for (int i = 0; i < items.Count; i++)
            {
                Thing item = items[i];
                if (item == null || item.Destroyed)
                    continue;
                if (pawn.inventory != null && pawn.inventory.innerContainer.TryAdd(item, true))
                {
                    added++;
                    continue;
                }
                if (pawn.Spawned && pawn.Map != null)
                {
                    if (GenPlace.TryPlaceThing(item, pawn.Position, pawn.Map, ThingPlaceMode.Near))
                    {
                        dropped++;
                        continue;
                    }
                    if (!item.Destroyed)
                    {
                        GenSpawn.Spawn(item, pawn.Position, pawn.Map);
                        dropped++;
                    }
                }
            }
            LTLogger.Msg(LTLogModule.Retirement,
                $"{logContext}：生成 {items.Count} 件物资（市场价值 {marketValue:0.#}），放入物品栏 {added} 件，掉落地面 {dropped} 件。");
        }
    }
}
