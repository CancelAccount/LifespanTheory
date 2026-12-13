using System;
using System.Collections.Generic;
using LudeonTK;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 开发者调试动作：显示善终概率（不掷骰、不杀）与强制善终。
    /// 用于实机验收——正常触发要等入睡后 1–3 小时再掷骰，调试时不必干等。
    /// 类别与排序沿用「边缘寿命论」调试分类（与 LTDebugActions_Romance 相同）。
    /// </summary>
    public static class LTDebugActions_NaturalDeath
    {
        /// <summary>类别排序值：紧随原版 Pawns（500）之后。</summary>
        private const int CategoryOrder = 550;

        [DebugActionYielder]
        public static List<DebugActionNode> DebugActions()
        {
            string category = "LT.Debug.Category".Translate().Resolve();
            if (!DebugActionCategories.categoryOrders.ContainsKey(category))
                DebugActionCategories.categoryOrders[category] = CategoryOrder;

            return new List<DebugActionNode>
            {
                MakeNode(category, "LT.Debug.NaturalDeath.Chance", "Show natural death chance", ShowChance),
                MakeNode(category, "LT.Debug.NaturalDeath.Now", "Force natural death", ForceKill)
            };
        }

        /// <summary>构造一个需要点击地图 pawn 的动作节点，label 走翻译键（与 Romance 调试同范式）。</summary>
        private static DebugActionNode MakeNode(
            string category, string labelKey, string fallbackLabel, Action<Pawn> action)
        {
            return new DebugActionNode(fallbackLabel, DebugActionType.ToolMapForPawns, null, action)
            {
                category = category,
                displayPriority = 0,
                labelGetter = () => labelKey.Translate().Resolve()
            };
        }

        /// <summary>显示当前比例下的善终概率（只读，不掷骰、不杀），用于验证 0.9 → 1.2 曲线。</summary>
        private static void ShowChance(Pawn pawn)
        {
            if (pawn == null)
                return;

            if (!LTNaturalDeath.IsEligible(pawn))
            {
                Messages.Message("LT.Debug.NaturalDeath.NotEligible".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            Messages.Message(
                "LT.Debug.NaturalDeath.ChanceResult".Translate(LTNaturalDeath.Chance(pawn).ToString("P1")),
                pawn,
                MessageTypeDefOf.NeutralEvent,
                false);
        }

        /// <summary>跳过掷骰与睡眠条件，立即善终（用于验证死因、Letter 与心情替换）。</summary>
        private static void ForceKill(Pawn pawn)
        {
            LTNaturalDeathComponent? comp = Current.Game?.GetComponent<LTNaturalDeathComponent>();
            if (pawn == null || comp == null)
                return;

            if (!LTNaturalDeath.IsEligible(pawn))
            {
                Messages.Message("LT.Debug.NaturalDeath.NotEligible".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            comp.ForceKill(pawn);
        }
    }
}
