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
    /// <summary>养老任务核心 QuestPart（partial）：送葬 Lord 的创建、阶段切换与释放。</summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        // ================= Lord 控制（D107：仅送葬 / 离图阶段接管临时殖民者） =================

        /// <summary>查找当前由本任务 LordJob_LTRetirement 接管的 Lord（按成员反查）。</summary>
        private Lord? FindRetirementLord()
        {
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Lord? lord = members[i].GetLord();
                if (lord?.LordJob is LordJob_LTRetirement && lord.ownedPawns.Count > 0)
                    return lord;
            }
            return null;
        }

        /// <summary>
        /// 取得或创建对应阶段的养老服务 Lord（仅 Burial / Leave / Dig；Idle 返回 null，交还普通殖民者 AI）。
        /// 已存在时会把新增的在场成员补入 Lord（例如老人复活后重新加入离图）。
        /// </summary>
        private Lord? EnsureLord(LTRetirementLordPhase phase)
        {
            if (phase == LTRetirementLordPhase.Idle)
                return null;

            Map? map = mapParent?.Map;
            if (map == null)
                return null;

            List<Pawn> spawned = new List<Pawn>();
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].Spawned && members[i].Map == map)
                    spawned.Add(members[i]);
            }
            if (spawned.Count == 0)
                return null;

            Lord? existing = FindRetirementLord();
            if (existing != null)
            {
                List<Pawn> missing = new List<Pawn>();
                for (int i = 0; i < spawned.Count; i++)
                {
                    Pawn pawn = spawned[i];
                    if (pawn.GetLord() == existing)
                        continue;
                    if (pawn.GetLord() == null && existing.CanAddPawn(pawn))
                        missing.Add(pawn);
                }
                if (missing.Count > 0)
                    existing.AddPawns(missing, true);
                return existing;
            }

            return LordMaker.MakeNewLord(
                spawned[0].Faction ?? Faction.OfPlayer,
                new LordJob_LTRetirement(phase), map, spawned);
        }

        /// <summary>按阶段切换任务 Lord；Idle 视为释放 Lord（门控等待 / 送葬中断 / 逗留期）。</summary>
        private void SetLordPhase(LTRetirementLordPhase phase)
        {
            if (phase == LTRetirementLordPhase.Idle)
            {
                ReleaseLord();
                return;
            }

            Lord? lord = EnsureLord(phase);
            if (lord?.LordJob is LordJob_LTRetirement job)
                job.SetPhase(lord, phase);
        }

        /// <summary>
        /// 释放任务 Lord 并把成员交还普通殖民者 AI：清除 Lord 设置的 duty、中断正在执行的送葬 / 离图 Job。
        /// 仅处理 LordJob_LTRetirement，不影响其它 Lord。
        /// </summary>
        private void ReleaseLord()
        {
            List<Pawn> members = AllKnownMembers();
            List<Pawn> released = new List<Pawn>();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                Lord? lord = pawn.GetLord();
                if (lord == null || !(lord.LordJob is LordJob_LTRetirement))
                    continue;
                if (!lord.ownedPawns.Contains(pawn))
                    continue;

                lord.Notify_PawnLost(pawn, PawnLostCondition.ForcedByQuest, null);
                released.Add(pawn);
            }

            for (int i = 0; i < released.Count; i++)
            {
                Pawn pawn = released[i];
                if (pawn.jobs?.curJob != null)
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
            }
        }
    }
}
