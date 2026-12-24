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
    /// <summary>养老任务核心 QuestPart（partial）：任务信号、死亡 / 复活、招募与离图标记。</summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        // ================= 信号 / 死亡 / 招募 =================

        public override void Notify_QuestSignalReceived(Signal signal)
        {
            base.Notify_QuestSignalReceived(signal);
            if (settled || string.IsNullOrEmpty(questTag))
                return;

            string prefix = questTag + ".";
            if (!signal.tag.StartsWith(prefix, StringComparison.Ordinal))
                return;

            string kind = signal.tag.Substring(prefix.Length);
            if (!signal.args.TryGetArg<Pawn>("SUBJECT", out Pawn pawn) || pawn == null || !OwnsMember(pawn))
                return;
            if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                return;

            switch (kind)
            {
                case "LeftMap":
                    if (leaveAuthorized)
                        MarkLeftSafely(pawn);
                    else
                        Fail("任务成员提前/非正常离图");
                    break;
                case "Recruited":
                    HandleRecruited(pawn);
                    break;
                case "Rescued":
                    break;
                case "Arrested":
                case "Kidnapped":
                case "Banished":
                case "RanWild":
                case "Enslaved":
                case "BecameMutant":
                case "Destroyed":
                    // Pawn.Kill 先经 base.Kill → Thing.Destroy 发出 "Destroyed"，之后才在 Pawn.Kill 末尾
                    // 调用 Find.QuestManager.Notify_PawnKilled（Pawn.cs#L2261 / #L2327）。
                    // 已死成员忽略此信号，由 Notify_PawnKilled 按善终 / 老年病 / 暴力判定；仅未死即被销毁判异常。
                    if (!pawn.Dead)
                        Fail("任务成员发生异常状态：Destroyed");
                    break;
                case "LeftBehind":
                    Fail("任务成员发生异常状态：" + kind);
                    break;
            }
        }

        public override void Notify_PawnKilled(Pawn pawn, DamageInfo? dinfo)
        {
            base.Notify_PawnKilled(pawn, dinfo);
            if (settled || !arrived || pawn == null || !OwnsMember(pawn))
                return;
            if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                return;
            HandleMemberKilled(pawn, dinfo, false);
        }

        public override void Notify_FactionRemoved(Faction removedFaction)
        {
            base.Notify_FactionRemoved(removedFaction);
            if (!settled && removedFaction == faction)
                Fail("来源派系已被移除");
        }

        /// <summary>由 Patch_LTRetirementDeathCause 在 Pawn.Kill 前缀记录 exactCulprit。</summary>
        public void RecordDeathCulprit(Pawn pawn, Hediff? culprit)
        {
            if (pawn != elder || culprit == null)
                return;
            pendingDeathCulpritDef = culprit.def;
            pendingDeathCulpritTick = Find.TickManager.TicksGame;
        }

        private void HandleMemberKilled(Pawn pawn, DamageInfo? dinfo, bool fallback)
        {
            if (pawn == elder)
            {
                if (elderDeathCounted || elderDead)
                {
                    Fail("老人复活后再次死亡");
                    return;
                }

                bool natural = LTNaturalDeath.IsNaturalDeathVictim(pawn);
                bool oldAge = !natural
                    && dinfo == null
                    && pendingDeathCulpritDef != null
                    && Find.TickManager.TicksGame - pendingDeathCulpritTick <= 2
                    && LTRetirementUtility.IsOldAgeDiseaseCulprit(pawn, pendingDeathCulpritDef);

                if (!natural && !oldAge && fallback)
                {
                    // 读档后丢失了瞬时 culprit，只能确认不是善终死因。
                    oldAge = false;
                }

                if (!natural && !oldAge)
                {
                    Fail("老人非正常死亡");
                    return;
                }

                elderDead = true;
                elderDeathCounted = true;
                lastElderDeathWasNatural = natural;
                leaveAuthorized = true;
                elderCorpse = pawn.Corpse;
                if (natural)
                    LTNaturalDeath.SendLetterForQuestGuest(pawn);
                LTLogger.Msg(LTLogModule.Retirement,
                    $"老人 {LabelOf(pawn)} {(natural ? "善终" : "死于老年病")}，任务进入结算/送葬阶段。");

                if (!HasLivingChildren())
                {
                    Complete();
                    return;
                }

                burialPending = true;
                burialStartTick = Find.TickManager.TicksGame;
                graveCell = IntVec3.Invalid;
                graveObject = null;
                SendBurialMessage();
                return;
            }

            if (children.Contains(pawn))
                Fail("子女死亡");
        }

        private bool HasLivingChildren()
        {
            for (int i = 0; i < children.Count; i++)
            {
                Pawn child = children[i];
                if (child != null && !child.Dead && !child.Destroyed
                    && !recruited.Contains(child) && !leftSafely.Contains(child))
                    return true;
            }
            return false;
        }

        private void HandleElderResurrected()
        {
            elderDead = false;
            burialPending = false;
            ReleaseEmptyGraveClaim();
            elderCorpse = null;
            graveCell = IntVec3.Invalid;
            graveObject = null;
            LTLogger.Msg(LTLogModule.Retirement, "老人被复活：取消安葬并重新计入存活成员；善终/老年病不再生效。");
            if (!stayComplete && !leaveAuthorized)
                leaveAuthorized = false;
        }

        private void HandleRecruited(Pawn pawn)
        {
            if (pawn == elder)
            {
                recruited.Add(pawn);
                LTLogger.Msg(LTLogModule.Retirement, "老人被绕过拦截招募：任务以 Unknown 中性结束。");
                EndNeutral();
                return;
            }

            if (!children.Contains(pawn))
                return;

            recruited.Add(pawn);
            children.Remove(pawn);
            RemoveFromExtraFaction(pawn);
            RemoveQuestTag(pawn);
            RemoveFromLord(pawn);
            LTLogger.Msg(LTLogModule.Retirement, $"子女 {LabelOf(pawn)} 被招募，脱离任务名单。");
            CheckCompletion();
        }

        private void MarkLeftSafely(Pawn pawn)
        {
            if (!leftSafely.Add(pawn))
                return;
            if (pawn == elder)
                elderLeftSafely = true;
            LTLogger.Msg(LTLogModule.Retirement, $"任务成员 {LabelOf(pawn)} 安全离图。");
            CheckCompletion();
        }

        private void RemoveQuestTag(Pawn pawn)
        {
            if (pawn == null || pawn.questTags == null || string.IsNullOrEmpty(questTag))
                return;
            pawn.questTags.Remove(questTag);
        }

        private void RemoveAllQuestTags()
        {
            List<Pawn> members = AllKnownMembers();
            for (int i = 0; i < members.Count; i++)
                RemoveQuestTag(members[i]);
        }

        private void RemoveFromExtraFaction(Pawn pawn)
        {
            if (quest == null)
                return;
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] is QuestPart_ExtraFaction extra && extra.affectedPawns != null)
                {
                    if (extra.affectedPawns.Remove(pawn) && extra.extraFaction?.faction != null)
                        extra.extraFaction.faction.Notify_MemberLeftExtraFaction(pawn);
                }
            }
        }

        private void RemoveFromLord(Pawn pawn)
        {
            Lord? lord = pawn?.GetLord();
            if (lord != null)
                lord.Notify_PawnLost(pawn, PawnLostCondition.ForcedByQuest, null);
        }
    }
}
