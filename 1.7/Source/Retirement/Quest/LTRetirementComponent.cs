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

        /// <summary>隐藏后续任务（子女加入 / 延迟奖励）的下次轮询 tick（降频到 TickLongInterval，不随主任务 250 tick 轮询）。</summary>
        private int nextHiddenQuestPollTick;

#if DEBUG
        /// <summary>调试动作使用：本次生成绕过冷却与单实例检查（用完即复位，仅 Debug 包）。</summary>
        public static bool DebugBypassOffer;
#endif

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

            // M17（D121 / D123 / D119）：驱动隐藏后续任务（子女加入请求、延迟奖励空投），
            // 二者均不继承 QuestPartActivable、不依赖每 tick 的 QuestPartTick。
            // 请求信按 disappearAtTick 准时隐藏，延迟空投允许最多滞后一个周期（5–20 天延迟无感知），
            // 故统一降频到 TickLongInterval（2000 tick，约 0.8 游戏小时）；计时沿用 int（与 TicksGame 同类型）。
            if (now >= nextHiddenQuestPollTick)
            {
                nextHiddenQuestPollTick = now + GenTicks.TickLongInterval;
                LTRetirementUtility.PollJoinOffers(now);
                LTRetirementUtility.PollDelayedRewards(now);
            }
        }

        /// <summary>当前是否允许发放新养老任务：无进行中任务，且满足 5 天 + 上次实际持续时间冷却。</summary>
        public bool CanOfferNow()
        {
#if DEBUG
            if (DebugBypassOffer)
                return true;
#endif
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

#if DEBUG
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
#endif
    }
}
