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

        // 仅运行时用于日志去重，不写入存档。
        private bool burialGateWasBlocked;
        private bool burialDutyLogged;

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

            // D129：老人本人已入土（儿女、玩家或其它殖民者安葬进任意坟墓 / 石棺）才视为安葬完成，
            // 不再以“坟墓里有任意尸体（HasAnyContents）”作为完成条件，避免被其它尸体占用时误判完成。
            if (IsElderBuried())
            {
                burialPending = false;
                LTLogger.Msg(LTLogModule.Retirement, "老人已安葬完成。");
                return;
            }

            // D129：刷新墓地目标（蓝图 → 框架 → 坟墓），并在建成后确保墓主锁定为老人；
            // 若已被其它尸体占用或被玩家指定给其它人，则放弃当前墓地并改选新址。
            RefreshGraveObject(map);
            if (graveObject is Building_Grave grave)
            {
                if (grave.HasCorpse)
                {
                    ClearGraveTarget("目标坟墓被其它尸体占用");
                }
                else if (grave.AssignedPawn != null && grave.AssignedPawn != elder)
                {
                    ClearGraveTarget("目标坟墓已被指定给其它人");
                }
                else
                {
                    TryAssignGraveToElder(grave);
                }
            }

            if (burialStartTick > 0 && now - burialStartTick >= LTConstants.RetirementBurialTimeoutTicks)
                AbortBurial("安葬超时");
        }

        private void AbortBurial(string reason)
        {
            if (!burialPending)
                return;
            ReleaseEmptyGraveClaim();
            burialPending = false;
            burialAborted = true;
            LTLogger.Msg(LTLogModule.Retirement, "终止安葬流程：" + reason + "（尸体/蓝图/空坟按原版保留）。");
        }

        /// <summary>D129：老人尸体是否已入土于任意坟墓 / 石棺（Building_Grave 含 Building_Sarcophagus）。</summary>
        private bool IsElderBuried()
        {
            if (elderCorpse == null || elderCorpse.Destroyed)
                return false;
            return elderCorpse.ParentHolder is Building_Grave;
        }

        /// <summary>D129：指定坟墓内是否存放着老人本人的尸体。</summary>
        private bool IsElderCorpseInGrave(Building_Grave grave)
        {
            if (grave == null || !grave.HasCorpse)
                return false;
            Corpse? corpse = grave.Corpse;
            return corpse != null && (corpse == elderCorpse || (elder != null && corpse.InnerPawn == elder));
        }

        /// <summary>
        /// D129：把坟墓的墓主锁定为老人。原版 Building_Grave.Accepts 在 AssignedPawn 非空时只接受该 pawn 的尸体，
        /// 从而避免多个尸体并存时其它尸体占用本任务建造的坟墓；ClaimGrave 同时把坟墓存储优先级提为 Critical，
        /// 普通殖民者也会优先帮忙安葬老人。
        /// 注意：Pawn.Kill 末尾经 Thing.Kill → Destroy(KillFinalize) 会把原 Pawn 标记为 Destroyed，
        /// 但 Corpse.InnerPawn.ownership 仍有效且原版支持给已故角色指定墓主，不能以 elder.Destroyed 提前返回。
        /// </summary>
        private bool TryAssignGraveToElder(Building_Grave grave)
        {
            if (grave == null || grave.Destroyed || !grave.Spawned)
                return false;
            if (elder == null)
                return false;
            if (elderCorpse == null && elder.Dead)
                elderCorpse = elder.Corpse;
            if (elderCorpse == null || elderCorpse.Destroyed)
                return false;
            if (grave.HasCorpse)
                return IsElderCorpseInGrave(grave);
            if (grave.AssignedPawn == elder)
                return true;
            if (grave.AssignedPawn != null)
                return false;
            if (elder.ownership == null || grave.CompAssignableToPawn == null)
                return false;

            elder.ownership.ClaimGrave(grave);
            if (grave.AssignedPawn == elder)
            {
                LTLogger.Msg(LTLogModule.Retirement,
                    $"已将墓地 {grave.Position} 指定给老人 {LabelOf(elder)}，避免其它尸体占用。");
                return true;
            }
            return false;
        }

        /// <summary>D129：坟墓框架完工瞬间由 Harmony Postfix 调用，立即锁定墓主并刷新目标引用。</summary>
        public void Notify_GraveBuilt(Building_Grave grave)
        {
            if (settled || !burialPending || grave == null || grave.Destroyed || !grave.Spawned)
                return;
            if (!graveCell.IsValid || grave.Position != graveCell)
                return;
            graveObject = grave;
            if (!TryAssignGraveToElder(grave))
                LTLogger.Warn(LTLogModule.Retirement, "坟墓建成瞬间锁定墓主失败，将在下次轮询重试。");
        }

        /// <summary>D129：放弃当前墓地目标（清空引用后下次 TryGetBurialJob / 轮询会重新选址放蓝图）。</summary>
        private void ClearGraveTarget(string reason)
        {
            ReleaseEmptyGraveClaim();
            LTLogger.Warn(LTLogModule.Retirement, $"放弃当前墓地目标：{reason}，将重新选址安葬。");
            graveCell = IntVec3.Invalid;
            graveObject = null;
        }

        /// <summary>D129：解除本任务对空坟墓的墓主指定（放弃 / 中止 / 复活 / 失败时调用），不解除玩家自行指定的墓主。</summary>
        private void ReleaseEmptyGraveClaim()
        {
            if (elder?.ownership == null)
                return;
            if (graveObject is Building_Grave grave && !grave.HasCorpse
                && grave.AssignedPawn == elder && elder.ownership.AssignedGrave == grave)
                elder.ownership.UnclaimGrave();
        }

        /// <summary>D129：当 graveObject 已被销毁（蓝图→框架→坟墓转换）时，按 graveCell 重新定位新阶段物体。</summary>
        private void RefreshGraveObject(Map map)
        {
            if (graveObject != null && !graveObject.Destroyed)
                return;
            if (!graveCell.IsValid)
                return;
            Thing? existing = FindExistingGraveThing(map, graveCell);
            if (existing != null)
                graveObject = existing;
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
                // D129：只认老人本人已入土；若坟墓被其它尸体占用或已被指定给他人，放弃当前墓地并重新选址。
                if (IsElderBuried() || IsElderCorpseInGrave(grave))
                    return null;
                if (grave.HasCorpse)
                {
                    ClearGraveTarget("目标坟墓被其它尸体占用");
                    return null;
                }
                if (!TryAssignGraveToElder(grave))
                {
                    if (grave.AssignedPawn != null && grave.AssignedPawn != elder)
                        ClearGraveTarget("目标坟墓已被指定给其它人");
                    return null;
                }
                if (!pawn.CanReach(grave, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                if (!pawn.CanReserve(elderCorpse, 1, -1))
                    return null;
                if (!pawn.CanReserve(grave, 1, -1))
                    return null;
                // 用原版 HaulToContainerJob 设置 job.count 与 haulMode，避免 count 为 -1 触发 StartCarryThing 报错。
                return HaulAIUtility.HaulToContainerJob(pawn, elderCorpse, grave);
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
                    if (existing is Building_Grave existingGrave)
                        TryAssignGraveToElder(existingGrave);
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

        /// <summary>D129：按墓地格定位蓝图 / 框架 / 坟墓；已装入其它尸体或已指定给他人的坟墓视为不可用，返回 null。</summary>
        private Thing? FindExistingGraveThing(Map map, IntVec3 cell)
        {
            CellRect rect = GenAdj.OccupiedRect(cell, Rot4.North, ThingDefOf.Grave.Size);
            foreach (IntVec3 c in rect)
            {
                List<Thing> things = map.thingGrid.ThingsListAt(c);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing thing = things[i];
                    if (thing is Building_Grave grave)
                    {
                        if (grave.HasCorpse)
                            return IsElderCorpseInGrave(grave) ? grave : null;
                        if (grave.AssignedPawn != null && grave.AssignedPawn != elder)
                            return null;
                        return grave;
                    }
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
