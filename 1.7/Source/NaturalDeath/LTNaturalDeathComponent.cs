using System.Collections.Generic;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终轮询器（D26 / D54 / D66）：按 GenTicks.TickRareInterval（250 tick）扫描。
    /// 掷骰只发生在「确认睡了一段时间」之后，掷骰通过即死——不再有「待死挂起」与「顺延」，
    /// 也就不会出现「到期时恰好被抬上医疗床就死」这种观感。
    /// GameComponentTick 每 tick 被原版调用，但只在到点时才做实际扫描。
    /// </summary>
    public class LTNaturalDeathComponent : GameComponent
    {
        /// <summary>本次睡眠的掷骰时刻（TicksGame）；醒来即移除。</summary>
        private Dictionary<Pawn, int> sleepRollAt = new Dictionary<Pawn, int>();

        /// <summary>本次睡眠已掷过骰；醒来即移除。</summary>
        private HashSet<Pawn> rolledThisSleep = new HashSet<Pawn>();

        /// <summary>无睡眠需求种族：最早可再次掷骰的时刻（TicksGame），冷却 20–28 小时（D67）。</summary>
        private Dictionary<Pawn, int> nextRollTick = new Dictionary<Pawn, int>();


        private int nextCheckTick;

        // 字典键为 Reference 时必须给 Scribe 提供持久工作列表（跨「读值 / 解析交叉引用」两遍复用），
        // 否则读档解析交叉引用时会报 "Cannot fill dictionary because there are no values"。不参与存档。
        private List<Pawn>? sleepRollAtKeys;
        private List<int>? sleepRollAtValues;
        private List<Pawn>? nextRollTickKeys;
        private List<int>? nextRollTickValues;

        public LTNaturalDeathComponent(Game game)
        {
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref sleepRollAt, "ltNaturalDeathSleepRollAt", LookMode.Reference, LookMode.Value,
                ref sleepRollAtKeys, ref sleepRollAtValues, false, false, false);
            Scribe_Collections.Look(ref rolledThisSleep, "ltNaturalDeathRolledThisSleep", LookMode.Reference);
            Scribe_Collections.Look(ref nextRollTick, "ltNaturalDeathNextRollTick", LookMode.Reference, LookMode.Value,
                ref nextRollTickKeys, ref nextRollTickValues, false, false, false);
            Scribe_Values.Look(ref nextCheckTick, "ltNaturalDeathNextCheck", 0);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                CleanupInvalid();
        }

        public override void GameComponentTick()
        {
            if (!LTNaturalDeath.Enabled)
                return;

            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick)
                return;

            nextCheckTick = now + GenTicks.TickRareInterval;
            Scan(now);
        }

#if DEBUG
        /// <summary>调试：跳过一切条件，立即善终（仅 Debug 包与调试动作使用）。</summary>
        public void ForceKill(Pawn pawn) => LTNaturalDeath.KillNow(pawn);
