using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务根节点：校验发放条件（冷却、单实例、可用派系/种族池与可离图地图），
    /// 报价阶段只保存计划，接受后生成老人 + 0–2 名子女并挂接真实来源派系、临时殖民者
    /// （Quest Lodger）、老人工作禁用与“X 天后离开”任务标记（D104 / D107）。
    /// </summary>
    public class QuestNode_Root_LTRetirement : QuestNode
    {
        protected override bool TestRunInt(Slate slate)
        {
            LTRetirementComponent? comp = LTRetirementComponent.Instance;
            if (comp == null || !comp.CanOfferNow())
                return false;
            if (PickValidHomeMap() == null)
                return false;
            if (LTRetirementUtility.BuildFactionPools().Count == 0)
                return false;
            return true;
        }

        protected override void RunInt()
        {
            LTRetirementComponent? comp = LTRetirementComponent.Instance;
            if (comp == null || !comp.CanOfferNow())
                return;

            Map? map = PickValidHomeMap();
            if (map == null)
                return;

            if (!LTRetirementUtility.TryPickPool(out LTRetirementFactionPool pool, out PawnKindDef kind))
                return;

            Quest quest = QuestGen.quest;
            Slate slate = QuestGen.slate;

            int days = Rand.RangeInclusive(LTConstants.RetirementMinStayDays, LTConstants.RetirementMaxStayDays);
            int stayTicks = days * GenDate.TicksPerDay;
            // 子女数量在报价时预先摇定并写入描述；实际 pawn 在玩家接受任务后才生成。
            int plannedChildren = kind.race.race.hasGenders
                ? Rand.RangeInclusive(0, LTConstants.RetirementMaxChildren)
                : 0;
            // 报价时预摇老人性别与短名：名称/介绍即可引用老人名；接受后再按此身份生成老人 pawn。
            Gender plannedGender = LTRetirementUtility.RollElderGender(kind);
            string plannedName = LTRetirementUtility.RollElderName(pool.faction, kind, plannedGender);
            LTRetirementUtility.GetElderPronouns(plannedGender, out string plannedPronoun, out string plannedPossessive);

            slate.Set<string>("elderName", plannedName, false);
            slate.Set<string>("elderPronoun", plannedPronoun, false);
            slate.Set<string>("elderPossessive", plannedPossessive, false);
            slate.Set<int>("childrenCount", plannedChildren, false);
            slate.Set<int>("questDurationTicks", stayTicks, false);
            slate.Set<Faction>("faction", pool.faction, false);
            slate.Set<Map>("map", map, false);

            // D108 / D127：任务面板报酬区沿用原版 Reward_PossibleFutureReward 显示“未知报酬”（本地化由原版提供）；
            // 实际发放由 LTRetirementQuestPart.Complete 调度的隐藏延迟奖励任务执行，抵达信按结局区分谢礼 / 遗产。
            QuestPart_Choice rewardChoice = quest.RewardChoice(null, null);
            QuestPart_Choice.Choice rewardEntry = new QuestPart_Choice.Choice();
            rewardEntry.rewards.Add(new Reward_PossibleFutureReward());
            rewardChoice.choices.Add(rewardEntry);

            // 预先创建并加入缓存（QuestManager 在 Add 时缓存 ExtraFaction part）；
            // affectedPawns 在 PreQuestAccept 生成客人后填充。
            QuestPart_ExtraFaction extra = new QuestPart_ExtraFaction
            {
                affectedPawns = new List<Pawn>(),
                extraFaction = new ExtraFaction(pool.faction, ExtraFactionType.HomeFaction)
            };
            quest.AddPart(extra);

            // D107：老人到达后禁用全部工作（WorkTags.AllWork）；pawns 在 PreQuestAccept 生成老人后填充。
            QuestPart_WorkDisabled elderWorkDisabled = new QuestPart_WorkDisabled
            {
                pawns = new List<Pawn>(),
                disabledWorkTags = WorkTags.AllWork,
                inSignalEnable = quest.InitiateSignal
            };
            quest.AddPart(elderWorkDisabled);

            // D107：到达时加入玩家派系，成为带来源派系 ExtraFaction 的临时殖民者（Quest Lodger）；
            // 逗留期由普通殖民者 AI 控制，不创建任务 Lord。
            QuestPart_LTRetirementArrive arrive = new QuestPart_LTRetirementArrive
            {
                pawns = new List<Pawn>(),
                mapParent = map.Parent,
                arrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn,
                joinPlayer = true,
                sendStandardLetter = false,
                inSignal = quest.InitiateSignal
            };
            quest.AddPart(arrive);

            LTRetirementQuestPart part = new LTRetirementQuestPart
            {
                faction = pool.faction,
                pendingKind = kind,
                plannedChildrenCount = plannedChildren,
                elderName = plannedName,
                elderGender = plannedGender,
                mapParent = map.Parent,
                durationDays = days,
                stayTicks = stayTicks,
                gatherPoint = LTRetirementUtility.FindGatherPoint(map)
            };
            quest.AddPart(part);

            // D107：任务面板与选中成员时显示“X 天后离开”标记。
            QuestPart_LTRetirementMarker marker = new QuestPart_LTRetirementMarker
            {
                inSignalEnable = quest.InitiateSignal
            };
            quest.AddPart(marker);

            LTLogger.Msg(LTLogModule.Retirement,
                $"生成养老任务报价（待玩家接受）：派系 {pool.faction.Name}，预选 kind {kind.defName}，"
                + $"预摇老人 {plannedName}，计划子女 {plannedChildren} 名，目标地图 {map.Parent.LabelCap}，持续 {days} 天。");
        }

        /// <summary>选择可离图的玩家家园地图（D87：口袋/太空地图不发放）。</summary>
        private static Map? PickValidHomeMap()
        {
            if (Current.Game == null)
                return null;

            Map? target = QuestGen_Get.GetMap(false, null, false);
            if (target != null && target.CanEverExit && target.Parent != null)
                return target;

            List<Map> candidates = new List<Map>();
            foreach (Map map in Current.Game.PlayerHomeMaps)
            {
                if (map != null && map.CanEverExit && map.Parent != null)
                    candidates.Add(map);
            }
            return candidates.Count > 0 ? candidates.RandomElement() : null;
        }
    }
}
