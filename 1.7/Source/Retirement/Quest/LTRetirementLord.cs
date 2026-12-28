using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace LifespanTheory
{
    /// <summary>
    /// 养老 Lord 的阶段：Idle 表示不接管（成员作为临时殖民者走普通殖民者 AI），
    /// Burial 送葬（D113：离图阶段已改用原版 LeaveQuestPartUtility，不再由本 mod Lord 驱动）。
    /// </summary>
    public enum LTRetirementLordPhase
    {
        Idle,
        Burial
    }

    /// <summary>
    /// 养老 LordJob（D113）：成员到达后是玩家派系临时殖民者，逗留期不创建 Lord；
    /// 仅在送葬阶段由 QuestPart 创建并驱动 toil。
    /// </summary>
    public class LordJob_LTRetirement : LordJob
    {
        private LTRetirementLordPhase initialPhase = LTRetirementLordPhase.Burial;

        public LordJob_LTRetirement()
        {
        }

        public LordJob_LTRetirement(LTRetirementLordPhase initialPhase)
        {
            this.initialPhase = initialPhase;
        }

        public override bool AddFleeToil => false;

        /// <summary>仅创建送葬 toil；离图由原版 LordJob_ExitMapBest 接管。</summary>
        public override StateGraph CreateGraph()
        {
            StateGraph graph = new StateGraph();
            LordToil_LTRetirementBurial burial = new LordToil_LTRetirementBurial();
            graph.AddToil(burial);
            graph.StartingToil = burial;
            return graph;
        }

        /// <summary>按阶段切换 Lord 当前 toil（由 QuestPart 轮询调用）；Idle 由 QuestPart 释放 Lord 实现。</summary>
        public void SetPhase(Lord lord, LTRetirementLordPhase phase)
        {
            if (lord == null || lord.Graph == null || phase != LTRetirementLordPhase.Burial)
                return;

            LordToil? target = null;
            for (int i = 0; i < lord.Graph.lordToils.Count; i++)
            {
                if (lord.Graph.lordToils[i] is LordToil_LTRetirementBurial burial)
                {
                    target = burial;
                    break;
                }
            }

            if (target == null)
                return;
            if (lord.CurLordToil == target)
            {
                // 轮询重试：即使已在送葬 toil，也重新分配 duty，避免首次分配时子女未接管而后续不再尝试。
                target.UpdateAllDuties();
                return;
            }
            lord.GotoToil(target);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialPhase, "ltRetInitialPhase", LTRetirementLordPhase.Burial);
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
