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
    /// <summary>养老任务核心 QuestPart（partial）：成员状态刷新、离图派发与成员名单查询。</summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        /// <summary>
        /// D113：住满或老人寿终后，用原版 LeaveQuestPartUtility.MakePawnsLeave 让成员恢复来源派系并离图；
        /// 倒地成员不强制离图（D80），恢复行动能力后再派发；每个成员只派发一次。
        /// </summary>
        private void DispatchMembersLeave(Map map)
        {
            List<Pawn> leaving = new List<Pawn>();
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                if (leaveDispatched.Contains(pawn))
                    continue;
                if (!pawn.Spawned || pawn.Map != map || pawn.Downed)
                    continue;
                leaving.Add(pawn);
            }
            if (leaving.Count == 0)
                return;

            // D116：住满首次派发离图时发本任务的离开 Letter（离开链路专用）；
            // 老人已寿终（自然死亡链路由完成 Letter 表达）/ 失败 / 中性结束均不发；同任务只发一封。
            bool notifyLeaving = stayComplete && !elderDeathCounted && leaveDispatched.Count == 0;
            ReleaseLord();
            if (quest != null)
                LeaveQuestPartUtility.MakePawnsLeave(leaving, false, quest, true);
            for (int i = 0; i < leaving.Count; i++)
            {
                leaveDispatched.Add(leaving[i]);
                RemoveFromExtraFaction(leaving[i]);
            }
            if (notifyLeaving)
                SendStayCompletedLetter(leaving);
            LTLogger.Msg(LTLogModule.Retirement, $"已派发 {leaving.Count} 名成员按原版方式离图。");
        }

        /// <summary>刷新成员状态，兜底信号漏接、囚禁、非任务离图等。</summary>
        private void RefreshMemberStates(int now)
        {
            List<Pawn> members = AllKnownMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (pawn == null)
                {
                    Fail("任务成员已消失");
                    return;
                }
                if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                    continue;

                // D116：老人首次自然/老年病死亡后，原 Pawn 已由 Pawn.Kill 转为 Corpse 并标记 Destroyed；
                // 已登记死亡先跳过，不按“成员消失”失败（复活检测由 Poll 的 HandleElderResurrected 处理）。
                if (pawn == elder && elderDead)
                    continue;

                if (pawn.Dead)
                {
                    HandleMemberKilled(pawn, null, true);
                    if (settled)
                        return;
                    continue;
                }

                if (pawn.Destroyed)
                {
                    Fail("任务成员已消失");
                    return;
                }

                // D107：到达后老人与子女本身就是玩家派系的临时殖民者（Quest Lodger）；
                // 只有被移出 ExtraFaction、成为永久玩家殖民者时才按“被招募”脱离任务名单。
                if (pawn.Faction == Faction.OfPlayer && !pawn.IsQuestLodger())
                {
                    HandleRecruited(pawn);
                    if (settled)
                        return;
                    continue;
                }

                if (pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony)
                {
                    Fail("任务成员被拘捕或奴役");
                    return;
                }

                Map? map = mapParent?.Map;
                if (!pawn.Spawned)
                {
                    Fail("任务成员非正常离开地图");
                    return;
                }
                if (map == null || pawn.Map != map)
                {
                    Fail("任务成员不在任务地图");
                    return;
                }
            }
        }

        private List<Pawn> AllKnownMembers()
        {
            List<Pawn> list = new List<Pawn>();
            if (elder != null)
                list.Add(elder);
            for (int i = 0; i < children.Count; i++)
            {
                if (children[i] != null)
                    list.Add(children[i]);
            }
            return list;
        }

        /// <summary>当前仍需行动/在场的成员。</summary>
        private List<Pawn> ActiveMembers()
        {
            List<Pawn> list = new List<Pawn>();
            ExcludeRemoved(elder, list);
            for (int i = 0; i < children.Count; i++)
                ExcludeRemoved(children[i], list);
            return list;
        }

        private void ExcludeRemoved(Pawn? pawn, List<Pawn> list)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed)
                return;
            if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                return;
            list.Add(pawn);
        }
    }
}
