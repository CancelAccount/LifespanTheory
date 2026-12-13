using System;
using System.Collections.Generic;
using System.Text;
using LudeonTK;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 开发者调试动作：强制求婚（订婚）与离婚。
    /// 使用 DebugActionYielder 在运行时生成节点，使动作名可以走翻译键（DebugAction 特性参数是编译期常量，无法翻译）。
    /// 类别独立注册到 Actions 菜单，排在 Pawns 之后，便于定位。
    /// 两者都要求双方已具备前提关系（求婚需恋人、离婚需配偶），否则不改动任何数据。
    /// </summary>
    public static class LTDebugActions_Romance
    {
        /// <summary>类别排序值：紧随原版 Pawns（500）之后。</summary>
        private const int CategoryOrder = 550;

        /// <summary>
        /// 动态生成调试节点。每次打开开发者菜单时调用，此时语言系统已就绪。
        /// </summary>
        [DebugActionYielder]
        public static List<DebugActionNode> DebugActions()
        {
            string category = "LT.Debug.Category".Translate().Resolve();
            if (!DebugActionCategories.categoryOrders.ContainsKey(category))
                DebugActionCategories.categoryOrders[category] = CategoryOrder;

            return new List<DebugActionNode>
            {
                MakeNode(category, "LT.Debug.Propose", "Force propose", ForcePropose),
                MakeNode(category, "LT.Debug.Divorce", "Force divorce", ForceDivorce)
            };
        }

        /// <summary>构造一个需要点击地图 pawn 的动作节点，label 走翻译键。</summary>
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

        /// <summary>强制订婚：只列出处于恋人关系、且尚未订婚/结婚的目标。</summary>
        private static void ForcePropose(Pawn pawn)
        {
            ShowPartnerList(
                pawn,
                target => pawn.relations.DirectRelationExists(PawnRelationDefOf.Lover, target)
                    && !pawn.relations.DirectRelationExists(PawnRelationDefOf.Fiance, target)
                    && !pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, target),
                "LT.Debug.NoLover",
                target => TryPropose(pawn, target));
        }

        /// <summary>强制离婚：只列出配偶目标，走原版离婚逻辑并清理自定义记忆。</summary>
        private static void ForceDivorce(Pawn pawn)
        {
            ShowPartnerList(
                pawn,
                target => pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, target),
                "LT.Debug.NoSpouse",
                target => TryDivorce(pawn, target));
        }

        #region 实现

        /// <summary>
        /// 列出地图上满足前提的类人目标，选中后执行回调。
        /// 过滤在列表阶段完成，避免选中后才提示失败；无候选时按原因输出。
        /// </summary>
        private static void ShowPartnerList(
            Pawn pawn, Func<Pawn, bool> filter, string emptyReasonKey, Action<Pawn> action)
        {
            if (pawn?.MapHeld == null)
                return;

            var options = new List<DebugMenuOption>();
            int humanlikeCount = 0;
            foreach (Pawn other in pawn.MapHeld.mapPawns.AllPawnsSpawned)
            {
                if (other == pawn || other.Dead || !other.RaceProps.Humanlike)
                    continue;

                humanlikeCount++;
                if (filter != null && !filter(other))
                    continue;

                Pawn target = other;
                options.Add(new DebugMenuOption(
                    target.LabelShort + " (" + target.KindLabel + ")",
                    DebugMenuOptionMode.Action,
                    () => action(target)));
            }

            if (options.Count == 0)
            {
                string reasonKey = humanlikeCount == 0 ? "LT.Debug.NoTarget" : emptyReasonKey;
                Messages.Message(reasonKey.Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            Find.WindowStack.Add(new Dialog_DebugOptionListLister(options, null));
        }

        /// <summary>把恋人关系升级为订婚；无恋人关系时不做任何改动。</summary>
        private static void TryPropose(Pawn pawn, Pawn target)
        {
            if (pawn == null || target == null || pawn.Dead || target.Dead)
                return;

            if (!pawn.relations.DirectRelationExists(PawnRelationDefOf.Lover, target))
            {
                Messages.Message("LT.Debug.NoLover".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            if (pawn.relations.DirectRelationExists(PawnRelationDefOf.Fiance, target)
                || pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, target))
            {
                Messages.Message("LT.Debug.AlreadyPartner".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            // 与原版求婚一致：先移除恋人关系，再建立订婚，否则婚后会残留「情人」标签。
            pawn.relations.RemoveDirectRelation(PawnRelationDefOf.Lover, target);
            pawn.relations.AddDirectRelation(PawnRelationDefOf.Fiance, target);
            target.relations.nextMarriageNameChange =
                pawn.relations.nextMarriageNameChange = SpouseRelationUtility.Roll_NameChangeOnMarriage(pawn);

            SendProposalLetter(pawn, target);
        }

        /// <summary>
        /// 复刻原版求婚成功分支的 Letter（InteractionWorker_MarriageProposal 的 out 参数部分）。
        /// </summary>
        private static void SendProposalLetter(Pawn initiator, Pawn recipient)
        {
            if (!PawnUtility.ShouldSendNotificationAbout(initiator)
                && !PawnUtility.ShouldSendNotificationAbout(recipient))
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("LetterAcceptedProposal".Translate(
                initiator.Named("INITIATOR"), recipient.Named("RECIPIENT")).Resolve());

            MarriageNameChange change = initiator.relations.nextMarriageNameChange;
            if (change != MarriageNameChange.NoChange)
            {
                SpouseRelationUtility.DetermineManAndWomanSpouses(
                    initiator, recipient, out Pawn man, out Pawn woman);
                NameTriple? manName = man.Name as NameTriple;
                NameTriple? womanName = woman.Name as NameTriple;
                if (manName != null && womanName != null)
                {
                    sb.AppendLine();
                    if (change == MarriageNameChange.MansName)
                        sb.AppendLine("LetterAcceptedProposal_NameChange".Translate(
                            woman.Named("PAWN"), manName.Last).Resolve());
                    else
                        sb.AppendLine("LetterAcceptedProposal_NameChange".Translate(
                            man.Named("PAWN"), womanName.Last).Resolve());
                }
            }

            Find.LetterStack.ReceiveLetter(
                "LetterLabelAcceptedProposal".Translate(),
                sb.ToString().TrimEndNewlines(),
                LetterDefOf.PositiveEvent,
                new LookTargets(new TargetInfo[] { initiator, recipient }));
        }

        /// <summary>
        /// 直接调用原版离婚逻辑（InteractionWorker_Breakup），关系变更、心情、Tale 与 Letter 全部与原版一致。
        /// 无配偶关系时不做任何改动。
        /// </summary>
        private static void TryDivorce(Pawn pawn, Pawn target)
        {
            if (pawn == null || target == null || pawn.Dead || target.Dead)
                return;

            if (!pawn.relations.DirectRelationExists(PawnRelationDefOf.Spouse, target))
            {
                Messages.Message("LT.Debug.NoSpouse".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            var worker = new InteractionWorker_Breakup();
            worker.Interacted(
                pawn, target, new List<RulePackDef>(),
                out string letterText, out string letterLabel,
                out LetterDef letterDef, out LookTargets lookTargets);

            if (!letterLabel.NullOrEmpty() && !letterText.NullOrEmpty() && letterDef != null)
                Find.LetterStack.ReceiveLetter(letterLabel, letterText, letterDef, lookTargets);
        }

        #endregion
    }
}
