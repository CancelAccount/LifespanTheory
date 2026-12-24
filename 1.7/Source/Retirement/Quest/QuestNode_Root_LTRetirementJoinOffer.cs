using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// D121 / D123 / D125 / D130：子女加入请求隐藏任务根节点。
    /// 仅创建 QuestPart_LTRetirementJoinOffer（待处理子女名单、窗口时长、财产基准与殖民地名称）；
    /// D130：创建时不发信，deadlineTick 置 0 等待延迟奖励 part 触发时再发送请求信并开始计算 24 小时窗口。
    /// </summary>
    public class QuestNode_Root_LTRetirementJoinOffer : QuestNode
    {
        /// <summary>校验 slate 中存在非空待处理子女名单。</summary>
        protected override bool TestRunInt(Slate slate)
        {
            return slate.TryGet<List<Pawn>>("joinPawns", out List<Pawn>? pawns)
                && pawns != null
                && pawns.Count > 0;
        }

        /// <summary>把 slate 中的请求参数组装为 QuestPart_LTRetirementJoinOffer 并挂到隐藏任务。</summary>
        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;
            List<Pawn>? pawns = slate.Get<List<Pawn>>("joinPawns");
            if (pawns == null || pawns.Count == 0)
            {
                // 空名单：生成一个在 Initiate 时立即结束的空隐藏任务，避免遗留无 part 的悬空任务。
                QuestGen_End.End(quest, QuestEndOutcome.Unknown);
                return;
            }

            int windowTicks = slate.Get<int>("windowTicks");
            QuestPart_LTRetirementJoinOffer part = new QuestPart_LTRetirementJoinOffer
            {
                pending = new List<Pawn>(pawns),
                windowTicks = windowTicks,
                // D130：请求信与延迟奖励同时发出，deadlineTick 由 SendOfferLetters 在发信时设置。
                deadlineTick = 0,
                offerSent = false,
                propertyValue = slate.Get<float>("propertyValue"),
                colonyName = slate.Get<string>("colonyName", string.Empty)
            };
            quest.AddPart(part);
        }
    }
}
