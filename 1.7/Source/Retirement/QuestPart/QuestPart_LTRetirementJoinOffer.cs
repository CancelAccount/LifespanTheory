using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 子女加入请求隐藏任务 part（D121–D123 / D125）：
    /// - 持有待决定子女列表并通过 QuestPartReserves 让 WorldPawnGC 在窗口期内保留世界 pawn；
    /// - 接受时取出世界 pawn、清理任务身份、转入玩家派系并按原版 EdgeWalkIn 入场，发放按奖励比例带入的财产；
    /// - 拒绝 / 子女死亡 / 窗口到期则移除保留与对应 Letter；全部处理完后结束隐藏任务释放保留。
    /// 隐藏任务不进入任务面板，玩家交互只通过 ChoiceLetter_LTRetirementJoinOffer 完成；
    /// 由 LTRetirementComponent 每 TickLongInterval（2000 tick）调用 Poll 检查窗口超时与失效引用。
    /// 窗口为 24 小时（60000 tick，对齐原版流浪者加入），到期不可推迟，拒绝移除 Letter。
    /// </summary>
    public class QuestPart_LTRetirementJoinOffer : QuestPart
    {
        /// <summary>待玩家决定是否接纳的子女（世界 pawn）。</summary>
        public List<Pawn> pending = new List<Pawn>();

        /// <summary>请求窗口到期 tick（TicksGame），到期视为全部拒绝。</summary>
        public int deadlineTick;

        /// <summary>请求窗口时长（tick），发送 Letter 时用于 StartTimeout。</summary>
        public int windowTicks;

        /// <summary>D130：请求信是否已发出；等待与延迟奖励同时触发期间为 false，此时不计算 24 小时决定窗口。</summary>
        public bool offerSent;

        /// <summary>接受加入时额外带入的财产市场价值基准（D122：奖励基准 × 比例）。</summary>
        public float propertyValue;

        /// <summary>殖民地 / 据点名称（D127 起），用于加入请求与加入成功 Letter 文案中的 {1}。</summary>
        public string colonyName = string.Empty;

        /// <summary>D123：隐藏任务 Ongoing 期间保留待处理子女，防止被 WorldPawnGC 回收。</summary>
        public override bool QuestPartReserves(Pawn p)
        {
            return p != null && pending != null && pending.Contains(p);
        }

        // ================= 请求 Letter =================

        /// <summary>
        /// 为全部待处理子女发送加入请求 ChoiceLetter（须在隐藏任务已接受为 Ongoing 后调用）：
        /// 提供查看角色面板 / 接受 / 拒绝 / 推迟，24 小时超时与隐藏任务窗口一致（D128）。
        /// D130：由延迟奖励 part 在空投触发的同一 tick 调用，deadlineTick 从发信时刻起算；重复调用无副作用。
        /// </summary>
        public void SendOfferLetters()
        {
            if (quest == null || offerSent)
                return;
            if (pending == null || pending.Count == 0)
            {
                TryFinishWhenEmpty();
                return;
            }

            LetterDef? letterDef = DefDatabase<LetterDef>.GetNamedSilentFail(LTConstants.RetirementJoinOfferLetterDefName);
            if (letterDef == null)
            {
                LTLogger.Warn(LTLogModule.Retirement,
                    "缺少子女加入请求 LetterDef：" + LTConstants.RetirementJoinOfferLetterDefName);
                return;
            }

            int sent = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                Pawn pawn = pending[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;

                string label = LTConstants.RetirementLetterJoinOfferLabelKey.Translate(pawn.LabelShort);
                string text = LTConstants.RetirementLetterJoinOfferTextKey.Translate(pawn.LabelShort, colonyName);
                ChoiceLetter_LTRetirementJoinOffer letter = (ChoiceLetter_LTRetirementJoinOffer)LetterMaker.MakeLetter(
                    label, text, letterDef, relatedFaction: null, quest: quest);
                letter.pawn = pawn;
                letter.title = label;
                letter.lookTargets = new LookTargets(pawn);
                letter.StartTimeout(windowTicks);
                Find.LetterStack.ReceiveLetter(letter);
                sent++;
            }

            if (sent <= 0)
            {
                TryFinishWhenEmpty();
                return;
            }

            offerSent = true;
            deadlineTick = Find.TickManager.TicksGame + Math.Max(0, windowTicks);
            LTLogger.Msg(LTLogModule.Retirement,
                $"子女加入请求信已发出：{sent} 名（决定窗口 {LTConstants.RetirementJoinOfferWindowHours} 小时）。");
        }

        // ================= 玩家决定 =================

        /// <summary>
        /// 玩家接受：移出待处理列表并移除 Letter，从世界 pawn 取出后转入玩家派系，
        /// 以原版 EdgeWalkIn 入场，生成按比例带入的财产并发送加入成功 Letter。
        /// </summary>
        public void AcceptOffer(Pawn? pawn, Map? map, ChoiceLetter_LTRetirementJoinOffer? letter)
        {
            if (pawn == null || map == null || pending == null || !pending.Contains(pawn))
            {
                RemoveLetter(letter);
                return;
            }

            pending.Remove(pawn);
            if (letter == null)
                letter = FindOfferLetter(pawn);
            RemoveLetter(letter);

            if (pawn.Dead || pawn.Destroyed)
            {
                LTLogger.Warn(LTLogModule.Retirement, "子女加入请求被接受时目标已失效，已忽略。");
                TryFinishWhenEmpty();
                return;
            }

            // D122 / D123：从世界 pawn 取出并清理任务身份，转入玩家派系成为受保护的真实殖民者。
            bool arrived = false;
            try
            {
                if (pawn.IsWorldPawn())
                    Find.WorldPawns.RemovePawn(pawn);
                if (pawn.guest != null)
                    pawn.guest.SetGuestStatus(null);
                if (pawn.Faction != Faction.OfPlayer)
                    RecruitUtility.Recruit(pawn, Faction.OfPlayer);

                arrived = LTRetirementUtility.TryArriveJoinedChild(pawn, map);
                if (arrived)
                    GiveJoinProperty(pawn);
            }
            catch (Exception ex)
            {
                LTLogger.Error(LTLogModule.Retirement, "子女加入转换异常：" + ex);
                // 极端异常：把既未入场又不在世界 pawn 列表中的子女退回世界 pawn，避免彻底丢失。
                if (!pawn.Spawned && !pawn.IsWorldPawn() && !pawn.Destroyed)
                    Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Decide);
            }

            if (!arrived)
            {
                LTLogger.Warn(LTLogModule.Retirement,
                    $"子女 {pawn.LabelShort} 接受加入但入场失败：无可用落点，已退回世界 pawn，跳过加入成功信。");
                Messages.Message(
                    LTConstants.RetirementJoinArrivalFailedMessageKey.Translate(pawn.LabelShort, string.Empty, colonyName),
                    MessageTypeDefOf.NegativeEvent,
                    false);
                TryFinishWhenEmpty();
                return;
            }

            string label = LTConstants.RetirementLetterJoinAcceptedLabelKey.Translate(pawn.LabelShort);
            string text = LTConstants.RetirementLetterJoinAcceptedTextKey.Translate(pawn.LabelShort, colonyName);
            // 加入成功信使用原版 StandardLetter（PositiveEvent）：携带 LookTargets(pawn)，信件窗口自动提供「跳转到位置」。
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent, new LookTargets(pawn), null, quest);
            LTLogger.Msg(LTLogModule.Retirement,
                $"子女 {pawn.LabelShort} 接受加入请求：入场={arrived}，额外财产基准={propertyValue:0.#}。");
            TryFinishWhenEmpty();
        }

        /// <summary>
        /// 玩家拒绝：移出待处理列表并移除 Letter；该世界 pawn 失去保留后交由 GC 正常回收。
        /// D128：拒绝不施加原版流浪者加入的 GiveDiedOrDownedThoughts(DeniedJoining) 心情惩罚。
        /// </summary>
        public void RejectOffer(Pawn? pawn, ChoiceLetter_LTRetirementJoinOffer? letter)
        {
            if (pending != null && pawn != null)
                pending.Remove(pawn);
            if (letter == null && pawn != null)
                letter = FindOfferLetter(pawn);
            RemoveLetter(letter);
            if (pawn != null)
                LTLogger.Msg(LTLogModule.Retirement, $"子女 {pawn.LabelShort} 的加入请求被拒绝。");
            TryFinishWhenEmpty();
        }

        /// <summary>子体被游戏丢弃时从待处理列表移除，避免持有失效引用。</summary>
        public override void Notify_PawnDiscarded(Pawn pawn)
        {
            base.Notify_PawnDiscarded(pawn);
            if (pending == null || pawn == null || !pending.Remove(pawn))
                return;
            RemoveLetter(FindOfferLetter(pawn));
            TryFinishWhenEmpty();
        }

        // ================= 轮询与清理 =================

        /// <summary>
        /// 由组件每 TickLongInterval（2000 tick）轮询：先清理已死亡 / 销毁的待处理子女及其 Letter；
        /// 窗口到期（24 小时，D128）则视为全部拒绝，移除所有残留 Letter、清空待处理列表并结束隐藏任务释放保留。
        /// </summary>
        public void Poll(int now)
        {
            if (quest == null || quest.State != QuestState.Ongoing)
                return;
            if (pending == null)
                pending = new List<Pawn>();

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pawn pawn = pending[i];
                if (pawn != null && !pawn.Dead && !pawn.Destroyed)
                    continue;
                pending.RemoveAt(i);
                if (pawn != null)
                    RemoveLetter(FindOfferLetter(pawn));
            }

            // D130：未发出请求信时处于等待与延迟奖励同时触发的阶段，不检查窗口到期（deadlineTick 尚未起算）。
            if (offerSent && now >= deadlineTick)
            {
                int expired = pending.Count;
                RemoveAllOfferLetters();
                pending.Clear();
                LTLogger.Msg(LTLogModule.Retirement, $"子女加入请求窗口到期：{expired} 名未处理的请求视为拒绝。");
                quest.End(QuestEndOutcome.Unknown, false, false);
                return;
            }

            TryFinishWhenEmpty();
        }

        /// <summary>任务结束（正常清空或调试强制结束）时清理残留 Letter 与保留列表。</summary>
        public override void Cleanup()
        {
            base.Cleanup();
            RemoveAllOfferLetters();
            if (pending != null)
                pending.Clear();
        }

        // ================= 内部辅助 =================

        /// <summary>待处理列表为空且隐藏任务仍进行中时结束隐藏任务（Unknown，隐藏任务不发信）。</summary>
        private void TryFinishWhenEmpty()
        {
            if (quest == null || quest.State != QuestState.Ongoing)
                return;
            if (pending != null && pending.Count > 0)
                return;
            quest.End(QuestEndOutcome.Unknown, false, false);
        }

        /// <summary>按子女与所属任务查找仍在信栈中的请求 Letter。</summary>
        private ChoiceLetter_LTRetirementJoinOffer? FindOfferLetter(Pawn pawn)
        {
            if (pawn == null)
                return null;
            List<Letter> letters = Find.LetterStack.LettersListForReading;
            for (int i = 0; i < letters.Count; i++)
            {
                if (letters[i] is ChoiceLetter_LTRetirementJoinOffer offer
                    && offer.quest == quest
                    && offer.pawn == pawn)
                    return offer;
            }
            return null;
        }

        /// <summary>移除指定的请求 Letter（未在信栈中时忽略）。</summary>
        private static void RemoveLetter(ChoiceLetter_LTRetirementJoinOffer? letter)
        {
            if (letter != null && Find.LetterStack.LettersListForReading.Contains(letter))
                Find.LetterStack.RemoveLetter(letter);
        }

        /// <summary>移除属于本隐藏任务的全部请求 Letter。</summary>
        private void RemoveAllOfferLetters()
        {
            List<Letter> letters = new List<Letter>(Find.LetterStack.LettersListForReading);
            for (int i = 0; i < letters.Count; i++)
            {
                if (letters[i] is ChoiceLetter_LTRetirementJoinOffer offer && offer.quest == quest)
                    Find.LetterStack.RemoveLetter(offer);
            }
        }

        /// <summary>D122：按 propertyValue 生成 Reward_ItemsStandard 物资并放入子女物品栏（无法放入时退回地面掉落）。</summary>
        private void GiveJoinProperty(Pawn pawn)
        {
            if (propertyValue <= 0f || pawn == null)
                return;
            LTRetirementUtility.GiveItemPackToPawn(pawn, propertyValue, "子女加入额外财产");
        }

        // ================= 存档 =================

        /// <summary>持久化待处理子女、窗口与财产参数；读档后清理空 / 已销毁引用。</summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref pending, "ltRetJoinPending", LookMode.Reference);
            Scribe_Values.Look(ref deadlineTick, "ltRetJoinDeadlineTick", 0);
            Scribe_Values.Look(ref windowTicks, "ltRetJoinWindowTicks", 0);
            Scribe_Values.Look(ref offerSent, "ltRetJoinOfferSent", false);
            Scribe_Values.Look(ref propertyValue, "ltRetJoinPropertyValue", 0f);
            Scribe_Values.Look(ref colonyName, "ltRetJoinColonyName", string.Empty);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                // D130 旧存档迁移：旧版创建隐藏任务时即 deadlineTick = 创建时刻 + 窗口并立刻发过请求信；
                // 新版等待奖励联动期间 deadlineTick = 0，据此区分是否已发信。
                if (!offerSent && deadlineTick > 0)
                    offerSent = true;
                if (pending == null)
                    pending = new List<Pawn>();
                pending.RemoveAll(p => p == null || p.Destroyed);
            }
        }
    }
}
