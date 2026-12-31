using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务核心 QuestPart（partial）：M17 延迟物资奖励与子女加入请求调度（D119–D123 / D125）。
    /// 在成功结算后创建两个隐藏后续任务：延迟空投「遗产/安葬费」任务，以及承载加入请求与 GC 保留的隐藏任务。
    /// </summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
#if DEBUG
        /// <summary>调试开关（不存档）：置位后下次成功结算时所有符合条件的子女都请求加入，便于验证加入流程。</summary>
        public bool debugForceJoinOffer;

        /// <summary>调试：置位强制所有子女请求加入的标记（下次成功结算生效，不存档）。</summary>
        public void DebugForceJoinOffer()
        {
            debugForceJoinOffer = true;
            LTLogger.Msg(LTLogModule.Retirement, "调试：已开启强制子女加入请求（下次成功结算生效）。");
        }
#endif

        // ================= 价值计算（D120） =================

        /// <summary>D101 / D120：归一化平均心情（无样本按 0.5 兜底，结果钳制到 0–1）。</summary>
        private float NormalizedAverageMood()
        {
            float avg = moodCount > 0
                ? moodSum / moodCount
                : LTConstants.RetirementRewardDefaultAverage;
            return Mathf.Clamp01(avg);
        }

        /// <summary>
        /// D120：奖励基准价值 = 实际停留天数 × 每日基准 × (0.5 + 平均心情) × 难度系数。
        /// 停留天数取 arrivedTick → 完成时刻的实际值，不足下限按 1 天计，避免出现 0 价值空投。
        /// </summary>
        private float ComputeRewardBaseValue(float normAvg, int now)
        {
            int endTick = arrived ? now : arrivedTick;
            float actualDays = Mathf.Max(
                LTConstants.RetirementRewardMinDaysForReward,
                (endTick - arrivedTick) / (float)GenDate.TicksPerDay);
            float difficultyFactor = Find.Storyteller?.difficulty?.EffectiveQuestRewardValueFactor ?? 1f;
            return actualDays
                * LTConstants.RetirementRewardBasePerDay
                * (LTConstants.RetirementRewardMoodMinFactor + normAvg)
                * difficultyFactor;
        }

        // ================= 延迟物资奖励（D119 / D120） =================

        /// <summary>
        /// 创建延迟奖励隐藏后续任务：来源派系已灭亡或隐藏时跳过（D119）；
        /// 价值区间为基准价值 × 0.7–1.3，任务生成即接受（Initiate），延迟到点后空投并结束。
        /// D130：返回延迟计时 part，供子女加入请求在其触发的同一 tick 发信（无可用延迟奖励时返回 null）。
        /// </summary>
        private QuestPart_LTRetirementDelayedReward? ScheduleDelayedReward(float baseValue)
        {
            if (quest == null || faction == null || faction.defeated || faction.Hidden)
                return null;

            QuestScriptDef? def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(
                LTConstants.RetirementDelayedRewardQuestDefName);
            if (def == null)
            {
                LTLogger.Warn(LTLogModule.Retirement,
                    "缺少延迟奖励 QuestScriptDef：" + LTConstants.RetirementDelayedRewardQuestDefName);
                return null;
            }

            FloatRange valueRange = new FloatRange(
                baseValue * LTConstants.RetirementRewardRandomMinFactor,
                baseValue * LTConstants.RetirementRewardRandomMaxFactor);
            Slate slate = new Slate();
            slate.Set("marketValueRange", valueRange);
            slate.Set("faction", faction);
            slate.Set("factionName", faction.Name);
            slate.Set("elderName", LabelOf(elder));
            // D127：记录完成时老人是否已身故，决定抵达 Letter 用「遗产」还是「谢礼/感谢」文案。
            slate.Set("elderPassedAway", elderDead);

            Quest? subQuest = QuestUtility.GenerateQuestAndMakeAvailable(def, slate);
            if (subQuest == null)
            {
                LTLogger.Warn(LTLogModule.Retirement, "延迟奖励后续任务生成失败。");
                return null;
            }
            subQuest.parent = quest;
            subQuest.Accept(null);

            QuestPart_LTRetirementDelayedReward? delayedPart =
                subQuest.GetFirstPartOfType<QuestPart_LTRetirementDelayedReward>();
            if (delayedPart == null)
            {
                LTLogger.Warn(LTLogModule.Retirement,
                    "延迟奖励后续任务缺少 QuestPart_LTRetirementDelayedReward，子女加入请求不等待奖励。");
                return null;
            }

            LTLogger.Msg(LTLogModule.Retirement,
                $"延迟奖励后续任务已创建：价值区间 {valueRange.min:0.#}–{valueRange.max:0.#}，"
                + $"来源派系 {faction.Name}，延迟 {LTConstants.RetirementDelayedRewardMinDays}–"
                + $"{LTConstants.RetirementDelayedRewardMaxDays} 天。");
            return delayedPart;
        }

        // ================= 子女加入请求（D121–D123 / D125） =================

        /// <summary>
        /// 对每名存活、未销毁、未被招募且已安全离图的子女按平均心情独立判定是否请求加入（D121）；
        /// 有请求者时创建隐藏加入任务并由 QuestPart_LTRetirementJoinOffer 保留世界 pawn 防 GC（D123）；
        /// D130：默认不立即发信，而是把隐藏加入任务挂到延迟奖励 part 上，等奖励空投触发的同一 tick 再发请求信；
        /// 无法创建延迟奖励（来源派系失效 / 生成失败）时回退为结算时立即发信。
        /// </summary>
        private void ScheduleJoinOffer(float normAvg, float baseValue, QuestPart_LTRetirementDelayedReward? delayedReward)
        {
            if (quest == null || children.Count == 0)
                return;

            List<Pawn> requesters = new List<Pawn>();
            for (int i = 0; i < children.Count; i++)
            {
                Pawn child = children[i];
                if (child == null || child.Dead || child.Destroyed)
                    continue;
                if (recruited.Contains(child) || !leftSafely.Contains(child))
                    continue;
                bool requestJoin = Rand.Chance(normAvg);
#if DEBUG
                requestJoin |= debugForceJoinOffer;
#endif
                if (requestJoin)
                    requesters.Add(child);
            }
            if (requesters.Count == 0)
                return;

            QuestScriptDef? def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(
                LTConstants.RetirementJoinOfferQuestDefName);
            if (def == null)
            {
                LTLogger.Warn(LTLogModule.Retirement,
                    "缺少子女加入请求 QuestScriptDef：" + LTConstants.RetirementJoinOfferQuestDefName);
                return;
            }

            float propertyValue = baseValue * LTConstants.RetirementJoinPropertyRatio;
            int windowTicks = LTConstants.RetirementJoinOfferWindowHours * GenDate.TicksPerHour;
            Slate slate = new Slate();
            slate.Set("joinPawns", requesters);
            slate.Set("propertyValue", propertyValue);
            slate.Set("windowTicks", windowTicks);
            // JoinOffer / JoinAccepted 文案中的 {1} 为接受子女的殖民地名称（地图据点名，回退玩家派系名）。
            slate.Set("colonyName", mapParent?.Label ?? Faction.OfPlayer.Name);

            Quest? subQuest = QuestUtility.GenerateQuestAndMakeAvailable(def, slate);
            if (subQuest == null)
            {
                LTLogger.Warn(LTLogModule.Retirement, "子女加入请求后续任务生成失败。");
                return;
            }
            subQuest.parent = quest;
            subQuest.Accept(null);

            QuestPart_LTRetirementJoinOffer? offer = subQuest.GetFirstPartOfType<QuestPart_LTRetirementJoinOffer>();
            if (offer == null)
            {
                LTLogger.Warn(LTLogModule.Retirement, "子女加入请求后续任务缺少 QuestPart_LTRetirementJoinOffer。");
                return;
            }
            if (delayedReward != null)
            {
                delayedReward.joinOfferQuest = subQuest;
                LTLogger.Msg(LTLogModule.Retirement,
                    $"子女加入请求已暂存：{requesters.Count} 名（等待与延迟奖励同时发出，"
                    + $"决定窗口 {LTConstants.RetirementJoinOfferWindowHours} 小时，额外财产基准 {propertyValue:0.#}）。");
            }
            else
            {
                offer.SendOfferLetters();
                LTLogger.Msg(LTLogModule.Retirement,
                    $"子女加入请求已立即发出：{requesters.Count} 名（无延迟奖励可联动，"
                    + $"决定窗口 {LTConstants.RetirementJoinOfferWindowHours} 小时，额外财产基准 {propertyValue:0.#}）。");
            }
        }
    }
}
