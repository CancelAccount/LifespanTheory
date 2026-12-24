using System.Collections.Generic;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终公共层（D26 / D47–D55）：判定对象、概率曲线、任务放行、睡眠 / 征召状态与死亡执行。
    /// 轮询与挂起状态在 <see cref="LTNaturalDeathComponent"/>，心情替换在 Patch_NaturalDeathThoughts。
    /// </summary>
    public static class LTNaturalDeath
    {
        /// <summary>本机制是否启用（D47：独立开关，不跟随折算总开关）。</summary>
        public static bool Enabled => LTMod.Settings != null && LTMod.Settings.naturalDeathEnabled;

        /// <summary>
        /// 判定对象（D26）：Humanlike 的殖民者 / 囚犯 / 奴隶且非 Quest Lodger；养老客人由任务侧标记放行（D49）。
        /// 同时要求受支持、已达成年锚、生物年龄仍在增长（不老豁免）。
        /// </summary>
        public static bool IsEligible(Pawn? pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.ageTracker == null)
                return false;

            // 2026-12-20 拍板：善终只处理人形（与 05 养老任务口径统一）。
            if (!pawn.RaceProps.Humanlike)
                return false;

            bool allowed = pawn.IsQuestLodger()
                ? IsQuestGuestAllowed(pawn)
                : pawn.IsColonist || pawn.IsPrisonerOfColony || pawn.IsSlaveOfColony;
            if (!allowed)
                return false;

            if (!LTAgeScaleUtility.IsSupported(pawn))
                return false;
            if (pawn.ageTracker.AgeBiologicalYearsFloat < LTAgeScaleUtility.AdultAnchor(pawn))
                return false;

            // 覆盖不老基因以及其它把生物年龄增长因子压到 0 的来源（与 03 同一口径）。
            if (pawn.ageTracker.BiologicalTicksPerTick <= 0f)
                return false;

            return true;
        }

        /// <summary>
        /// 任务放行（D49）：遍历活跃任务（跳过历史任务）的 QuestPart，找到实现标记接口且允许该 pawn 的 part。
        /// </summary>
        public static bool IsQuestGuestAllowed(Pawn pawn)
        {
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest quest = quests[i];
                if (quest.State != QuestState.Ongoing)
                    continue;

                List<QuestPart> parts = quest.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    QuestPart part = parts[j];

                    // 可激活的 part 必须处于启用状态；其余契约（只放行老人、首次死亡后失效等）
                    // 由 ILTNaturalDeathAllowed 的实现方自行保证。
                    if (part is QuestPartActivable activable && activable.State != QuestPartState.Enabled)
                        continue;

                    if (part is ILTNaturalDeathAllowed marker && marker.AllowsNaturalDeath(pawn))
                        return true;
                }
            }
            return false;
        }

        /// <summary>善终概率（D26）：比例 0.9 → 1.2 线性递增，两端钳制。</summary>
        public static float Chance(Pawn pawn)
        {
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            if (lifespan <= 0f)
                return 0f;

            float x = pawn.ageTracker.AgeBiologicalYearsFloat / lifespan;
            float p = (x - LTConstants.NaturalDeathStartRatio)
                / (LTConstants.NaturalDeathFullRatio - LTConstants.NaturalDeathStartRatio);
            return p < 0f ? 0f : (p > 1f ? 1f : p);
        }

        /// <summary>是否被征召（D67）：无睡眠种族没有「入睡」这个天然门控，需显式排除征召。</summary>
        public static bool IsDrafted(Pawn pawn) => pawn.drafter?.Drafted == true;

        /// <summary>该 pawn 是否有睡眠需求；无需求者按 D54 不要求睡眠 / 休息。</summary>
        public static bool NeedsSleep(Pawn pawn) => pawn.needs?.rest != null;

        /// <summary>该 pawn 是否因善终而死：身上带善终死因 Hediff（Kill 流程中 GetThoughts 早于 SetDead，hediff 仍在）。</summary>
        public static bool IsNaturalDeathVictim(Pawn? pawn)
        {
            if (pawn?.health == null)
                return false;

            HediffDef? def = DefDatabase<HediffDef>.GetNamedSilentFail(LTConstants.NaturalDeathHediffDefName);
            if (def == null)
                return false;

            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i].def == def)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 执行善终：挂上死因 Hediff 后以它为 exactCulprit 调用 Pawn.Kill（与原版 lethal hediff 的死法一致），
        /// 再投递独立 Letter。
        /// </summary>
        public static void KillNow(Pawn pawn)
        {
            HediffDef? def = DefDatabase<HediffDef>.GetNamedSilentFail(LTConstants.NaturalDeathHediffDefName);
            if (def == null)
            {
                LTLogger.Error(LTLogModule.NaturalDeath,
                    "缺少 HediffDef " + LTConstants.NaturalDeathHediffDefName + "，善终无法执行。");
                return;
            }

            float age = pawn.ageTracker.AgeBiologicalYearsFloat;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            string label = pawn.LabelShort;

            pawn.health.AddHediff(def);

            Hediff? culprit = null;
            List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i].def == def)
                {
                    culprit = hediffs[i];
                    break;
                }
            }

            if (culprit == null)
            {
                LTLogger.Error(LTLogModule.NaturalDeath, "死因 Hediff 挂载失败，善终中止：" + label);
                return;
            }

            pawn.Kill(null, culprit);

            // 其它模组可能拦截 Pawn.Kill 使其未真正死亡：此时不投递善终 Letter，
            // 并回滚死因 Hediff，避免存活 pawn 身上残留死因、导致后续死亡被误判为善终。
            if (!pawn.Dead)
            {
                LTLogger.Warn(LTLogModule.NaturalDeath,
                    "善终 Kill 未生效（可能被其它模组拦截），已回滚死因 Hediff 并中止：" + label);
                if (pawn.health != null && pawn.health.hediffSet.hediffs.Contains(culprit))
                    pawn.health.RemoveHediff(culprit);
                return;
            }

            SendLetter(pawn);

            LTLogger.Debug(LTLogModule.NaturalDeath,
                "善终触发：" + label + "（" + pawn.def.defName + "），年龄 " + age.ToString("0.##")
                + " / 有效寿命 " + lifespan.ToString("0.##"));
        }

        /// <summary>
        /// 任务客人善终时由任务侧调用（D117）：投递与 04 同款的中性善终 Letter；
        /// 04 自动善终路径仍对 Quest Lodger 跳过，避免重复。
        /// </summary>
        public static void SendLetterForQuestGuest(Pawn pawn)
        {
            if (pawn == null)
                return;
            // 任务客人死亡瞬间 QuestPart_ExtraFaction.Notify_PawnKilled 已先把派系恢复为来源派系，
            // PawnUtility.ShouldSendNotificationAbout 会因不再是玩家派系而返回 false；
            // 调用方已确认是进行中养老任务的老人善终，这里跳过该通知门控直接投递。
            SendLetterInternal(pawn, skipNotificationCheck: true);
        }

        /// <summary>独立 Letter（D26）：中性提示。任务客人由任务侧投递专属 Letter，此处不重复发。</summary>
        private static void SendLetter(Pawn pawn)
        {
            if (pawn.IsQuestLodger())
                return;
            SendLetterInternal(pawn);
        }

        private static void SendLetterInternal(Pawn pawn, bool skipNotificationCheck = false)
        {
            if (!skipNotificationCheck && !PawnUtility.ShouldSendNotificationAbout(pawn))
                return;

            LetterDef? letterDef = DefDatabase<LetterDef>.GetNamedSilentFail(LTConstants.NaturalDeathLetterDefName);
            if (letterDef == null)
                return;

            Find.LetterStack.ReceiveLetter(
                BuildLetterText("LT.Letter.NaturalDeath.Label", pawn),
                BuildLetterText("LT.Letter.NaturalDeath.Text", pawn),
                letterDef,
                new LookTargets(pawn));
        }

        /// <summary>
        /// 组装信封文案：先取原文，把自定义大写占位符（{OTHERPAWN_PRONOUN} 等）替换成死者代词，
        /// 再交给原版格式化——{0} 为死者短名（位置参数），{OTHERPAWN} 为死者本身。
        /// 原版解析器的代词后缀是小写（{OTHERPAWN_pronoun}），大写写法靠这层预替换兼容。
        /// </summary>
        private static TaggedString BuildLetterText(string key, Pawn pawn)
        {
            string raw = key.Translate().RawText;
            return raw
                .Replace("{OTHERPAWN_PRONOUN}", pawn.gender.GetPronoun())
                .Replace("{OTHERPAWN_OBJECTIVE}", pawn.gender.GetObjective())
                .Replace("{OTHERPAWN_POSSESSIVE}", pawn.gender.GetPossessive())
                .Formatted(pawn.LabelShort, pawn.Named("OTHERPAWN"));
        }
    }
}
