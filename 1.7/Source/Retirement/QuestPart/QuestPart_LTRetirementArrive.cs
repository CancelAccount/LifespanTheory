using System.Linq;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老客人到达 part：复用原版 QuestPart_PawnsArrive 的入图逻辑；
    /// joinPlayer = true 使老人与子女到达时加入玩家派系成为临时殖民者（Quest Lodger，D107），
    /// spawn 完成后通知核心 QuestPart 开始计时（逗留期不创建任务 Lord）。
    /// </summary>
    public class QuestPart_LTRetirementArrive : QuestPart_PawnsArrive
    {
        public override void Notify_QuestSignalReceived(Signal signal)
        {
            base.Notify_QuestSignalReceived(signal);
            if (signal.tag != inSignal)
                return;
            if (mapParent == null || !mapParent.HasMap || pawns == null)
                return;
            if (!pawns.Any(p => p != null && p.Spawned))
                return;

            LTRetirementQuestPart? part = quest?.PartsListForReading
                .OfType<LTRetirementQuestPart>()
                .FirstOrDefault();
            part?.OnMembersArrived();
        }
    }
}
