using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务标记 part（D107）：任务接受并到达后，在任务面板显示“宾客将于 X 后离开”，
    /// 在选中老人 / 子女时显示“{任务名}：X 后离开”；进入离开流程后切换为“即将离开”。
    /// 只读取核心 LTRetirementQuestPart 的计时与状态，不参与任务计时和结算。
    /// </summary>
    public class QuestPart_LTRetirementMarker : QuestPartActivable
    {
        /// <summary>查找同任务的核心 part（同一 quest 下唯一，按需查找不额外存档）。</summary>
        private LTRetirementQuestPart? FindCorePart()
        {
            if (quest == null)
                return null;
            for (int i = 0; i < quest.PartsListForReading.Count; i++)
            {
                if (quest.PartsListForReading[i] is LTRetirementQuestPart part)
                    return part;
            }
            return null;
        }

        /// <summary>
        /// 计算剩余停留时间文本；未到达 / 已结算返回 null 且 leavingNow = false；
        /// 已住满 / 已获准离开 / 剩余时间归零时返回 null 且 leavingNow = true。
        /// </summary>
        private static string? GetRemainingText(LTRetirementQuestPart core, out bool leavingNow)
        {
            leavingNow = false;
            if (!core.arrived || core.settled)
                return null;
            if (core.stayComplete || core.leaveAuthorized)
            {
                leavingNow = true;
                return null;
            }
            int remaining = core.GetStayRemainingTicks(Find.TickManager.TicksGame);
            if (remaining <= 0)
            {
                leavingNow = true;
                return null;
            }
            return remaining.ToStringTicksToPeriod(true, false, true, true, false);
        }

        /// <summary>任务面板右侧的离开倒计时（沿用原版 GuestsDepartsIn 文案）。</summary>
        public override string ExpiryInfoPart
        {
            get
            {
                if (quest == null || quest.Historical)
                    return string.Empty;
                LTRetirementQuestPart? core = FindCorePart();
                if (core == null)
                    return string.Empty;

                string? timeText = GetRemainingText(core, out bool leavingNow);
                if (timeText == null)
                {
                    return leavingNow
                        ? LTConstants.RetirementMarkerLeavingKey.Translate().Resolve()
                        : string.Empty;
                }
                return "GuestsDepartsIn".Translate(timeText).Resolve();
            }
        }

        /// <summary>悬停任务面板倒计时时的精确离开时间（沿用原版 GuestsDepartsOn 文案）。</summary>
        public override string ExpiryInfoPartTip
        {
            get
            {
                if (quest == null || quest.Historical)
                    return string.Empty;
                LTRetirementQuestPart? core = FindCorePart();
                if (core == null || GetRemainingText(core, out _) == null)
                    return string.Empty;

                long leaveAbsTick = GenDate.TickGameToAbs(core.arrivedTick + core.stayTicks);
                return "GuestsDepartsOn".Translate(
                    GenDate.DateFullStringWithHourAt(leaveAbsTick, QuestUtility.GetLocForDates())).Resolve();
            }
        }

        /// <summary>选中老人 / 子女时显示的“{具体任务名}：X 后离开”标记。</summary>
        public override string ExtraInspectString(ISelectable target)
        {
            if (!(target is Pawn pawn))
                return string.Empty;
            LTRetirementQuestPart? core = FindCorePart();
            if (core == null || !core.OwnsMember(pawn))
                return string.Empty;
            if (core.leftSafely.Contains(pawn) || core.recruited.Contains(pawn))
                return string.Empty;

            string? timeText = GetRemainingText(core, out bool leavingNow);
            if (timeText == null)
            {
                return leavingNow
                    ? LTConstants.RetirementMarkerLeavingKey.Translate().Resolve()
                    : string.Empty;
            }
            return LTConstants.RetirementMarkerInspectKey.Translate(quest.name, timeText).Resolve();
        }
    }
}
