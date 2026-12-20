using System;
using System.Collections.Generic;
using System.Text;
using LudeonTK;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>养老任务调试入口（开发者菜单「边缘寿命论」）：强制发放、强制住满、状态与门控显示。</summary>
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
                MakeActionNode(category, "LT.Debug.Retirement.ShowGate", "Show safety gate", ShowGate)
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

        /// <summary>显示当前地图安全门控：活跃敌人、休眠敌人、触发器半径。</summary>
        private static void ShowGate()
        {
            Map? map = Find.CurrentMap;
            if (map == null)
                return;

            LTRetirementUtility.GateState gate = LTRetirementUtility.ScanGate(map);
            StringBuilder sb = new StringBuilder();
            sb.Append("门控：");
            sb.Append(gate.blocked ? "阻断" : "放行");
            sb.Append("；活跃敌人 ").Append(gate.activeEnemies.Count);
            sb.Append("；休眠敌人 ").Append(gate.dormantEnemies.Count);
            sb.Append("；接近触发器半径 R=").Append(gate.radius.ToString("0.##"));
            sb.Append("；房间触发器 ").Append(gate.triggerRooms.Count);
            if (gate.activeEnemies.Count > 0)
            {
                sb.Append("；敌人：");
                for (int i = 0; i < gate.activeEnemies.Count && i < 10; i++)
                {
                    if (i > 0)
                        sb.Append("、");
                    sb.Append(gate.activeEnemies[i].LabelShort);
                }
            }
            Messages.Message(sb.ToString(), MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
