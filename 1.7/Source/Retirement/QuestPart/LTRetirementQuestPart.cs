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
    /// <summary>
    /// 养老任务核心 QuestPart：成员状态、住满计时、完成/失败、心情采样与好感结算、送葬协调。
    /// D107 / D113：老人与子女到达后是玩家派系的临时殖民者（Quest Lodger）；逗留期不归任务 Lord 控制，
    /// 仅送葬阶段创建任务 Lord；离图改用原版 LeaveQuestPartUtility（安全门控与离图已拆分至 SafeQuestExit）。
    /// 由 LTRetirementComponent 每 250 tick 调用 Poll；信号与死亡回调用于即时结算。
    /// </summary>
    public partial class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
    {
        // ===== 存档状态 =====
        public Faction? faction;
        public MapParent? mapParent;
        public Pawn? elder;
        public List<Pawn> children = new List<Pawn>();
        public PawnKindDef? pendingKind;
        public int plannedChildrenCount;
        public string elderName = string.Empty;
        public Gender elderGender = Gender.None;
        public string questTag = string.Empty;
        public bool accepted;
        public bool generationFailed;
        public int durationDays;
        public int stayTicks;
        public int startTick;
        public int arrivedTick;
        public IntVec3 gatherPoint = IntVec3.Invalid;

        public bool arrived;
        public bool settled;
        public bool failed;
        public bool leaveAuthorized;
        public bool stayComplete;
        public bool elderDead;
        public bool elderDeathCounted;
        public bool elderLeftSafely;
        public bool lastElderDeathWasNatural;
        public bool burialPending;
        public bool burialAborted;
        public int burialStartTick;
        public IntVec3 graveCell = IntVec3.Invalid;
        public Rot4 graveRot = Rot4.North;
        public Thing? graveObject;
        public Corpse? elderCorpse;

        public HashSet<Pawn> leftSafely = new HashSet<Pawn>();
        public HashSet<Pawn> recruited = new HashSet<Pawn>();
        public HashSet<Pawn> leaveDispatched = new HashSet<Pawn>();

        public bool cooldownRecorded;
        public bool rewardSettled;
        /// <summary>D116：住满离开 Letter 是否已发送，避免离图完成时再发一次自然死亡完成 Letter。</summary>
        public bool stayCompletedLetterSent;

        public float moodSum;
        public int moodCount;

        // D126（M18）：低心情失败路径——到达时随机阈值，逗留期连续低于阈值累计时长。
        public float lowMoodThreshold;
        public int moodBelowTicks;
        public int lastLowMoodCheckTick = -1;

        // ===== 非持久化瞬态 =====
        private HediffDef? pendingDeathCulpritDef;
        private int pendingDeathCulpritTick = -1;
        /// <summary>D114：上次轮询时送葬是否被非休眠敌人阻断，供 TryGetBurialJob 拦截。</summary>
        private bool burialGateBlocked;

        public override IEnumerable<Faction> InvolvedFactions
        {
            get
            {
                if (faction != null)
                    yield return faction;
            }
        }

        public override bool QuestPartReserves(Pawn p) => OwnsMember(p);

        /// <summary>是否为任务成员（老人或子女，含已离图/已招募的历史记录）。</summary>
        public bool OwnsMember(Pawn? pawn)
        {
            if (pawn == null)
                return false;
            return pawn == elder || children.Contains(pawn);
        }

        /// <summary>是否仍是需要结算的在场成员。</summary>
        public bool IsRemainingMember(Pawn? pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed)
                return false;
            if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                return false;
            return pawn == elder || children.Contains(pawn);
        }

        /// <summary>剩余停留 tick（到达后按 stayTicks 计算；未到达返回 0），供任务面板与成员标记显示（D107）。</summary>
        public int GetStayRemainingTicks(int now)
        {
            if (!arrived)
                return 0;
            return Mathf.Max(0, arrivedTick + stayTicks - now);
        }

        public override void PostQuestAdded()
        {
            base.PostQuestAdded();
        }

        /// <summary>
        /// 玩家在任务面板选择接受后才生成老人在内的相关 pawn；此前只保存派系 / kind / 地图与时长计划，
        /// 并把生成结果填入预先创建好的 ExtraFaction 与到达 part。
        /// </summary>
        public override void PreQuestAccept()
        {
            base.PreQuestAccept();
            if (accepted)
                return;

            accepted = true;
            startTick = Find.TickManager.TicksGame;
            Map? map = mapParent?.Map;
            if (faction == null || pendingKind == null || map == null
                || faction.defeated || faction.Hidden || faction.HostileTo(Faction.OfPlayer))
            {
                generationFailed = true;
                LTLogger.Warn(LTLogModule.Retirement, "接受养老任务时来源派系或地图已不可用，取消本次任务。");
                return;
            }

            if (!LTRetirementUtility.TryGenerateGuests(
                    faction, pendingKind, plannedChildrenCount, elderName,
                    elderGender == Gender.None ? null : elderGender, map,
                    out Pawn elderPawn, out List<Pawn> childrenPawns))
            {
                generationFailed = true;
                LTLogger.Warn(LTLogModule.Retirement, "接受养老任务时客人生成失败，取消本次任务。");
                return;
            }

            elder = elderPawn;
            children = childrenPawns;
            questTag = "Quest" + (quest?.id ?? 0) + "." + LTConstants.RetirementMemberQuestTag;

            List<Pawn> all = AllKnownMembers();
            for (int i = 0; i < all.Count; i++)
                QuestUtility.AddQuestTag(ref all[i].questTags, questTag);

            if (quest != null)
            {
                List<QuestPart> parts = quest.PartsListForReading;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i] is QuestPart_ExtraFaction extra && extra.extraFaction?.faction == faction)
                    {
                        extra.affectedPawns.Clear();
                        extra.affectedPawns.AddRange(all);
                    }
                    else if (parts[i] is QuestPart_LTRetirementArrive arrive)
                    {
                        arrive.pawns.Clear();
                        arrive.pawns.AddRange(all);
                        arrive.inSignal = quest.InitiateSignal;
                    }
                    else if (parts[i] is QuestPart_WorkDisabled workDisabled)
                    {
                        // D107：只禁用老人全部工作；子女作为临时殖民者可正常被分配工作。
                        workDisabled.pawns.Clear();
                        workDisabled.pawns.Add(elder);
                        workDisabled.disabledWorkTags = WorkTags.AllWork;
                    }
                }
            }

            if (!gatherPoint.IsValid || !gatherPoint.InBounds(map))
                gatherPoint = LTRetirementUtility.FindGatherPoint(map);
            LTLogger.Msg(LTLogModule.Retirement,
                $"养老任务已被接受并生成客人：老人 {LabelOf(elder)}，子女 {children.Count} 名。");
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref faction, "ltRetFaction");
            Scribe_References.Look(ref mapParent, "ltRetMapParent");
            Scribe_References.Look(ref elder, "ltRetElder");
            Scribe_Collections.Look(ref children, "ltRetChildren", LookMode.Reference);
            Scribe_Defs.Look(ref pendingKind, "ltRetPendingKind");
            Scribe_Values.Look(ref plannedChildrenCount, "ltRetPlannedChildrenCount", 0);
            Scribe_Values.Look(ref elderName, "ltRetElderName", string.Empty);
            Scribe_Values.Look(ref elderGender, "ltRetElderGender", Gender.None);
            Scribe_Values.Look(ref questTag, "ltRetQuestTag", string.Empty);
            Scribe_Values.Look(ref accepted, "ltRetAccepted", false);
            Scribe_Values.Look(ref generationFailed, "ltRetGenerationFailed", false);
            Scribe_Values.Look(ref durationDays, "ltRetDurationDays", 0);
            Scribe_Values.Look(ref stayTicks, "ltRetStayTicks", 0);
            Scribe_Values.Look(ref startTick, "ltRetStartTick", 0);
            Scribe_Values.Look(ref arrivedTick, "ltRetArrivedTick", 0);
            Scribe_Values.Look(ref gatherPoint, "ltRetGatherPoint", IntVec3.Invalid);
            Scribe_Values.Look(ref arrived, "ltRetArrived", false);
            Scribe_Values.Look(ref settled, "ltRetSettled", false);
            Scribe_Values.Look(ref failed, "ltRetFailed", false);
            Scribe_Values.Look(ref leaveAuthorized, "ltRetLeaveAuthorized", false);
            Scribe_Values.Look(ref stayComplete, "ltRetStayComplete", false);
            Scribe_Values.Look(ref elderDead, "ltRetElderDead", false);
            Scribe_Values.Look(ref elderDeathCounted, "ltRetElderDeathCounted", false);
            Scribe_Values.Look(ref elderLeftSafely, "ltRetElderLeftSafely", false);
            Scribe_Values.Look(ref lastElderDeathWasNatural, "ltRetLastElderDeathWasNatural", false);
            Scribe_Values.Look(ref burialPending, "ltRetBurialPending", false);
            Scribe_Values.Look(ref burialAborted, "ltRetBurialAborted", false);
            Scribe_Values.Look(ref burialStartTick, "ltRetBurialStartTick", 0);
            Scribe_Values.Look(ref graveCell, "ltRetGraveCell", IntVec3.Invalid);
            Scribe_Values.Look(ref graveRot, "ltRetGraveRot", Rot4.North);
            Scribe_References.Look(ref graveObject, "ltRetGraveObject");
            Scribe_References.Look(ref elderCorpse, "ltRetElderCorpse");
            Scribe_Collections.Look(ref leftSafely, "ltRetLeftSafely", LookMode.Reference);
            Scribe_Collections.Look(ref recruited, "ltRetRecruited", LookMode.Reference);
            Scribe_Collections.Look(ref leaveDispatched, "ltRetLeaveDispatched", LookMode.Reference);
            Scribe_Values.Look(ref cooldownRecorded, "ltRetCooldownRecorded", false);
            Scribe_Values.Look(ref rewardSettled, "ltRetRewardSettled", false);
            Scribe_Values.Look(ref stayCompletedLetterSent, "ltRetStayCompletedLetterSent", false);
            Scribe_Values.Look(ref moodSum, "ltRetMoodSum", 0f);
            Scribe_Values.Look(ref moodCount, "ltRetMoodCount", 0);
            Scribe_Values.Look(ref lowMoodThreshold, "ltRetLowMoodThreshold", 0f);
            Scribe_Values.Look(ref moodBelowTicks, "ltRetMoodBelowTicks", 0);
            Scribe_Values.Look(ref lastLowMoodCheckTick, "ltRetLastLowMoodCheckTick", -1);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (children == null)
                    children = new List<Pawn>();
                if (leftSafely == null)
                    leftSafely = new HashSet<Pawn>();
                if (recruited == null)
                    recruited = new HashSet<Pawn>();
                if (leaveDispatched == null)
                    leaveDispatched = new HashSet<Pawn>();
                children.RemoveAll(p => p == null);
                leftSafely.RemoveWhere(p => p == null);
                recruited.RemoveWhere(p => p == null);
                leaveDispatched.RemoveWhere(p => p == null);
            }
        }

        public override void Cleanup()
        {
            base.Cleanup();
            if (!cooldownRecorded && accepted)
            {
                cooldownRecorded = true;
                int now = Find.TickManager.TicksGame;
                LTRetirementComponent.Instance?.NotifyEnded(startTick, now);
            }
            RemoveAllQuestTags();
            settled = true;
        }

        // ================= ILTNaturalDeathAllowed（D49 / D83） =================

        /// <summary>只允许养老任务老人参与善终；首次自然/老年病死亡后（含复活）不再放行。</summary>
        public bool AllowsNaturalDeath(Pawn pawn)
        {
            if (pawn == null || settled || !arrived)
                return false;
            if (pawn != elder || elderDeathCounted || elderDead)
                return false;
            if (leftSafely.Contains(pawn) || recruited.Contains(pawn))
                return false;
            return true;
        }

        // ================= 到达与轮询 =================

        /// <summary>达人到达回调（由 QuestPart_LTRetirementArrive 在 spawn 后调用）。</summary>
        public void OnMembersArrived()
        {
            if (settled || arrived)
                return;

            int now = Find.TickManager.TicksGame;
            arrived = true;
            arrivedTick = now;
            // D126：到达时等概率抽取低心情失败阈值（25% / 30% / 35%），并重置连续计时基线。
            lowMoodThreshold = LTConstants.RetirementLowMoodThresholds.RandomElement();
            moodBelowTicks = 0;
            lastLowMoodCheckTick = now;
            if (startTick <= 0)
                startTick = now;
            Map? map = mapParent?.Map;
            if (map != null && (!gatherPoint.IsValid || !gatherPoint.InBounds(map)))
                gatherPoint = LTRetirementUtility.FindGatherPoint(map);

            // D107：成员到达后是玩家派系的临时殖民者，逗留期不创建任务 Lord，交给普通殖民者 AI；
            // 只有送葬 / 离图阶段才由任务 Lord 接管。
            DisableElderWork(elder);
            TechLevel sourceTechLevel = faction?.def?.techLevel ?? TechLevel.Undefined;
            if (LTCaneUtility.TryEquipCaneForLowMoving(elder, sourceTechLevel))
            {
                LTLogger.Msg(LTLogModule.Retirement,
                    $"老人 {LabelOf(elder)} 到达时移动能力不高于 {LTConstants.CaneMovingFloor:P0}（来源派系科技等级 {sourceTechLevel}），已自动装备拐杖。");
            }
            SendLetter(LTConstants.RetirementLetterArrivedLabelKey, LTConstants.RetirementLetterArrivedTextKey,
                LetterDefOf.PositiveEvent);
            LTLogger.Msg(LTLogModule.Retirement,
                $"养老任务开始：老人 {LabelOf(elder)}，子女 {children.Count} 名，持续 {durationDays} 天。");
        }

        /// <summary>
        /// D107：老人到达玩家殖民地后禁掉全部工作。QuestPart_WorkDisabled 已使 WorkTypeIsDisabled 全为 true，
        /// 这里再确保工作优先级初始化后清零并刷新缓存，避免 SetFaction 初始化时留下可执行的工作。
        /// </summary>
        private static void DisableElderWork(Pawn? pawn)
        {
            if (pawn == null || pawn.workSettings == null)
                return;
            pawn.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
            pawn.workSettings.DisableAll();
            pawn.Notify_DisabledWorkTypesChanged();
        }

        /// <summary>由 LTRetirementComponent 每 250 tick 调用。</summary>
        public void Poll(int now)
        {
            if (settled)
                return;
            if (generationFailed)
            {
                LTLogger.Warn(LTLogModule.Retirement, "接受任务时客人生成/来源校验失败，任务以 InvalidPreAcceptance 结束。");
                Finish(QuestEndOutcome.InvalidPreAcceptance);
                return;
            }
            if (!arrived)
                return;

            if (faction == null || faction.defeated || faction.Hidden || faction.HostileTo(Faction.OfPlayer))
            {
                Fail("来源派系不可用、被移除或已敌对");
                return;
            }

            RefreshMemberStates(now);
            if (settled)
                return;

            SampleMood();

            if (!stayComplete && now - arrivedTick >= stayTicks)
            {
                stayComplete = true;
                LTLogger.Msg(LTLogModule.Retirement, "老人住满期限，进入待离开状态。");
            }

            if (stayComplete && !elderDead && !leaveAuthorized)
                leaveAuthorized = true;

            // D126：低心情失败——仅在逗留期内累计老人连续低于阈值的时长，达到阈值时长即失败。
            CheckLowMoodFailure(now);
            if (settled)
                return;

            // D83：首次自然/老年病死亡后复活 → 取消安葬、老人重新计入，后续再死亡按失败处理。
            if (elderDeathCounted && elder != null && !elder.Dead && !elder.Destroyed && !leftSafely.Contains(elder))
                HandleElderResurrected();

            Map? map = mapParent?.Map;
            if (map == null)
            {
                Fail("任务所在地图已不存在");
                return;
            }

            UpdateBurialState(now, map);

            burialGateBlocked = false;
            if (burialPending)
            {
                // D114：送葬轻量门控——非休眠敌人阻断时释放 Lord 暂缓送葬，敌人清空后自动恢复；
                // 离图门控与路径绕行归独立 mod SafeQuestExit（D113）。
                burialGateBlocked = LTRetirementUtility.ScanBurialGate(map).blocked;
                if (burialGateBlocked)
                {
                    if (!burialGateWasBlocked)
                    {
                        burialGateWasBlocked = true;
                        LTLogger.Debug(LTLogModule.Retirement,
                            "送葬门控阻断：地图存在非休眠敌人，暂缓安葬（敌人清空后每 250 tick 自动重试）。");
                        SendBurialBlockedMessage();
                    }
                    ReleaseLord();
                    return;
                }
                if (burialGateWasBlocked)
                {
                    burialGateWasBlocked = false;
                    LTLogger.Debug(LTLogModule.Retirement, "送葬门控解除：恢复安葬流程。");
                }
                SetLordPhase(LTRetirementLordPhase.Burial);
                if (!burialDutyLogged && FindRetirementLord() != null)
                {
                    burialDutyLogged = true;
                    LTLogger.Debug(LTLogModule.Retirement, "子女已进入送葬 Lord，开始尝试安葬行为。");
                }
                return;
            }

            if (leaveAuthorized)
            {
                // D113：离图走原版 LeaveQuestPartUtility + LordJob_ExitMapBest，不再由本 mod 门控或改写路径。
                DispatchMembersLeave(map);
                CheckCompletion();
                return;
            }

            // 逗留期：不保留任务 Lord，成员作为临时殖民者由普通殖民者 AI 自主生活。
            ReleaseLord();
        }
    }
}
