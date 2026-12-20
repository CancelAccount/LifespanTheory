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
    /// 养老任务核心 QuestPart：成员状态、住满计时、完成/失败、心情采样与好感结算、门控与送葬协调。
    /// D107：老人与子女到达后是玩家派系的临时殖民者（Quest Lodger）；逗留期不归任务 Lord 控制，
    /// 仅送葬 / 离图阶段创建任务 Lord。由 LTRetirementComponent 每 250 tick 调用 Poll；信号与死亡回调用于即时结算。
    /// </summary>
    public class LTRetirementQuestPart : QuestPart, ILTNaturalDeathAllowed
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

        public int gateBlockedSinceTick = -1;
        public bool gateWaitNotified;
        public bool digMessageSent;
        public bool cooldownRecorded;
        public bool rewardSettled;

        public float moodSum;
        public int moodCount;

        // ===== 非持久化瞬态 =====
        private HediffDef? pendingDeathCulpritDef;
        private int pendingDeathCulpritTick = -1;
        private int lastPollTick = -1;
        private bool lastGateBlocked;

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
            Scribe_Values.Look(ref gateBlockedSinceTick, "ltRetGateBlockedSinceTick", -1);
            Scribe_Values.Look(ref gateWaitNotified, "ltRetGateWaitNotified", false);
            Scribe_Values.Look(ref digMessageSent, "ltRetDigMessageSent", false);
            Scribe_Values.Look(ref cooldownRecorded, "ltRetCooldownRecorded", false);
            Scribe_Values.Look(ref rewardSettled, "ltRetRewardSettled", false);
            Scribe_Values.Look(ref moodSum, "ltRetMoodSum", 0f);
            Scribe_Values.Look(ref moodCount, "ltRetMoodCount", 0);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (children == null)
                    children = new List<Pawn>();
                if (leftSafely == null)
                    leftSafely = new HashSet<Pawn>();
                if (recruited == null)
                    recruited = new HashSet<Pawn>();
                children.RemoveAll(p => p == null);
                leftSafely.RemoveWhere(p => p == null);
                recruited.RemoveWhere(p => p == null);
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
            if (startTick <= 0)
                startTick = now;
            Map? map = mapParent?.Map;
            if (map != null && (!gatherPoint.IsValid || !gatherPoint.InBounds(map)))
                gatherPoint = LTRetirementUtility.FindGatherPoint(map);

            // D107：成员到达后是玩家派系的临时殖民者，逗留期不创建任务 Lord，交给普通殖民者 AI；
            // 只有送葬 / 离图阶段才由任务 Lord 接管。
            DisableElderWork(elder);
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
            lastPollTick = now;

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

            bool needGate = leaveAuthorized || burialPending;
            LTRetirementUtility.GateState gate = needGate
                ? LTRetirementUtility.ScanGate(map)
                : new LTRetirementUtility.GateState();
            lastGateBlocked = gate.blocked;

            if (needGate)
            {
                if (gate.blocked)
                {
                    if (gateBlockedSinceTick < 0)
                        gateBlockedSinceTick = now;

                    int timeoutTicks = LTConstants.RetirementGateTimeoutDays * GenDate.TicksPerDay;
                    if (now - gateBlockedSinceTick >= timeoutTicks)
                    {
                        if (burialPending)
                        {
                            LTLogger.Msg(LTLogModule.Retirement, "离开门控超时，终止安葬流程。");
                            AbortBurial("门控超时强制离开");
                        }
                        else if (!gateWaitNotified)
                        {
                            gateWaitNotified = true;
                            SendGateBlockedMessage();
                        }
                    }
                    else if (!gateWaitNotified)
                    {
                        gateWaitNotified = true;
                        SendGateBlockedMessage();
                    }
                }
                else
                {
                    gateBlockedSinceTick = -1;
                    gateWaitNotified = false;
                }
            }

            if (burialPending)
            {
                if (gate.blocked && !TimedOut(now))
                {
                    ReleaseLord();
                    return;
                }
                SetLordPhase(LTRetirementLordPhase.Burial);
                return;
            }

            if (leaveAuthorized)
            {
                if (gate.blocked && !TimedOut(now))
                {
                    ReleaseLord();
                    return;
                }

                bool anySpawned = false;
                bool anyCannotReach = false;
                List<Pawn> members = ActiveMembers();
                for (int i = 0; i < members.Count; i++)
                {
                    Pawn p = members[i];
                    if (!p.Spawned || p.Map != map)
                        continue;
                    anySpawned = true;
                    if (!p.CanReachMapEdge())
                        anyCannotReach = true;
                }

                if (anySpawned)
                {
                    if (anyCannotReach)
                    {
                        if (!digMessageSent)
                        {
                            digMessageSent = true;
                            Messages.Message(LTConstants.RetirementTrappedMessageKey.Translate(),
                                new LookTargets(elder), MessageTypeDefOf.NeutralEvent, false);
                        }
                        SetLordPhase(LTRetirementLordPhase.Dig);
                    }
                    else
                    {
                        digMessageSent = false;
                        SetLordPhase(LTRetirementLordPhase.Leave);
                    }
                }

                CheckCompletion();
                return;
            }

            // 逗留期：不保留任务 Lord，成员作为临时殖民者由普通殖民者 AI 自主生活。
            ReleaseLord();
        }

        private bool TimedOut(int now)
        {
            return gateBlockedSinceTick >= 0
                && now - gateBlockedSinceTick >= LTConstants.RetirementGateTimeoutDays * GenDate.TicksPerDay;
        }

        /// <summary>刷新成员状态，兜底信号漏接、囚禁、非任务离图等。</summary>
        private void RefreshMemberStates(int now)
        {
            List<Pawn> members = AllKnownMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (recruited.Contains(pawn) || leftSafely.Contains(pawn))
                    continue;

                if (pawn == null || pawn.Destroyed)
                {
                    Fail("任务成员已消失");
                    return;
                }

                // 老人首次自然/老年病死亡已登记，后续死亡改由复活后再次死亡路径判定。
                if (pawn == elder && elderDead)
                    continue;

                if (pawn.Dead)
                {
                    HandleMemberKilled(pawn, null, true);
                    if (settled)
                        return;
                    continue;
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

        // ================= 心情采样与结算（D73） =================

        private void SampleMood()
        {
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn p = members[i];
                if (!p.Spawned || p.needs?.mood == null)
                    continue;
                moodSum += p.needs.mood.CurLevelPercentage;
                moodCount++;
            }
        }

        private void SettleReward()
        {
            if (rewardSettled || faction == null)
                return;
            rewardSettled = true;
            if (faction.defeated || faction.Hidden)
                return;

            float avg = moodCount > 0
                ? moodSum / moodCount
                : LTConstants.RetirementRewardDefaultAverage;
            int delta = Mathf.RoundToInt(LTConstants.RetirementRewardBase + LTConstants.RetirementRewardScale * avg);
            bool affected = faction.TryAffectGoodwillWith(Faction.OfPlayer, delta);
            LTLogger.Msg(LTLogModule.Retirement,
                $"养老任务奖励结算：样本 {moodCount}，均值 {avg:0.###}，派系好感 {delta:+#;-#;0}（结束={affected}）。");
        }

        // ================= 送葬（D57 / D89 / D95） =================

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

        /// <summary>安葬 Duty 的 JobGiver 调用：按当前坟墓阶段返回建造/搬运 Job。</summary>
        public Job? TryGetBurialJob(Pawn pawn)
        {
            if (settled || !burialPending || lastGateBlocked || pawn == null || pawn.Dead || pawn.Downed)
                return null;

            Map? map = mapParent?.Map;
            if (map == null || !pawn.Spawned || pawn.Map != map)
                return null;

            Pawn? worker = null;
            List<Pawn> livingChildren = new List<Pawn>();
            for (int i = 0; i < children.Count; i++)
            {
                Pawn child = children[i];
                if (child == null || child.Dead || child.Destroyed || child.Downed
                    || recruited.Contains(child) || leftSafely.Contains(child))
                    continue;
                if (!child.Spawned || child.Map != map)
                    continue;
                livingChildren.Add(child);
                if (worker == null)
                    worker = child;
            }

            if (worker == null || pawn != worker)
                return null;

            if (elderCorpse == null && elder != null && elder.Dead)
                elderCorpse = elder.Corpse;
            if (elderCorpse == null || elderCorpse.Destroyed)
                return null;

            if (!EnsureGraveObject(map))
                return null;

            if (graveObject is Blueprint_Build blueprint && !blueprint.Destroyed)
            {
                if (!pawn.CanReach(blueprint, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                return JobMaker.MakeJob(JobDefOf.PlaceNoCostFrame, blueprint);
            }

            if (graveObject is Frame frame && !frame.Destroyed)
            {
                if (!frame.IsCompleted())
                    return null;
                if (!pawn.CanReach(frame, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                return JobMaker.MakeJob(JobDefOf.FinishFrame, frame);
            }

            if (graveObject is Building_Grave grave && !grave.Destroyed)
            {
                if (grave.HasAnyContents)
                    return null;
                if (!elderCorpse.Spawned)
                    return null;
                if (!pawn.CanReach(elderCorpse, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;
                if (!pawn.CanReach(grave, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return null;

                elderCorpse.SetForbidden(false, false);
                grave.SetForbidden(false, false);
                return JobMaker.MakeJob(JobDefOf.HaulToContainer, elderCorpse, grave);
            }

            return null;
        }

        /// <summary>确保墓地目标存在：定位到已有蓝图/框架/坟墓，或选择合法位置并放置蓝图。</summary>
        private bool EnsureGraveObject(Map map)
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

            LTRetirementUtility.GateState gate = LTRetirementUtility.ScanGate(map);
            if (!LTRetirementUtility.TryFindGraveCell(map, gate, out IntVec3 cell))
                return false;

            graveCell = cell;
            graveRot = Rot4.North;
            Blueprint_Build? blueprint = GenConstruct.PlaceBlueprintForBuild(
                ThingDefOf.Grave, graveCell, map, graveRot, Faction.OfPlayer, null, null, null, false);
            if (blueprint == null)
                return false;

            blueprint.SetForbidden(false, false);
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

        // ================= 完成 / 失败 / 中性结束 =================

        private void CheckCompletion()
        {
            if (settled)
                return;

            // 老人已寿终：全部存活子女离图（或已被招募脱离名单）即完成。
            if (elderDead)
            {
                if (ActiveMembers().Count == 0)
                    Complete();
                return;
            }

            // 老人仍存活（含复活后）：住满/获准离开后，所有仍在场成员安全离图才完成。
            if (stayComplete || leaveAuthorized)
            {
                if (ActiveMembers().Count == 0)
                    Complete();
            }
        }

        private void Complete()
        {
            if (settled)
                return;
            SettleReward();
            SendLetter(LTConstants.RetirementLetterCompletedLabelKey,
                LTConstants.RetirementLetterCompletedTextKey, LetterDefOf.PositiveEvent);
            LTLogger.Msg(LTLogModule.Retirement, "养老任务完成。");
            Finish(QuestEndOutcome.Success);
        }

        private void Fail(string reason)
        {
            if (settled)
                return;
            failed = true;
            LTLogger.Warn(LTLogModule.Retirement, "养老任务失败：" + reason);
            PrepareRemainingMembersLeave();
            SendLetter(LTConstants.RetirementLetterFailedLabelKey,
                LTConstants.RetirementLetterFailedTextKey, LetterDefOf.NegativeEvent);
            Finish(QuestEndOutcome.Fail);
        }

        private void EndNeutral()
        {
            if (settled)
                return;
            PrepareRemainingMembersLeave();
            SendLetter(LTConstants.RetirementLetterNeutralLabelKey,
                LTConstants.RetirementLetterNeutralTextKey, LetterDefOf.NeutralEvent);
            Finish(QuestEndOutcome.Unknown);
        }

        /// <summary>
        /// D98 / D107：失败、中性结束或调试强制结束时，让剩余成员从玩家临时殖民者恢复为来源派系并安全离图；
        /// 走原版 LeaveQuestPartUtility.MakePawnsLeave（恢复派系、清理囚禁携带状态、建立 ExitMapBest Lord），
        /// 随后清理 ExtraFaction 记录；questTags 由随后的 Finish 统一清理。
        /// </summary>
        private void PrepareRemainingMembersLeave()
        {
            leaveAuthorized = true;
            burialPending = false;
            Map? map = mapParent?.Map;
            if (map == null)
                return;

            ReleaseLord();

            List<Pawn> leaving = new List<Pawn>();
            List<Pawn> members = ActiveMembers();
            for (int i = 0; i < members.Count; i++)
            {
                Pawn pawn = members[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                leaving.Add(pawn);
            }
            if (leaving.Count == 0)
                return;

            if (quest != null)
                LeaveQuestPartUtility.MakePawnsLeave(leaving, false, quest, true);

            for (int i = 0; i < leaving.Count; i++)
                RemoveFromExtraFaction(leaving[i]);
        }

        private void Finish(QuestEndOutcome outcome)
        {
            if (settled)
                return;
            settled = true;

            if (!cooldownRecorded)
            {
                cooldownRecorded = true;
                if (accepted)
                    LTRetirementComponent.Instance?.NotifyEnded(startTick, Find.TickManager.TicksGame);
            }

            RemoveAllQuestTags();
            if (quest != null)
                quest.End(outcome, false, false);
        }

        private void SendLetter(string labelKey, string textKey, LetterDef letterDef)
        {
            string label = labelKey.Translate(LabelOf(elder), faction?.Name ?? string.Empty);
            string text = textKey.Translate(LabelOf(elder), faction?.Name ?? string.Empty);
            Find.LetterStack.ReceiveLetter(label, text, letterDef,
                elder != null ? new LookTargets(elder) : new LookTargets());
        }

        private void SendGateBlockedMessage()
        {
            Messages.Message(LTConstants.RetirementGateBlockedMessageKey.Translate(LabelOf(elder)),
                new LookTargets(elder), MessageTypeDefOf.NegativeEvent, false);
        }

        private static string LabelOf(Pawn? pawn)
        {
            return pawn != null ? pawn.LabelShort : "?";
        }

        // ================= 调试辅助 =================

        /// <summary>调试：把已住时间推到上限，触发待离开流程。</summary>
        public void DebugForceStayComplete()
        {
            if (settled || !arrived)
                return;
            int now = Find.TickManager.TicksGame;
            stayComplete = true;
            arrivedTick = now - stayTicks;
            if (!elderDead)
                leaveAuthorized = true;
            gateBlockedSinceTick = -1;
            gateWaitNotified = false;
            LTLogger.Msg(LTLogModule.Retirement, "调试：强制住满，进入待离开。");
        }

        /// <summary>调试：强制结束当前任务（不结算奖励），用于重新强制发放。</summary>
        public void DebugForceEndPrevious()
        {
            if (settled)
                return;
            LTLogger.Msg(LTLogModule.Retirement, "调试：结束上一个养老任务。");
            PrepareRemainingMembersLeave();
            Finish(QuestEndOutcome.Unknown);
        }

        /// <summary>调试：构造状态摘要。</summary>
        public string DebugStatusString()
        {
            int now = Find.TickManager.TicksGame;
            float days = arrived ? (now - arrivedTick) / (float)GenDate.TicksPerDay : 0f;
            float totalDays = stayTicks / (float)GenDate.TicksPerDay;
            string next = "无";
            LTRetirementComponent? comp = LTRetirementComponent.Instance;
            if (comp != null)
                next = comp.DebugCooldownText(now);
            string elderLabel = elder != null ? LabelOf(elder) : (elderName.NullOrEmpty() ? "待生成" : elderName);
            return $"任务状态={quest?.State} 已到达={arrived} 老人={elderLabel} 子女={children.Count} "
                + $"已住/总天数={days:0.##}/{totalDays:0.##} 待离开={leaveAuthorized} 住满={stayComplete} "
                + $"老人已死={elderDead} 首次寿终已用={elderDeathCounted} 安葬中={burialPending} "
                + $"已离图={leftSafely.Count} 已招募={recruited.Count} 失败={failed} 冷却={next}";
        }
    }
}
