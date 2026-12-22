using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务轮询器与冷却持久化（D97 / D86）：独立于 04 善终组件，
    /// 善终开关关闭时养老任务仍正常发放、轮询与结算。
    /// </summary>
    public class LTRetirementComponent : GameComponent
    {
        /// <summary>上次养老任务结束的 TicksGame；-1 表示尚未结束过。</summary>
        private int lastEndTick = -1;

        /// <summary>上次养老任务实际存在时长（TicksGame 差，D86）。</summary>
        private int lastDurationTicks;

        private int nextCheckTick;

        /// <summary>调试动作使用：本次生成绕过冷却与单实例检查（用完即复位）。</summary>
        public static bool DebugBypassOffer;

        public LTRetirementComponent(Game game)
        {
        }

        public static LTRetirementComponent? Instance => Current.Game?.GetComponent<LTRetirementComponent>();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastEndTick, "ltRetLastEndTick", -1);
            Scribe_Values.Look(ref lastDurationTicks, "ltRetLastDurationTicks", 0);
        }

        public override void GameComponentTick()
        {
            if (Current.Game == null)
                return;

            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick)
                return;
            nextCheckTick = now + GenTicks.TickRareInterval;

            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePart();
            if (part != null)
                part.Poll(now);

            // M17（D121 / D123）：驱动隐藏子女加入任务（questPart 本身无 tick），检查窗口超时与失效引用。
            LTRetirementUtility.PollJoinOffers(now);
        }

        /// <summary>当前是否允许发放新养老任务：无进行中任务，且满足 5 天 + 上次实际持续时间冷却。</summary>
        public bool CanOfferNow()
        {
            if (DebugBypassOffer)
                return true;

            if (LTRetirementUtility.FindActivePart() != null)
                return false;

            if (lastEndTick < 0)
                return true;

            int now = Find.TickManager.TicksGame;
            int cooldown = LTConstants.RetirementCooldownBaseDays * GenDate.TicksPerDay + lastDurationTicks;
            int remaining = cooldown - (now - lastEndTick);
            if (remaining > 0)
            {
                LTLogger.Debug(LTLogModule.Retirement,
                    $"养老任务冷却中，剩余 {(remaining / (float)GenDate.TicksPerDay):0.##} 天。");
                return false;
            }
            return true;
        }

        /// <summary>记录任务实际持续时长并开始计算冷却（可在 Cleanup 中兜底调用）。</summary>
        public void NotifyEnded(int startTick, int endTick)
        {
            lastEndTick = endTick;
            lastDurationTicks = startTick > 0 ? endTick - startTick : 0;
            if (lastDurationTicks < 0)
                lastDurationTicks = 0;
            LTLogger.Msg(LTLogModule.Retirement,
                $"养老任务结束，本次持续 {(lastDurationTicks / (float)GenDate.TicksPerDay):0.##} 天；"
                + $"下次最早冷却至第 {((lastEndTick + LTConstants.RetirementCooldownBaseDays * GenDate.TicksPerDay + lastDurationTicks) / (float)GenDate.TicksPerDay):0.##} 天。");
        }

        /// <summary>调试：跳过冷却与单实例限制（仅清空本组件冷却记录，不强制结束现有任务）。</summary>
        public void DebugResetCooldown()
        {
            lastEndTick = -1;
            lastDurationTicks = 0;
        }

        /// <summary>调试：描述当前冷却剩余。</summary>
        public string DebugCooldownText(int now)
        {
            if (lastEndTick < 0)
                return "首次发放（无冷却）";
            int cooldown = LTConstants.RetirementCooldownBaseDays * GenDate.TicksPerDay + lastDurationTicks;
            int remaining = cooldown - (now - lastEndTick);
            if (remaining <= 0)
                return "已到期";
            return $"{remaining / (float)GenDate.TicksPerDay:0.##} 天后到期";
        }
    }
}
