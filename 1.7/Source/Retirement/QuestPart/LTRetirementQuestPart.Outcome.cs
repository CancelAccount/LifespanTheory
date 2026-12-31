using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace LifespanTheory
{
    /// <summary>养老任务核心 QuestPart（partial）：心情采样、好感结算、完成 / 失败 / 中性结束与调试辅助。</summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        // ================= 心情采样与结算（D73） =================

        private void SampleMood()
        {
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!p.Spawned || p.needs?.mood == null)
                    continue;
                moodSum += p.needs.mood.CurLevelPercentage;
                moodCount++;
            }
        }

        private void SettleReward()
        {
            if (rewardSettled || faction == null)
                return;
            rewardSettled = true;
            if (faction.defeated || faction.Hidden)
                return;

            float avg = moodCount > 0
                ? moodSum / moodCount
                : LTConstants.RetirementRewardDefaultAverage;
            int delta = Mathf.RoundToInt(LTConstants.RetirementRewardBase + LTConstants.RetirementRewardScale * avg);
            bool affected = faction.TryAffectGoodwillWith(Faction.OfPlayer, delta);
            LTLogger.Msg(LTLogModule.Retirement,
                $"养老任务奖励结算：样本 {moodCount}，均值 {avg:0.###}，派系好感 {delta:+#;-#;0}（结束={affected}）。");
        }

        // ================= 完成 / 失败 / 中性结束 =================

        private void CheckCompletion()
        {
            if (settled)
                return;

            // 老人已寿终：全部存活子女离图（或已被招募脱离名单）即完成。
            if (elderDead)
            {
                if (ActiveMembers().Count == 0)
                    Complete();
                return;
            }

            // 老人仍存活（含复活后）：住满/获准离开后，所有仍在场成员安全离图才完成。
            if (stayComplete || leaveAuthorized)
            {
                if (ActiveMembers().Count == 0)
                    Complete();
            }
        }

        private void Complete()
        {
            if (settled)
                return;
            int now = Find.TickManager.TicksGame;
            float normAvg = NormalizedAverageMood();
            SettleReward();
            // M17（D119–D123 / D125）：所有成功结算都调度隐藏后续任务——
            // 延迟物资奖励（「遗产/安葬费」空投）与子女加入请求；失败 / 中性结束不调用 Complete。
            float baseValue = ComputeRewardBaseValue(normAvg, now);
            // D130：子女加入请求信延迟到与延迟奖励空投同时发出（无延迟奖励时在 ScheduleJoinOffer 内回退为立即发出）。
            QuestPart_LTRetirementDelayedReward? delayedReward = ScheduleDelayedReward(baseValue);
            ScheduleJoinOffer(normAvg, baseValue, delayedReward);
            // D116：完成 Letter 仅用于老人自然死亡 / 老年病链路；住满离开链路已在派发离图时发过
            // 住满离开 Letter（StayCompleted），此处不再重复发完成 Letter。
            if (elderDeathCounted && !stayCompletedLetterSent)
            {
                SendLetter(LTConstants.RetirementLetterCompletedLabelKey,
                    LTConstants.RetirementLetterCompletedTextKey, LetterDefOf.PositiveEvent);
            }
            LTLogger.Msg(LTLogModule.Retirement, "养老任务完成。");
            Finish(QuestEndOutcome.Success);
        }

        /// <summary>
        /// 任务失败（D57 / D126）：让剩余成员离图并结束为 Fail；默认发通用失败 Letter，
        /// 低心情失败等特定路径可传入已翻译的自定义 Letter 文案（不结算好感、不调度延迟奖励与子女加入）。
        /// </summary>
        private void Fail(string reason, string? letterLabel = null, string? letterText = null)
        {
            if (settled)
                return;
            failed = true;
            LTLogger.Warn(LTLogModule.Retirement, "养老任务失败：" + reason);
            PrepareRemainingMembersLeave();
            string elderLabel = LabelOf(elder);
            string factionName = faction?.Name ?? string.Empty;
            string label = letterLabel ?? LTConstants.RetirementLetterFailedLabelKey.Translate(elderLabel, factionName);
            string text = letterText ?? LTConstants.RetirementLetterFailedTextKey.Translate(elderLabel, factionName);
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NegativeEvent,
                elder != null ? new LookTargets(elder) : new LookTargets());
            Finish(QuestEndOutcome.Fail);
        }

        private void EndNeutral()
        {
            if (settled)
                return;
            PrepareRemainingMembersLeave();
            SendLetter(LTConstants.RetirementLetterNeutralLabelKey,
                LTConstants.RetirementLetterNeutralTextKey, LetterDefOf.NeutralEvent);
            Finish(QuestEndOutcome.Unknown);
        }

        /// <summary>
        /// D98 / D107：失败、中性结束或调试强制结束时，让剩余成员从玩家临时殖民者恢复为来源派系并安全离图；
        /// 走原版 LeaveQuestPartUtility.MakePawnsLeave（恢复派系、清理囚禁携带状态、建立 ExitMapBest Lord），
        /// 随后清理 ExtraFaction 记录；questTags 由随后的 Finish 统一清理。
        /// </summary>
        private void PrepareRemainingMembersLeave()
        {
            leaveAuthorized = true;
            burialPending = false;
            ReleaseEmptyGraveClaim();
            Map? map = mapParent?.Map;
            if (map == null)
                return;

            ReleaseLord();

            List<Pawn> leaving = new List<Pawn>();
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                leaving.Add(pawn);
            }
            if (leaving.Count == 0)
                return;

            // D原版 MakePawnsLeave 只给非倒地成员建 ExitMapBest Lord；倒地成员仅执行 MakePawnLeave
            // 恢复来源派系（清 Guest / 任务 Lodger 记录），不强制离图、不传送。
            if (quest != null)
                LeaveQuestPartUtility.MakePawnsLeave(leaving, false, quest, true);

            for (int i = 0; i < leaving.Count; i++)
                RemoveFromExtraFaction(leaving[i]);
        }

        private void Finish(QuestEndOutcome outcome)
        {
            if (settled)
                return;
            settled = true;

            if (!cooldownRecorded)
            {
                cooldownRecorded = true;
                if (accepted)
                    LTRetirementComponent.Instance?.NotifyEnded(startTick, Find.TickManager.TicksGame);
            }

            RemoveAllQuestTags();
            if (quest != null)
                quest.End(outcome, false, false);
        }

        /// <summary>
        /// 统一投递任务 Letter：{0} 老人短名、{1} 来源派系名、{2} 殖民地 / 据点名。
        /// 未使用的位置参数会被 string.Format 忽略，其余信件仅引用 {0} / {1}。
        /// </summary>
        private void SendLetter(string labelKey, string textKey, LetterDef letterDef)
        {
            string elderName = LabelOf(elder);
            string factionName = faction?.Name ?? string.Empty;
            string colonyName = mapParent?.Label ?? Faction.OfPlayer.Name;
            string label = labelKey.Translate(elderName, factionName, colonyName);
            string text = textKey.Translate(elderName, factionName, colonyName);
            Find.LetterStack.ReceiveLetter(label, text, letterDef,
                elder != null ? new LookTargets(elder) : new LookTargets());
        }

        /// <summary>
        /// D117：老人寿终后子女准备安葬时发送的 Message（非 Letter），提示玩家子女将着手处理安葬；
        /// 占位符 {0} 老人短名、{1} 来源派系名、{2} 殖民地名。
        /// </summary>
        private void SendBurialMessage()
        {
            string elderName = LabelOf(elder);
            string factionName = faction?.Name ?? string.Empty;
            string colonyName = mapParent?.Label ?? Faction.OfPlayer.Name;
            string text = LTConstants.RetirementBurialMessageKey.Translate(elderName, factionName, colonyName);
            LookTargets targets;
            if (elderCorpse != null && elderCorpse.Spawned)
            {
                targets = new LookTargets(elderCorpse);
            }
            else
            {
                List<Pawn> living = ActiveMembers();
                targets = living.Count > 0 ? new LookTargets(living[0]) : new LookTargets();
            }
            Messages.Message(text, targets, MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>
        /// D114：送葬门控阻断（存在非休眠敌人）时发送的 Message，提示安葬暂缓；
        /// 占位符 {0} 老人短名。
        /// </summary>
        private void SendBurialBlockedMessage()
        {
            string text = LTConstants.RetirementBurialBlockedMessageKey.Translate(LabelOf(elder));
            LookTargets targets;
            if (elderCorpse != null && elderCorpse.Spawned)
            {
                targets = new LookTargets(elderCorpse);
            }
            else
            {
                List<Pawn> living = ActiveMembers();
                targets = living.Count > 0 ? new LookTargets(living[0]) : new LookTargets();
            }
            Messages.Message(text, targets, MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>
        /// D116：住满离开 Letter，参考原版难民与皇权招待任务的完成离开信：
        /// 使用任务专属 PositiveEvent，Label 引用任务名（{0} 任务名），
        /// Text 占位符为 {0} 老人短名、{1} 来源派系名、{2} 殖民地名、{3} 任务名。
        /// </summary>
        private void SendStayCompletedLetter(List<Pawn> leaving)
        {
            string elderName = LabelOf(elder);
            string factionName = faction?.Name ?? string.Empty;
            string colonyName = mapParent?.Label ?? Faction.OfPlayer.Name;
            string questName = quest?.name ?? string.Empty;
            string label = LTConstants.RetirementLetterStayCompletedLabelKey.Translate(questName);
            string text = LTConstants.RetirementLetterStayCompletedTextKey.Translate(elderName, factionName, colonyName, questName);
            LookTargets targets = elder != null && !elder.Destroyed
                ? new LookTargets(elder)
                : (leaving.Count > 0 ? new LookTargets(leaving[0]) : new LookTargets());
            stayCompletedLetterSent = true;
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent, targets);
        }

        private static string LabelOf(Pawn? pawn)
        {
            return pawn != null ? pawn.LabelShort : "?";
        }

#if DEBUG
        // ================= 调试辅助（仅 Debug 包） =================

        /// <summary>调试：把已住时间推到上限，触发待离开流程。</summary>
        public void DebugForceStayComplete()
        {
            if (settled || !arrived)
                return;
            int now = Find.TickManager.TicksGame;
            stayComplete = true;
            arrivedTick = now - stayTicks;
            if (!elderDead)
                leaveAuthorized = true;
            LTLogger.Msg(LTLogModule.Retirement, "调试：强制住满，进入待离开。");
        }

        /// <summary>调试：强制结束当前任务（不结算奖励），用于重新强制发放。</summary>
        public void DebugForceEndPrevious()
        {
            if (settled)
                return;
            LTLogger.Msg(LTLogModule.Retirement, "调试：结束上一个养老任务。");
            PrepareRemainingMembersLeave();
            Finish(QuestEndOutcome.Unknown);
        }

        /// <summary>调试：构造状态摘要。</summary>
        public string DebugStatusString()
        {
            int now = Find.TickManager.TicksGame;
            float days = arrived ? (now - arrivedTick) / (float)GenDate.TicksPerDay : 0f;
            float totalDays = stayTicks / (float)GenDate.TicksPerDay;
            string next = "无";
            LTRetirementComponent? comp = LTRetirementComponent.Instance;
            if (comp != null)
                next = comp.DebugCooldownText(now);
            string elderLabel = elder != null ? LabelOf(elder) : (elderName.NullOrEmpty() ? "待生成" : elderName);
            float normAvg = NormalizedAverageMood();
            float baseValue = ComputeRewardBaseValue(normAvg, now);
            return $"任务状态={quest?.State} 已到达={arrived} 老人={elderLabel} 子女={children.Count} "
                + $"已住/总天数={days:0.##}/{totalDays:0.##} 待离开={leaveAuthorized} 住满={stayComplete} "
                + $"老人已死={elderDead} 首次寿终已用={elderDeathCounted} 安葬中={burialPending} "
                + $"已派发离图={leaveDispatched.Count} 已离图={leftSafely.Count} 已招募={recruited.Count} 失败={failed} "
                + $"平均心情={normAvg:0.###}(样本{moodCount}) 奖励基准={baseValue:0.#} 强制加入={debugForceJoinOffer} "
                + $"低心情={moodBelowTicks}/{LTConstants.RetirementLowMoodFailTicks} 低心情阈值={lowMoodThreshold:0.##} 冷却={next}";
        }
#endif
    }
}
