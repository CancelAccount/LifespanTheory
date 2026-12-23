using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// D119 / D120：延迟物资奖励隐藏后续任务根节点，对齐原版 QuestNode_Root_RefugeeDelayedReward 的生成期配置：
    /// 在任务生成阶段按市场价值区间生成 Reward_ItemsStandard 物品并挂到 DropPods part；
    /// 延迟计时改用低频 part `QuestPart_LTRetirementDelayedReward`（由组件 TickLongInterval 驱动，
    /// 替代每 tick 的 QuestPart_Delay），到期且玩家拥有家园地图后发信号空投，结束为 Unknown。
    /// 抵达 Letter 按结局区分谢礼 / 遗产（D127）。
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
            // D127：老人活着离开到达的是感谢/谢礼；老人身故（善终 / 老年病）到达的是遗产/安葬费。
            bool elderPassedAway = slate.Get<bool>("elderPassedAway", false);

            // 保留来源派系引用直到任务结束；派系中途被移除时 QuestPart_ReserveFaction / DropPods 会自行清空。
            if (faction != null)
                quest.ReserveFaction(faction);

            int delayTicks = Rand.RangeInclusive(
                LTConstants.RetirementDelayedRewardMinDays,
                LTConstants.RetirementDelayedRewardMaxDays) * GenDate.TicksPerDay;
            slate.Set("rewardDelayTicks", delayTicks);

            // 生成阶段直接生成物品并挂 DropPods / QuestEnd；两者统一等待低频计时 part 的触发信号。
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
            string labelKey = elderPassedAway
                ? LTConstants.RetirementLetterDelayedRewardInheritanceLabelKey
                : LTConstants.RetirementLetterDelayedRewardThanksLabelKey;
            string textKey = elderPassedAway
                ? LTConstants.RetirementLetterDelayedRewardInheritanceTextKey
                : LTConstants.RetirementLetterDelayedRewardThanksTextKey;
            string label = labelKey.Translate(factionName, elderName);
            string text = textKey.Translate(factionName, elderName, rewardsLabel);

            string triggerSignal = QuestGenUtility.HardcodedSignalWithQuestID("LTRetirementRewardReady");
            quest.DropPods(map.Parent, list,
                customLetterLabel: label,
                customLetterText: text,
                sendStandardLetter: true,
                useTradeDropSpot: true,
                destroyItemsOnCleanup: true,
                canRetargetAnyMap: true,
                faction: faction,
                inSignal: triggerSignal);
            QuestGen_End.End(quest, QuestEndOutcome.Unknown, inSignal: triggerSignal);

            // D119 / D120 低频化：替代原版 Quest.Delay（QuestPart_Delay 每 tick 被 QuestTick 调用），
            // deadlineTick 先按生成时刻起算，随后隐藏任务立即 Accept 进入 Ongoing；无家园地图时轮询会继续等待。
            quest.AddPart(new QuestPart_LTRetirementDelayedReward
            {
                deadlineTick = Find.TickManager.TicksGame + delayTicks,
                triggerSignal = triggerSignal
            });
        }
    }
}
