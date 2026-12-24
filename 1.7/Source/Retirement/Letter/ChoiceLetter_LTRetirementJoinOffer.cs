using System.Collections.Generic;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 子女加入请求的自定义 ChoiceLetter（信件形式，不进入任务面板）。
    /// 窗口对齐原版流浪者加入（D128）：24 小时（60000 tick），到期后由 LetterWithTimeout 隐藏且不可推迟 / 延期，
    /// 「推迟」只收起弹窗并在最后 1 tick 自动禁用（LastTickBeforeTimeout）。
    /// 选项：查看角色面板 / 接受 / 拒绝 / 推迟。
    /// 拒绝不施加原版 DeniedJoining 心情惩罚。
    /// 隐藏任务 LT_RetirementJoinOffer 的 QuestPart_LTRetirementJoinOffer 负责世界 pawn 保留与窗口超时清理。
    /// 不复用原版 ChoiceLetter_AcceptVisitors：其要求任务 Ongoing 且 pawn 已 spawned，不适用于离图后的世界 pawn。
    /// </summary>
    public class ChoiceLetter_LTRetirementJoinOffer : ChoiceLetter
    {
        /// <summary>请求加入的子女（世界 pawn）。</summary>
        public Pawn? pawn;

        /// <summary>禁止右键直接关闭，避免误关导致请求悬空。</summary>
        public override bool CanDismissWithRightClick => false;

        /// <summary>仅当隐藏加入任务进行中且子女仍存活时显示在信栈。</summary>
        public override bool CanShowInLetterStack
        {
            get
            {
                if (!base.CanShowInLetterStack)
                    return false;
                if (quest == null || quest.State != QuestState.Ongoing)
                    return false;
                return pawn != null && !pawn.Destroyed && !pawn.Dead;
            }
        }

        /// <summary>
        /// 信件选项：查看角色面板 / 接受（无可用家园地图时禁用）/ 拒绝 / 推迟（最后 1 tick 禁用）。
        /// 已归档的信件只提供关闭选项。
        /// </summary>
        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                if (ArchivedOnly)
                {
                    yield return Option_Close;
                    yield break;
                }

                QuestPart_LTRetirementJoinOffer? part = FindOfferPart();
                Pawn? target = pawn;
                bool alive = target != null && !target.Destroyed && !target.Dead;

                if (alive && target != null)
                {
                    Pawn infoTarget = target;
                    DiaOption view = new DiaOption(LTConstants.RetirementJoinOfferViewPawnKey.Translate(infoTarget.LabelShort));
                    view.action = () => Find.WindowStack.Add(new Dialog_InfoCard(infoTarget));
                    // 关闭当前信件弹窗打开角色面板，信保留在信栈中可重新打开。
                    view.resolveTree = true;
                    yield return view;
                }

                DiaOption accept = new DiaOption("AcceptButton".Translate());
                if (part != null && alive && target != null)
                {
                    QuestPart_LTRetirementJoinOffer offerPart = part;
                    Pawn acceptPawn = target;
                    Map? map = Find.AnyPlayerHomeMap;
                    if (map == null)
                    {
                        accept.Disable("CannotAcceptQuestNoMap".Translate());
                    }
                    else
                    {
                        Map acceptMap = map;
                        accept.action = () => offerPart.AcceptOffer(acceptPawn, acceptMap, this);
                    }
                }
                else
                {
                    accept.Disable(null);
                }
                accept.resolveTree = true;
                yield return accept;

                DiaOption reject = new DiaOption("RejectLetter".Translate());
                if (part != null)
                {
                    QuestPart_LTRetirementJoinOffer offerPart = part;
                    Pawn? rejectPawn = target;
                    reject.action = () => offerPart.RejectOffer(rejectPawn, this);
                }
                else
                {
                    reject.Disable(null);
                }
                reject.resolveTree = true;
                yield return reject;

                yield return Option_Postpone;
            }
        }

        /// <summary>在同一隐藏任务中查找承载待处理名单的加入请求 part。</summary>
        private QuestPart_LTRetirementJoinOffer? FindOfferPart()
        {
            if (quest == null)
                return null;
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] is QuestPart_LTRetirementJoinOffer part)
                    return part;
            }
            return null;
        }

        /// <summary>持久化目标子女引用（quest 引用由 ChoiceLetter 基类存档）。</summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref pawn, "ltRetJoinPawn");
        }
    }
}
