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
    /// <summary>养老任务核心 QuestPart（partial）：自然死亡后的送葬流程、坟墓选址与安葬 Job。</summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        // ================= 送葬 =================

        private void UpdateBurialState(int now, Map map)
        {
            if (!burialPending)
                return;

            if (!elderDead)
            {
                burialPending = false;
                return;
            }

            if (!HasLivingChildren())
            {
                AbortBurial("没有可送葬的子女");
                return;
            }

            if (burialStartTick <= 0)
                burialStartTick = now;

            if (elderCorpse == null && elder != null && elder.Dead)
                elderCorpse = elder.Corpse;

            if (elderCorpse == null || elderCorpse.Destroyed)
            {
                AbortBurial("老人尸体已不存在");
                return;
            }

            if (graveObject is Building_Grave grave && grave.HasAnyContents)
            {
                burialPending = false;
                LTLogger.Msg(LTLogModule.Retirement, "老人已安葬完成。");
                return;
            }

            if (burialStartTick > 0 && now - burialStartTick >= LTConstants.RetirementBurialTimeoutTicks)
                AbortBurial("安葬超时");
        }

        private void AbortBurial(string reason)
        {
            if (!burialPending)
                return;
            burialPending = false;
            burialAborted = true;
            LTLogger.Msg(LTLogModule.Retirement, "终止安葬流程：" + reason + "（尸体/蓝图/空坟按原版保留）。");
        }

        /// <summary>安葬 Duty 的 JobGiver 调用：任一在场存活未倒地的子女均可按当前阶段领取建造/搬运 Job。</summary>
        public Job? TryGetBurialJob(Pawn pawn)
        {
            if (settled || !burialPending || burialGateBlocked || pawn == null || pawn.Dead || pawn.Downed)
                return null;

            Map? map = mapParent?.Map;
            if (map == null || !pawn.Spawned || pawn.Map != map)
                return null;

            // D117：不再限定首名存活子女，任一在场存活、未倒地、未脱队的子女都可领取当前送葬 Job，
            // 多人并发由原版预约协调；首名子女被移除 / 身份改变 / 倒地不会卡死其他子女。
            bool isLivingChild = false;
            for (int i = 0; i < children.Count; i++)
            {
                Pawn child = children[i];
                if (child == pawn && !child.Dead && !child.Destroyed && !recruited.Contains(child)
                    && !leftSafely.Contains(child))
                {
                    isLivingChild = true;
                    break;
                }
            }
            if (!isLivingChild)
                return null;

            if (elderCorpse == null && elder != null && elder.Dead)
                elderCorpse = elder.Corpse;
            if (elderCorpse == null || elderCorpse.Destroyed || !elderCorpse.Spawned)
                return null;

            // D117：不强制解除尸体 / 坟墓的禁止交互。Home 外死亡由原版 SetForbiddenIfOutsideHomeArea 设禁止，
            // 玩家也可手动禁止；禁止期间暂停送葬 Job，待玩家解除或 D100 的半天（30000 tick）超时后放弃。
            if (elderCorpse.IsForbidden(Faction.OfPlayer))
                return null;
            if (!pawn.CanReach(elderCorpse, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                return null;

            if (!EnsureGraveObject(map, pawn) || graveObject == null || graveObject.Destroyed)
                return null;
            if (graveObject.IsForbidden(Faction.OfPlayer))
                return null;

            if (graveObject is Blueprint_Build blueprint)
            {
                if (!pawn.CanReach(blueprint, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                // D118：若玩家殖民者正在处理同一蓝图 / 框架 / 尸体 / 坟墓，则让行，避免预约失败报错。
                if (!pawn.CanReserve(blueprint, 1, -1))
                    return null;
                return JobMaker.MakeJob(JobDefOf.PlaceNoCostFrame, blueprint);
            }

            if (graveObject is Frame frame)
            {
                if (!frame.IsCompleted())
                    return null;
                if (!pawn.CanReach(frame, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                if (!pawn.CanReserve(frame, 1, -1))
                    return null;
                return JobMaker.MakeJob(JobDefOf.FinishFrame, frame);
            }

            if (graveObject is Building_Grave grave)
            {
                if (grave.HasAnyContents)
                    return null;
                if (!pawn.CanReach(grave, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                if (!pawn.CanReserve(elderCorpse, 1, -1))
                    return null;
                if (!pawn.CanReserve(grave, 1, -1))
                    return null;
                return JobMaker.MakeJob(JobDefOf.HaulToContainer, elderCorpse, grave);
            }

            return null;
        }

        /// <summary>确保墓地目标存在：定位到已有蓝图/框架/坟墓，或选择可达合法位置并放置蓝图。</summary>
        private bool EnsureGraveObject(Map map, Pawn worker)
        {
            if (graveObject != null && !graveObject.Destroyed)
                return true;

            if (graveCell.IsValid)
            {
                Thing? existing = FindExistingGraveThing(map, graveCell);
                if (existing != null)
                {
                    graveObject = existing;
                    return true;
                }
            }

            LTRetirementUtility.BurialGateState gate = LTRetirementUtility.ScanBurialGate(map);
            if (!LTRetirementUtility.TryFindGraveCell(map, gate, worker, out IntVec3 cell))
                return false;

            graveCell = cell;
            graveRot = Rot4.North;
            Blueprint_Build? blueprint = GenConstruct.PlaceBlueprintForBuild(
                ThingDefOf.Grave, graveCell, map, graveRot, Faction.OfPlayer, null, null, null, false);
            if (blueprint == null)
                return false;

            graveObject = blueprint;
            return true;
        }

        private static Thing? FindExistingGraveThing(Map map, IntVec3 cell)
        {
            CellRect rect = GenAdj.OccupiedRect(cell, Rot4.North, ThingDefOf.Grave.Size);
            foreach (IntVec3 c in rect)
            {
                List<Thing> things = map.thingGrid.ThingsListAt(c);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing thing = things[i];
                    if (thing is Building_Grave)
                        return thing;
                    if (thing is Blueprint_Build bp && bp.BuildDef == ThingDefOf.Grave)
                        return thing;
                    if (thing is Frame frame && frame.BuildDef == ThingDefOf.Grave)
                        return thing;
                }
            }
            return null;
        }
    }
}
