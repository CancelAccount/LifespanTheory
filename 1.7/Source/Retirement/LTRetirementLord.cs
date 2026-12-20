using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace LifespanTheory
{
    /// <summary>
    /// 养老 Lord 的阶段：Idle 表示不接管（成员作为临时殖民者走普通殖民者 AI），
    /// Burial 送葬、Leave 正常离图、Dig 拆墙离图。
    /// </summary>
    public enum LTRetirementLordPhase
    {
        Idle,
        Burial,
        Leave,
        Dig
    }

    /// <summary>
    /// 养老 LordJob（D107）：成员到达后是玩家派系临时殖民者，逗留期不创建 Lord；
    /// 仅在送葬与两段式离图（D79 / D80 / D81）时由 QuestPart 创建并驱动 toil。
    /// </summary>
    public class LordJob_LTRetirement : LordJob
    {
        private LTRetirementLordPhase initialPhase = LTRetirementLordPhase.Leave;

        public LordJob_LTRetirement()
        {
        }

        public LordJob_LTRetirement(LTRetirementLordPhase initialPhase)
        {
            this.initialPhase = initialPhase;
        }

        public override bool AddFleeToil => false;

        /// <summary>创建送葬 / 正常离图 / 拆墙离图三个 toil，并按创建时的阶段选择起始 toil。</summary>
        public override StateGraph CreateGraph()
        {
            StateGraph graph = new StateGraph();

            LordToil_LTRetirementBurial burial = new LordToil_LTRetirementBurial();
            graph.AddToil(burial);

            LordToil_LTRetirementExit leave = new LordToil_LTRetirementExit(LocomotionUrgency.Walk, false);
            graph.AddToil(leave);

            LordToil_LTRetirementExit dig = new LordToil_LTRetirementExit(LocomotionUrgency.Walk, true);
            graph.AddToil(dig);

            if (initialPhase == LTRetirementLordPhase.Burial)
                graph.StartingToil = burial;
            else if (initialPhase == LTRetirementLordPhase.Dig)
                graph.StartingToil = dig;
            else
                graph.StartingToil = leave;

            return graph;
        }

        /// <summary>按阶段切换 Lord 当前 toil（由 QuestPart 轮询调用）；Idle 由 QuestPart 释放 Lord 实现。</summary>
        public void SetPhase(Lord lord, LTRetirementLordPhase phase)
        {
            if (lord == null || lord.Graph == null || phase == LTRetirementLordPhase.Idle)
                return;

            LordToil? target = null;
            List<LordToil> toils = lord.Graph.lordToils;
            for (int i = 0; i < toils.Count; i++)
            {
                LordToil toil = toils[i];
                if (phase == LTRetirementLordPhase.Burial && toil is LordToil_LTRetirementBurial)
                {
                    target = toil;
                    break;
                }
                if ((phase == LTRetirementLordPhase.Leave || phase == LTRetirementLordPhase.Dig)
                    && toil is LordToil_LTRetirementExit exit
                    && exit.CanDig == (phase == LTRetirementLordPhase.Dig))
                {
                    target = toil;
                    break;
                }
            }

            if (target == null || lord.CurLordToil == target)
                return;

            LordToil? previous = lord.CurLordToil;
            lord.GotoToil(target);

            // 从离图阶段切回送葬时中断进行中的离图 Job（门控等待期间由 QuestPart 释放 Lord 中断）。
            if (previous is LordToil_LTRetirementExit && target is LordToil_LTRetirementBurial)
            {
                for (int i = 0; i < lord.ownedPawns.Count; i++)
                {
                    Pawn pawn = lord.ownedPawns[i];
                    if (pawn?.jobs?.curJob != null)
                        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false, true);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialPhase, "ltRetInitialPhase", LTRetirementLordPhase.Leave);
        }
    }

    /// <summary>送葬 toil：给子女分配 LT_RetirementBurial duty（含取食/休息/送葬/附近闲逛）。</summary>
    public class LordToil_LTRetirementBurial : LordToil
    {
        private static DutyDef? cachedDuty;

        private static DutyDef BurialDuty =>
            cachedDuty ??= DefDatabase<DutyDef>.GetNamed(LTConstants.RetirementBurialDutyDefName);

        public override void UpdateAllDuties()
        {
            DutyDef dutyDef = BurialDuty;
            if (dutyDef == null || lord == null)
                return;

            IntVec3 focus = FindFocus();
            for (int i = 0; i < lord.ownedPawns.Count; i++)
            {
                Pawn pawn = lord.ownedPawns[i];
                PawnDuty duty = focus.IsValid
                    ? new PawnDuty(dutyDef, new LocalTargetInfo(focus), 6f)
                    : new PawnDuty(dutyDef);
                pawn.mindState.duty = duty;
            }
        }

        private IntVec3 FindFocus()
        {
            if (lord == null || lord.ownedPawns.Count == 0)
                return IntVec3.Invalid;

            for (int i = 0; i < lord.ownedPawns.Count; i++)
            {
                LTRetirementQuestPart? part = LTRetirementUtility.FindActivePartForPawn(lord.ownedPawns[i]);
                if (part == null)
                    continue;
                if (part.graveCell.IsValid)
                    return part.graveCell;
                if (part.elderCorpse != null && part.elderCorpse.Spawned)
                    return part.elderCorpse.Position;
            }
            return lord.ownedPawns[0].Position;
        }

        public override void LordToilTick()
        {
            if (Find.TickManager.TicksGame % 250 == 0)
                UpdateAllDuties();
        }
    }

    /// <summary>离图 toil：沿用 LordToil_ExitMap 职责，但改用支持安全出口筛选的 LT_RetirementExit duty。</summary>
    public class LordToil_LTRetirementExit : LordToil_ExitMap
    {
        private static DutyDef? cachedDuty;

        public bool CanDig { get; }

        public LordToil_LTRetirementExit(LocomotionUrgency locomotion, bool canDig)
            : base(locomotion, canDig, true)
        {
            CanDig = canDig;
            useAvoidGrid = true;
        }

        public override DutyDef ExitDuty =>
            cachedDuty ??= DefDatabase<DutyDef>.GetNamedSilentFail(LTConstants.RetirementExitDutyDefName)
                ?? DutyDefOf.ExitMapBest;
    }

    /// <summary>安全离图 JobGiver：优先选择避开休眠敌人 R 格与房间触发器的出口，失败回退原版出口。</summary>
    public class JobGiver_LTRetirementExitBest : JobGiver_ExitMapBest
    {
        protected override bool TryFindGoodExitDest(Pawn pawn, bool canDig, bool canBash, out IntVec3 spot)
        {
            if (LTRetirementUtility.TryFindSafeExitSpot(pawn, canDig, canBash, out spot))
                return true;

            TraverseMode mode = canDig ? TraverseMode.PassAllDestroyableThings : TraverseMode.ByPawn;
            return RCellFinder.TryFindBestExitSpot(pawn, out spot, mode, canBash);
        }
    }

    /// <summary>送葬 JobGiver：由养老 quest part 决定当前子女应建造坟墓、完成框架或搬运尸体。</summary>
    public class JobGiver_LTRetirementBurial : ThinkNode_JobGiver
    {
        protected override Job? TryGiveJob(Pawn pawn)
        {
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePartForPawn(pawn);
            return part?.TryGetBurialJob(pawn);
        }
    }
}
