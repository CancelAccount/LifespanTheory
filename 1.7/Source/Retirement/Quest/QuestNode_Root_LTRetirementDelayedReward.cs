using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// D119 / D120：延迟物资奖励隐藏后续任务根节点，对齐原版 QuestNode_Root_RefugeeDelayedReward：
    /// 在任务生成阶段按市场价值区间生成 Reward_ItemsStandard 物品并挂到 DropPods part，
    /// 延迟 5–20 天（无主地图时等待）后空投，使用自定义「遗产/安葬费」Letter 文案，结束为 Unknown。
    /// </summary>
    public class QuestNode_Root_LTRetirementDelayedReward : QuestNode
    {
        /// <summary>校验价值区间存在且存在可用玩家地图；来源派系可为空（延迟期间失效时按无派系空投）。</summary>
        protected override bool TestRunInt(Slate slate)
        {
            return slate.TryGet<FloatRange>("marketValueRange", out _) && QuestGen_Get.GetMap() != null;
        }

        /// <summary>创建延迟奖励任务：注册延迟、生成奖励物品与 DropPods，并设置空投完成后的结束节点。</summary>
        protected override void RunInt()
        {
            Quest quest = QuestGen.quest;
            Slate slate = QuestGen.slate;
            Map? map = QuestGen_Get.GetMap() ?? Find.AnyPlayerHomeMap;
            if (map == null)
            {
                // 无可用玩家地图：生成一个在 Initiate 时立即结束的空隐藏任务，避免遗留无 part 的悬空任务。
                QuestGen_End.End(quest, QuestEndOutcome.Unknown);
                return;
            }

            FloatRange marketValueRange = slate.Get<FloatRange>("marketValueRange");
            Faction? faction = slate.TryGet<Faction>("faction", out Faction? f) ? f : null;
            string elderName = slate.Get<string>("elderName", string.Empty);
            string factionName = slate.Get<string>("factionName", string.Empty);

            // 保留来源派系引用直到任务结束；派系中途被移除时 QuestPart_ReserveFaction / DropPods 会自行清空。
            if (faction != null)
                quest.ReserveFaction(faction);

            int delayTicks = Rand.RangeInclusive(
                LTConstants.RetirementDelayedRewardMinDays,
                LTConstants.RetirementDelayedRewardMaxDays) * GenDate.TicksPerDay;
            slate.Set("rewardDelayTicks", delayTicks);

            // 注意：QuestGen.Delay 的 inner 在任务生成阶段立即执行（负责生成物品并挂 DropPods），
            // DropPods 与 QuestEnd part 的 inSignal 会被设为 Delay 的完成信号，实际空投发生在延迟到期后。
            quest.Delay(delayTicks, () =>
            {
                ThingSetMakerParams parms = new ThingSetMakerParams
                {
                    totalMarketValueRange = marketValueRange,
                    qualityGenerator = QualityGenerator.Reward,
                    makingFaction = faction
                };
                List<Thing> list = ThingSetMakerDefOf.Reward_ItemsStandard.root.Generate(parms);
                if (list == null || list.Count == 0)
                {
                    LTLogger.Warn(LTLogModule.Retirement, "延迟奖励物品生成结果为空，跳过空投并结束后续任务。");
                    QuestGen_End.End(quest, QuestEndOutcome.Unknown);
                    return;
                }

                string rewardsLabel = GenLabel.ThingsLabel(list);
                slate.Set("listOfRewards", rewardsLabel);
                string label = LTConstants.RetirementLetterDelayedRewardLabelKey.Translate(factionName, elderName);
                string text = LTConstants.RetirementLetterDelayedRewardTextKey.Translate(factionName, elderName, rewardsLabel);
                quest.DropPods(map.Parent, list,
                    customLetterLabel: label,
                    customLetterText: text,
                    sendStandardLetter: true,
                    useTradeDropSpot: true,
                    destroyItemsOnCleanup: true,
                    canRetargetAnyMap: true,
                    faction: faction);
                QuestGen_End.End(quest, QuestEndOutcome.Unknown);
            },
                debugLabel: LTConstants.RetirementDelayedRewardQuestDefName,
                signalListenMode: QuestPart.SignalListenMode.OngoingOnly,
                waitUntilPlayerHasHomeMap: true);
        }
    }
}
