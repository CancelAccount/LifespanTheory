using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Grammar;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务面板报酬选项（D120）：替换 D108 使用的原版 Reward_PossibleFutureReward
    /// （其描述写死为“未知报酬”），使任务面板与延迟奖励 Letter 统一以「遗产/安葬费」描述未来报酬。
    /// 实际发放由 LTRetirementQuestPart.Complete 调度的隐藏延迟奖励任务执行，不走原版 RewardsGenerator。
    /// </summary>
    public class Reward_LTRetirementFutureReward : Reward
    {
        /// <summary>任务面板图标：沿用原版 Reward_PossibleFutureReward 的问号图标。</summary>
        private static readonly Texture2D Icon = ContentFinder<Texture2D>.Get("UI/Icons/QuestionMark");

        /// <summary>报酬选项区显示的「遗产/安葬费」图标与悬停说明。</summary>
        public override IEnumerable<GenUI.AnonymousStackElement> StackElements
        {
            get
            {
                yield return QuestPartUtility.GetStandardRewardStackElement(
                    LTConstants.RetirementRewardInheritanceKey.Translate(),
                    Icon,
                    () => GetDescription(default).CapitalizeFirst() + ".");
            }
        }

        /// <summary>手动加入 QuestPart_Choice，不参与原版奖励生成器。</summary>
        public override void InitFromValue(float rewardValue, RewardsGeneratorParams parms, out float valueActuallyUsed)
        {
            throw new NotImplementedException();
        }

        /// <summary>手动加入 QuestPart_Choice，不参与原版奖励生成器。</summary>
        public override IEnumerable<QuestPart> GenerateQuestParts(
            int index, RewardsGeneratorParams parms, string customLetterLabel, string customLetterText,
            RulePack customLetterLabelRules, RulePack customLetterTextRules)
        {
            throw new NotImplementedException();
        }

        /// <summary>面板与悬停统一返回「遗产/安葬费」。</summary>
        public override string GetDescription(RewardsGeneratorParams parms)
        {
            return LTConstants.RetirementRewardInheritanceKey.Translate().Resolve();
        }
    }
}
