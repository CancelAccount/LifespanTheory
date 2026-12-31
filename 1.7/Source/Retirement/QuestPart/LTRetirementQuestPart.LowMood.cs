using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务核心 QuestPart（partial）：M18 / D126 低心情失败路径（仿皇权招待任务心情阈值失败）。
    /// 仅判定老人：到达时从 25% / 30% / 35% 等概率抽取阈值，逗留期内连续低于阈值达 40000 tick（约 16.7 小时）
    /// 即走现有 Fail() 流程（不结算好感、不调度延迟奖励与子女加入、剩余成员离图），
    /// 并在离开前按已住天数在老人当前位置留下少量 Reward_ItemsStandard 物资作为住宿费。
    /// </summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        /// <summary>
        /// 由 Poll 每 250 tick 调用：累计老人连续低于阈值的时长；高于阈值、不在场或离开判定阶段则清零；
        /// 累计达到 RetirementLowMoodFailTicks 时触发低心情失败。仅逗留期内生效。
        /// </summary>
        private void CheckLowMoodFailure(int now)
        {
            if (settled || !arrived || stayComplete || leaveAuthorized)
            {
                ResetLowMoodTracking(now);
                return;
            }
            if (elderDead || elder == null || elder.Dead || elder.Destroyed || !elder.Spawned)
            {
                ResetLowMoodTracking(now);
                return;
            }

            if (lowMoodThreshold <= 0f)
                lowMoodThreshold = LTConstants.RetirementLowMoodThresholds.RandomElement();

            int delta = lastLowMoodCheckTick < 0 ? 0 : Mathf.Max(0, now - lastLowMoodCheckTick);
            lastLowMoodCheckTick = now;

            if (elder.needs?.mood == null)
            {
                moodBelowTicks = 0;
                return;
            }

            if (elder.needs.mood.CurLevelPercentage < lowMoodThreshold)
            {
                moodBelowTicks += delta;
                if (moodBelowTicks >= LTConstants.RetirementLowMoodFailTicks)
                    FailLowMood(now);
            }
            else
            {
                moodBelowTicks = 0;
            }
        }

        /// <summary>清零连续低心情计时并刷新检查基准 tick，避免未判定期间（未到达 / 离图 / 住满 / 死亡）累计时长。</summary>
        private void ResetLowMoodTracking(int now)
        {
            moodBelowTicks = 0;
            lastLowMoodCheckTick = now;
        }

        /// <summary>
        /// D126：低心情失败——先生成住宿费物资，再走现有 Fail() 流程（剩余成员离图、失败结束、不结算好感、
        /// 不调度延迟奖励与子女加入），失败信使用低心情专属文案（阈值与住宿费）。
        /// </summary>
        private void FailLowMood(int now)
        {
            if (settled)
                return;

            float feeValue = ComputeLowMoodLodgingFee(now);
            SpawnLowMoodLodgingFee(feeValue);
            string elderLabel = LabelOf(elder);
            string thresholdText = lowMoodThreshold.ToStringPercent();
            // D126 Letter 文案写作「价值约 {2} 白银」，{2} 传纯数值而非含货币符号的 ToStringMoney()。
            string feeText = Mathf.RoundToInt(feeValue).ToString();
            string label = LTConstants.RetirementLetterLowMoodFailedLabelKey.Translate(elderLabel);
            string text = LTConstants.RetirementLetterLowMoodFailedTextKey.Translate(elderLabel, thresholdText, feeText);
            Fail(
                $"老人连续低于最低心情 {lowMoodThreshold:0%} 达 {moodBelowTicks}/{LTConstants.RetirementLowMoodFailTicks} tick，"
                + $"离开并留下住宿费 {feeValue:0.#}",
                label,
                text);
        }

        /// <summary>D126：住宿费价值 = 已住天数（不足 1 天按 1 天）× 每日住宿费基准价值。</summary>
        private float ComputeLowMoodLodgingFee(int now)
        {
            int elapsed = arrived ? now - arrivedTick : 0;
            int days = Mathf.Max(1, Mathf.FloorToInt(elapsed / (float)GenDate.TicksPerDay));
            return days * LTConstants.RetirementLowMoodLodgingFeePerDay;
        }

        /// <summary>
        /// D126：在老人当前所在位置生成市场价值约为 feeValue 的 Reward_ItemsStandard 物资作为住宿费；
        /// 老人不在场或无可用地图时跳过并记录警告（不阻断失败流程）。
        /// </summary>
        private void SpawnLowMoodLodgingFee(float feeValue)
        {
            if (elder == null || !elder.Spawned || elder.Map == null)
            {
                LTLogger.Warn(LTLogModule.Retirement, "低心情失败：老人不在场，跳过住宿费生成。");
                return;
            }
            LTRetirementUtility.SpawnItemPackNear(elder.Map, elder.Position, feeValue, "低心情失败住宿费");
        }

#if DEBUG
        /// <summary>
        /// 调试：立即按当前已住天数触发低心情失败流程（验证住宿费、专属失败 Letter 与成员离图）。
        /// 返回是否成功触发；未到达或已结算时返回 false。
        /// </summary>
        public bool DebugForceLowMoodFailure()
        {
            if (settled || !arrived)
                return false;
            if (lowMoodThreshold <= 0f)
                lowMoodThreshold = LTConstants.RetirementLowMoodThresholds.RandomElement();
            moodBelowTicks = LTConstants.RetirementLowMoodFailTicks;
            FailLowMood(Find.TickManager.TicksGame);
            return true;
        }
#endif
    }
}
