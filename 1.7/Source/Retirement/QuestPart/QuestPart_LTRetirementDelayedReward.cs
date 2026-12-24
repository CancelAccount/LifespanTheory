using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 延迟奖励隐藏任务的低频计时 part（M17 / D119 / D120 / D130）：
    /// 取代原版 QuestPart_Delay（Quest.QuestTick 每 tick 调用一次 QuestPartTick），
    /// 由 LTRetirementComponent 以 GenTicks.TickLongInterval（2000 tick）驱动；
    /// 到期且玩家拥有家园地图时发送 triggerSignal，触发任务内已有的 QuestPart_DropPods 与 QuestPart_QuestEnd，
    /// 并在同一 tick 激活关联的子女加入请求信（D130）。
    /// 触发滞后不超过一个轮询周期（约 0.8 游戏小时），相对 5–20 天延迟无感知。
    /// </summary>
    public class QuestPart_LTRetirementDelayedReward : QuestPart
    {
        /// <summary>到期 tick（TicksGame）；到达且存在玩家家园地图后发送触发信号。</summary>
        public int deadlineTick;

        /// <summary>触发空投与任务结束的信号名（生成时由 QuestGenUtility.HardcodedSignalWithQuestID 生成）。</summary>
        [NoTranslate]
        public string triggerSignal = string.Empty;

        /// <summary>D130：与奖励同时发出请求信的子女加入请求隐藏任务；为空表示无联动对象。</summary>
        public Quest? joinOfferQuest;

        /// <summary>
        /// 由低频轮询调用：达到 deadlineTick 且存在玩家家园地图时发送触发信号（空投 + 结束），
        /// 并在同一 tick 激活子女加入请求信（D130），使奖励与加入请求同时抵达；
        /// 否则返回 false 继续等待（对齐原版 waitUntilPlayerHasHomeMap 语义）。
        /// </summary>
        public bool TryTrigger(int now)
        {
            if (now < deadlineTick || Find.AnyPlayerHomeMap == null)
                return false;
            Find.SignalManager.SendSignal(new Signal(triggerSignal));
            TriggerJoinOffer();
            return true;
        }

        /// <summary>D130：向关联的子女加入请求隐藏任务发送请求信，24 小时窗口从此刻起算。</summary>
        private void TriggerJoinOffer()
        {
            if (joinOfferQuest == null || joinOfferQuest.State != QuestState.Ongoing)
                return;
            QuestPart_LTRetirementJoinOffer? offer =
                joinOfferQuest.GetFirstPartOfType<QuestPart_LTRetirementJoinOffer>();
            if (offer == null)
            {
                LTLogger.Warn(LTLogModule.Retirement, "延迟奖励触发时未找到子女加入请求 part。");
                return;
            }
            offer.SendOfferLetters();
        }

        /// <summary>持久化到期 tick、触发信号名与关联的加入请求隐藏任务引用。</summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref deadlineTick, "ltRetRewardDeadlineTick", 0);
            Scribe_Values.Look(ref triggerSignal, "ltRetRewardTriggerSignal", string.Empty);
            Scribe_References.Look(ref joinOfferQuest, "ltRetJoinOfferQuest", false);
        }
    }
}