#endif

        /// <summary>
        /// 扫描：有睡眠需求者——入睡时定下本次睡眠的掷骰时刻（1–3 小时后），
        /// 到点且仍在睡才掷骰，通过即死；无睡眠需求者——每天 0 点掷骰，通过即死。
        /// </summary>
        private void Scan(int now)
        {
            List<Pawn> all = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;

                // 预处理：候选只能是类人（殖民者 / 囚犯 / 奴隶 / 任务客人）；动物、机械、野敌等
                // 先做廉价跳过，避免进入 IsEligible 的任务 / 种族查询。带 guest 跟踪器的非类人仍交给 IsEligible 判定。
                if (!pawn.RaceProps.Humanlike && pawn.guest == null)
                {
                    ClearTrackedState(pawn);
                    continue;
                }

                if (!LTNaturalDeath.IsEligible(pawn))
                {
                    ClearTrackedState(pawn);
                    continue;
                }

                if (LTNaturalDeath.NeedsSleep(pawn))
                {
                    if (pawn.jobs?.curDriver?.asleep != true)
                    {
                        // 醒来：本次睡眠的计时与「已掷骰」标记一并清掉，下次入睡重新计时。
                        ForgetSleepState(pawn);
                        continue;
                    }

                    if (rolledThisSleep.Contains(pawn))
                        continue;

                    if (!sleepRollAt.TryGetValue(pawn, out int rollAt))
                    {
                        sleepRollAt[pawn] = now + DelayTicks();
                        continue;
                    }

                    if (now < rollAt)
                        continue;

                    rolledThisSleep.Add(pawn);
                    TryKill(pawn);
                }
                else
                {
                    // 无睡眠种族（D67 / D68 / D69）：只有第一次掷骰要求 0 点；之后冷却到期即掷骰。
                    // 正常冷却 20–28 小时；被征召拦截时冷却改为 1–3 小时后重试。
                    if (!pawn.Spawned)
                        continue;

                    bool hasCooldown = nextRollTick.TryGetValue(pawn, out int rollAt);
                    if (hasCooldown && now < rollAt)
                        continue;
                    if (!hasCooldown && GenLocalDate.HourOfDay(pawn) != 0)
                        continue;

                    if (LTNaturalDeath.IsDrafted(pawn))
                    {
                        nextRollTick[pawn] = now + DraftRetryTicks();
                        continue;
                    }

                    nextRollTick[pawn] = now + CooldownTicks();
                    TryKill(pawn);
                }
            }

            CleanupInvalid();
        }

        /// <summary>掷骰，通过即死（不再挂起等待）。</summary>
        private void TryKill(Pawn pawn)
        {
            float p = LTNaturalDeath.Chance(pawn);
            if (p <= 0f || !Rand.Chance(p))
            {
                LTLogger.Debug(LTLogModule.NaturalDeath,
                    "善终掷骰未通过：" + pawn.LabelShort + "，概率 " + p.ToString("P1"));
                return;
            }

            LTLogger.Debug(LTLogModule.NaturalDeath,
                "善终掷骰通过：" + pawn.LabelShort + "，概率 " + p.ToString("P1"));
            LTNaturalDeath.KillNow(pawn);
            ForgetSleepState(pawn);
        }

        private void ForgetSleepState(Pawn pawn)
        {
            if (sleepRollAt.Count > 0)
                sleepRollAt.Remove(pawn);
            if (rolledThisSleep.Count > 0)
                rolledThisSleep.Remove(pawn);
        }

        /// <summary>清理该 pawn 的睡眠计时与无睡眠冷却；字典为空时不做无谓查找。</summary>
        private void ClearTrackedState(Pawn pawn)
        {
            ForgetSleepState(pawn);
            if (nextRollTick.Count > 0)
                nextRollTick.Remove(pawn);
        }

        private static int DelayTicks() =>
            Rand.RangeInclusive(LTConstants.NaturalDeathMinDelayHours, LTConstants.NaturalDeathMaxDelayHours)
            * GenDate.TicksPerHour;

        /// <summary>无睡眠种族的掷骰冷却（D67）：20–28 小时随机。</summary>
        private static int CooldownTicks() =>
            Rand.RangeInclusive(LTConstants.NaturalDeathNoSleepMinCooldownHours, LTConstants.NaturalDeathNoSleepMaxCooldownHours)
            * GenDate.TicksPerHour;

        /// <summary>被征召拦截后的重试冷却（D68）：1–3 小时随机。</summary>
        private static int DraftRetryTicks() =>
            Rand.RangeInclusive(LTConstants.NaturalDeathDraftRetryMinHours, LTConstants.NaturalDeathDraftRetryMaxHours)
            * GenDate.TicksPerHour;

        /// <summary>清理失效引用（死亡 / 销毁 / 读档后为 null）。</summary>
        private void CleanupInvalid()
        {
            if (sleepRollAt.Count > 0)
                RemoveInvalid(sleepRollAt);
            if (nextRollTick.Count > 0)
                RemoveInvalid(nextRollTick);
            if (rolledThisSleep.Count > 0)
                rolledThisSleep.RemoveWhere(IsInvalid);
        }

        private static bool IsInvalid(Pawn pawn) => pawn == null || pawn.Dead || pawn.Destroyed;

        private static void RemoveInvalid(Dictionary<Pawn, int> dict)
        {
            List<KeyValuePair<Pawn, int>>? keep = null;
            bool removedAny = false;
            foreach (KeyValuePair<Pawn, int> entry in dict)
            {
                if (IsInvalid(entry.Key))
                {
                    removedAny = true;
                    continue;
                }

                (keep ??= new List<KeyValuePair<Pawn, int>>()).Add(entry);
            }

            if (!removedAny)
                return;

            // 重建而非 Remove：null 键不能传给 Dictionary.Remove。
            dict.Clear();
            if (keep == null)
                return;

            for (int i = 0; i < keep.Count; i++)
                dict[keep[i].Key] = keep[i].Value;
        }
    }
}
