using System;
using System.Collections.Generic;
using LudeonTK;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>养老任务调试入口（开发者菜单「边缘寿命论」）：强制发放、强制住满与状态显示。</summary>
    public static class LTDebugActions_Retirement
    {
        private const int CategoryOrder = 550;

        [DebugActionYielder]
        public static List<DebugActionNode> DebugActions()
        {
            string category = "LT.Debug.Category".Translate().Resolve();
            if (!DebugActionCategories.categoryOrders.ContainsKey(category))
                DebugActionCategories.categoryOrders[category] = CategoryOrder;

            return new List<DebugActionNode>
            {
                MakeActionNode(category, "LT.Debug.Retirement.ForceStart", "Force start retirement quest", ForceStart),
                MakeActionNode(category, "LT.Debug.Retirement.ForceStay", "Force stay completion", ForceStayComplete),
                MakeActionNode(category, "LT.Debug.Retirement.ShowStatus", "Show retirement status", ShowStatus),
                MakeActionNode(category, LTConstants.RetirementDebugTriggerDelayedRewardKey, "Trigger delayed reward now", TriggerDelayedReward),
                MakeActionNode(category, LTConstants.RetirementDebugForceJoinOfferKey, "Force child join offer", ForceJoinOffer),
                MakeActionNode(category, LTConstants.RetirementDebugForceLowMoodFailureKey, "Force low-mood failure", ForceLowMoodFailure)
            };
        }

        private static DebugActionNode MakeActionNode(
            string category, string labelKey, string fallbackLabel, Action action)
        {
            return new DebugActionNode(fallbackLabel, DebugActionType.Action, action, null)
            {
                category = category,
                displayPriority = 0,
                labelGetter = () => labelKey.Translate().Resolve()
            };
        }

        /// <summary>强制发放：跳过冷却并结束已有养老任务后生成新任务。</summary>
        private static void ForceStart()
        {
            LTRetirementComponent? comp = LTRetirementComponent.Instance;
            QuestScriptDef? def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(LTConstants.RetirementQuestScriptDefName);
            if (comp == null || def == null)
            {
                Messages.Message("LT.Debug.Retirement.CannotForce".Translate("缺少组件或 QuestScriptDef"),
                    MessageTypeDefOf.RejectInput, false);
                return;
            }

            LTRetirementQuestPart? existing = LTRetirementUtility.FindActivePart();
            if (existing != null)
                existing.DebugForceEndPrevious();

            comp.DebugResetCooldown();
            LTRetirementComponent.DebugBypassOffer = true;
            try
            {
                Slate slate = new Slate();
                slate.Set<float>("points", 0f, false);
                Quest quest = QuestGen.Generate(def, slate);
                if (quest == null)
                {
                    Messages.Message("LT.Debug.Retirement.CannotForce".Translate("任务生成为空"),
                        MessageTypeDefOf.RejectInput, false);
                    return;
                }

                Find.QuestManager.Add(quest);
                if (quest.State == QuestState.NotYetAccepted)
                {
                    // 走待接收路径：发送任务可用信，不直接接受；pawn 在玩家于任务面板接受后再生成。
                    QuestUtility.SendLetterQuestAvailable(quest);
                }
            }
            catch (Exception ex)
            {
                LTLogger.Error(LTLogModule.Retirement, "强制发放养老任务异常：" + ex);
                Messages.Message("LT.Debug.Retirement.CannotForce".Translate(ex.Message),
                    MessageTypeDefOf.RejectInput, false);
            }
            finally
            {
                LTRetirementComponent.DebugBypassOffer = false;
            }
        }

        /// <summary>强制住满：把已住天数推到上限并触发离开流程。</summary>
        private static void ForceStayComplete()
        {
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePart();
            if (part == null)
            {
                Messages.Message("LT.Debug.Retirement.NoTask".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            part.DebugForceStayComplete();
            Messages.Message("LT.Debug.Retirement.ForceStay".Translate(), MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>显示当前养老任务状态与冷却。</summary>
        private static void ShowStatus()
        {
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePart();
            if (part == null)
            {
                LTRetirementComponent? comp = LTRetirementComponent.Instance;
                string cd = comp != null ? comp.DebugCooldownText(Find.TickManager.TicksGame) : "无组件";
                Messages.Message("LT.Debug.Retirement.NoTask".Translate() + "（冷却：" + cd + "）",
                    MessageTypeDefOf.NeutralEvent, false);
                return;
            }

            Messages.Message(part.DebugStatusString(), MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>
        /// 调试：立即触发所有等待中的延迟奖励隐藏任务——把自定义低频计时 part 的 deadlineTick 清零并立即发送触发信号，
        /// 由任务内 DropPods / QuestEnd 完成空投与结束，同时触发关联的子女加入请求信（D130）；
        /// 用于免等 5–20 天验证奖励数值与请求信 Letter。
        /// </summary>
        private static void TriggerDelayedReward()
        {
            int count = 0;
            int now = Find.TickManager.TicksGame;
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (quest == null || quest.State != QuestState.Ongoing)
                    continue;
                if (quest.root == null || quest.root.defName != LTConstants.RetirementDelayedRewardQuestDefName)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_LTRetirementDelayedReward delayed)
                    {
                        delayed.deadlineTick = 0;
                        if (delayed.TryTrigger(now))
                            count++;
                    }
                }
            }

            if (count > 0)
            {
                Messages.Message(LTConstants.RetirementDebugDelayedRewardTriggeredKey.Translate(count),
                    MessageTypeDefOf.NeutralEvent, false);
            }
            else
            {
                Messages.Message(LTConstants.RetirementDebugNoDelayedRewardKey.Translate(),
                    MessageTypeDefOf.RejectInput, false);
            }
        }

        /// <summary>调试：置位当前养老任务的强制加入请求标记，下次成功结算时所有存活离图子女都会请求加入。</summary>
        private static void ForceJoinOffer()
        {
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePart();
            if (part == null)
            {
                Messages.Message("LT.Debug.Retirement.NoTask".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            part.DebugForceJoinOffer();
            Messages.Message(LTConstants.RetirementDebugForceJoinOfferMarkedKey.Translate(),
                MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>调试：立即按已住天数触发当前养老任务的低心情失败流程（验证住宿费、专属失败 Letter 与成员离图）。</summary>
        private static void ForceLowMoodFailure()
        {
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePart();
            if (part == null)
            {
                Messages.Message("LT.Debug.Retirement.NoTask".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (part.DebugForceLowMoodFailure())
            {
                Messages.Message(LTConstants.RetirementDebugForceLowMoodFailureDoneKey.Translate(),
                    MessageTypeDefOf.NeutralEvent, false);
            }
            else
            {
                Messages.Message(LTConstants.RetirementDebugLowMoodNotReadyKey.Translate(),
                    MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
