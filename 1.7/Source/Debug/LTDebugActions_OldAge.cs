using System;
using System.Collections.Generic;
using LudeonTK;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 开发者调试动作（边缘寿命论分类）：测试 M23 三种老年病的授予、风湿三阶段、自然进展、护理减半与护理到期、
    /// 回忆磨损部位 / 悲伤徘徊，以及状态只读展示。均需要点击地图上的 pawn。
    /// </summary>
    public static class LTDebugActions_OldAge
    {
        /// <summary>类别排序值：沿用「边缘寿命论」调试分类。</summary>
        private const int CategoryOrder = 550;

        /// <summary>风湿调试 severity：分别落在 僵硬（<0.5）/ 酸痛（0.5–0.8）/ 痼疾（≥0.8）三档。</summary>
        private const float RheumatismDebugStiffnessSeverity = 0.25f;
        private const float RheumatismDebugAchesSeverity = 0.6f;
        private const float RheumatismDebugInfirmitySeverity = 0.95f;

        /// <summary>模拟自然时间推进的步长（severity/天）；与 XML 的 +0.02/天仅作调试放大。</summary>
        private const float RheumatismDebugStep = 0.25f;

        [DebugActionYielder]
        public static List<DebugActionNode> DebugActions()
        {
            string category = "LT.Debug.Category".Translate().Resolve();
            if (!DebugActionCategories.categoryOrders.ContainsKey(category))
                DebugActionCategories.categoryOrders[category] = CategoryOrder;

            return new List<DebugActionNode>
            {
                MakeNode(category, "LT.Debug.OldAge.AddRheumatismStiffness", "Old age: give rheumatism (stiffness)",
                    pawn => SetRheumatismSeverity(pawn, RheumatismDebugStiffnessSeverity)),
                MakeNode(category, "LT.Debug.OldAge.AddRheumatismAches", "Old age: give rheumatism (aches)",
                    pawn => SetRheumatismSeverity(pawn, RheumatismDebugAchesSeverity)),
                MakeNode(category, "LT.Debug.OldAge.AddRheumatismInfirmity", "Old age: give rheumatism (infirmity)",
                    pawn => SetRheumatismSeverity(pawn, RheumatismDebugInfirmitySeverity)),
                MakeNode(category, "LT.Debug.OldAge.AdvanceRheumatism", "Old age: rheumatism severity +0.25", AdvanceRheumatism),
                MakeNode(category, "LT.Debug.OldAge.ApplyFullCare", "Old age: simulate full-quality tending (7 days)", ApplyFullCare),
                MakeNode(category, "LT.Debug.OldAge.ExpireCare", "Old age: simulate tending expiry", ExpireCare),
                MakeNode(category, "LT.Debug.OldAge.RemoveRheumatism", "Old age: remove rheumatism", RemoveRheumatism),
                MakeNode(category, "LT.Debug.OldAge.AddAgeSpots", "Old age: give age spots", AddAgeSpots),
                MakeNode(category, "LT.Debug.OldAge.RemoveAgeSpots", "Old age: remove age spots", RemoveAgeSpots),
                MakeNode(category, "LT.Debug.OldAge.AddMemoryWear", "Old age: give memory wear", AddMemoryWear),
                MakeNode(category, "LT.Debug.OldAge.RemoveMemoryWear", "Old age: remove memory wear", RemoveMemoryWear),
                MakeNode(category, "LT.Debug.OldAge.TriggerWanderSad", "Old age: trigger sad wander", TriggerWanderSad),
                MakeNode(category, "LT.Debug.OldAge.ShowStatus", "Old age: show disease status", ShowStatus)
            };
        }

        /// <summary>构造一个需要点击地图 pawn 的动作节点，label 走翻译键（与 Romance / NaturalDeath 调试同范式）。</summary>
        private static DebugActionNode MakeNode(
            string category, string labelKey, string fallbackLabel, Action<Pawn> action)
        {
            return new DebugActionNode(fallbackLabel, DebugActionType.ToolMapForPawns, null, action)
            {
                category = category,
                displayPriority = 0,
                labelGetter = () => labelKey.Translate().Resolve()
            };
        }

        #region 风湿

        /// <summary>授予或更新风湿 severity；已有风湿时保留其护理状态，方便测试跨阶段时 CurStage 的减半同步。</summary>
        private static void SetRheumatismSeverity(Pawn? pawn, float severity)
        {
            HediffDef? def = GetDef(LTConstants.RheumatismHediffDefName, pawn);
            if (def == null || pawn == null || pawn.Dead)
                return;

            Hediff? rheumatism = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (rheumatism == null)
                rheumatism = pawn.health.AddHediff(def, null, null, null);
            if (rheumatism == null)
                return;

            rheumatism.Severity = severity;
            pawn.health.Notify_HediffChanged(rheumatism);
            Messages.Message("LT.Debug.OldAge.RheumatismSet".Translate(rheumatism.Severity.ToString("0.00")),
                pawn, MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>模拟自然时间推进：severity 直接 +0.25，触发跨阶段与 CurStage 重建。</summary>
        private static void AdvanceRheumatism(Pawn? pawn)
        {
            Hediff? rheumatism = FindRheumatism(pawn);
            if (rheumatism == null || pawn == null)
                return;

            float before = rheumatism.Severity;
            rheumatism.Severity = before + RheumatismDebugStep;
            pawn.health.Notify_HediffChanged(rheumatism);
            Messages.Message(
                "LT.Debug.OldAge.RheumatismAdvanced".Translate(before.ToString("0.00"), rheumatism.Severity.ToString("0.00")),
                pawn,
                MessageTypeDefOf.NeutralEvent,
                false);
        }

        /// <summary>模拟满质量 Tending：设置 168 小时护理与满质量，触发 CurStage 减半与 severity 净下降。</summary>
        private static void ApplyFullCare(Pawn? pawn)
        {
            Hediff? rheumatism = FindRheumatism(pawn);
            if (rheumatism == null || pawn == null)
                return;
            HediffComp_TendDuration? tend = rheumatism.TryGetComp<HediffComp_TendDuration>();
            if (tend == null)
            {
                Messages.Message("LT.Debug.OldAge.TendUnavailable".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            tend.tendQuality = 1f;
            tend.tendTicksLeft = tend.TProps.TendTicksFull;
            pawn.health.Notify_HediffChanged(rheumatism);
            Messages.Message("LT.Debug.OldAge.CareApplied".Translate(tend.tendTicksLeft),
                pawn, MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>模拟护理到期：把 tendTicksLeft 置 0，CurStage 应恢复原阶段惩罚且 severity 恢复自然上升。</summary>
        private static void ExpireCare(Pawn? pawn)
        {
            Hediff? rheumatism = FindRheumatism(pawn);
            if (rheumatism == null || pawn == null)
                return;
            HediffComp_TendDuration? tend = rheumatism.TryGetComp<HediffComp_TendDuration>();
            if (tend == null)
            {
                Messages.Message("LT.Debug.OldAge.TendUnavailable".Translate(), pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }

            tend.tendTicksLeft = 0;
            tend.tendQuality = 0f;
            pawn.health.Notify_HediffChanged(rheumatism);
            Messages.Message("LT.Debug.OldAge.CareExpired".Translate(), pawn, MessageTypeDefOf.NeutralEvent, false);
        }

        /// <summary>移除风湿 Hediff。</summary>
        private static void RemoveRheumatism(Pawn? pawn)
        {
            Hediff? rheumatism = FindRheumatism(pawn);
            if (rheumatism == null || pawn == null)
                return;

            pawn.health.RemoveHediff(rheumatism);
        }

        private static Hediff? FindRheumatism(Pawn? pawn)
        {
            HediffDef? def = GetDef(LTConstants.RheumatismHediffDefName, pawn, showMissingMessage: true);
            if (def == null || pawn == null || pawn.Dead)
                return null;

            Hediff? rheumatism = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (rheumatism == null)
            {
                Messages.Message("LT.Debug.OldAge.RheumatismMissing".Translate(),
                    pawn, MessageTypeDefOf.RejectInput, false);
            }
            return rheumatism;
        }

        #endregion

        #region 老年斑与回忆磨损

        /// <summary>直接授予老年斑（单 stage，固定魅力 -1）。</summary>
        private static void AddAgeSpots(Pawn? pawn)
        {
            HediffDef? def = GetDef(LTConstants.AgeSpotsHediffDefName, pawn);
            if (def == null || pawn == null || pawn.Dead)
                return;

            if (pawn.health.hediffSet.GetFirstHediffOfDef(def, false) != null)
                return;
            pawn.health.AddHediff(def, null, null, null);
        }

        /// <summary>移除老年斑。</summary>
        private static void RemoveAgeSpots(Pawn? pawn)
        {
            HediffDef? def = GetDef(LTConstants.AgeSpotsHediffDefName, pawn);
            if (def == null || pawn == null || pawn.Dead)
                return;

            Hediff? spots = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (spots != null)
                pawn.health.RemoveHediff(spots);
        }

        /// <summary>直接授予回忆磨损（挂大脑部位；无 Brain 的异形显示提示）。</summary>
        private static void AddMemoryWear(Pawn? pawn)
        {
            HediffDef? def = GetDef(LTConstants.MemoryWearHediffDefName, pawn);
            if (def == null || pawn == null || pawn.Dead)
                return;

            if (pawn.health.hediffSet.GetFirstHediffOfDef(def, false) != null)
                return;

            BodyPartRecord brain = pawn.health.hediffSet.GetBrain();
            if (brain == null)
            {
                Messages.Message("LT.Debug.OldAge.NoBrain".Translate(),
                    pawn, MessageTypeDefOf.RejectInput, false);
                return;
            }
            pawn.health.AddHediff(def, brain, null, null);
        }

        /// <summary>移除回忆磨损。</summary>
        private static void RemoveMemoryWear(Pawn? pawn)
        {
            HediffDef? def = GetDef(LTConstants.MemoryWearHediffDefName, pawn);
            if (def == null || pawn == null || pawn.Dead)
                return;

            Hediff? wear = pawn.health.hediffSet.GetFirstHediffOfDef(def, false);
            if (wear != null)
                pawn.health.RemoveHediff(wear);
        }

        /// <summary>
        /// 立即触发一次原版 Wander_Sad，便于验证回忆磨损的间歇悲伤徘徊效果；
        /// reason 沿用原版 Hediff 触发路径的 "MentalStateReason_Hediff"（以当前回忆磨损 Hediff 标签填充）。
        /// </summary>
        private static void TriggerWanderSad(Pawn? pawn)
        {
            if (pawn == null || pawn.Dead || pawn.mindState?.mentalStateHandler == null)
                return;

            string? reason = null;
            HediffDef? wearDef = GetDef(LTConstants.MemoryWearHediffDefName, pawn, false);
            if (wearDef != null)
            {
                Hediff? wear = pawn.health.hediffSet.GetFirstHediffOfDef(wearDef, false);
                reason = "MentalStateReason_Hediff".Translate(wear?.Label ?? wearDef.label).Resolve();
            }

            if (!MentalStateDefOf.Wander_Sad.Worker.StateCanOccur(pawn)
                || !pawn.mindState.mentalStateHandler.TryStartMentalState(
                    MentalStateDefOf.Wander_Sad, reason, true))
            {
                Messages.Message("LT.Debug.OldAge.WanderBlocked".Translate(),
                    pawn, MessageTypeDefOf.RejectInput, false);
            }
        }

        #endregion

        #region 状态展示

        /// <summary>只读展示年龄 / 有效寿命、风湿当前 severity、阶段、护理状态、老年斑与回忆磨损。</summary>
        private static void ShowStatus(Pawn? pawn)
        {
            if (pawn == null)
                return;

            float age = pawn.ageTracker?.AgeBiologicalYearsFloat ?? 0f;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            float ratio = lifespan > 0f ? age / lifespan : 0f;

            string none = "LT.Debug.OldAge.StatusNone".Translate();
            string present = "LT.Debug.OldAge.StatusPresent".Translate();

            HediffDef? rheumatismDef = GetDef(LTConstants.RheumatismHediffDefName, pawn, showMissingMessage: true);
            Hediff? rheumatism = rheumatismDef != null
                ? pawn.health.hediffSet.GetFirstHediffOfDef(rheumatismDef, false)
                : null;
            string rheumatismText = none;
            if (rheumatism != null)
            {
                HediffComp_TendDuration? tend = rheumatism.TryGetComp<HediffComp_TendDuration>();
                string stage = rheumatism.CurStage?.label ?? "-";
                rheumatismText = tend != null && tend.IsTended
                    ? "LT.Debug.OldAge.StatusRheumatismTended".Translate(
                        rheumatism.Severity.ToString("0.00"), stage, tend.tendTicksLeft)
                    : "LT.Debug.OldAge.StatusRheumatismUntended".Translate(
                        rheumatism.Severity.ToString("0.00"), stage);
            }

            HediffDef? spotsDef = GetDef(LTConstants.AgeSpotsHediffDefName, pawn, showMissingMessage: false);
            string spotsText = spotsDef != null
                && pawn.health.hediffSet.GetFirstHediffOfDef(spotsDef, false) != null
                    ? present
                    : none;

            HediffDef? wearDef = GetDef(LTConstants.MemoryWearHediffDefName, pawn, showMissingMessage: false);
            string wearText = wearDef != null
                && pawn.health.hediffSet.GetFirstHediffOfDef(wearDef, false) != null
                    ? present
                    : none;

            Messages.Message(
                "LT.Debug.OldAge.Status".Translate(
                    age.ToString("0.0"), lifespan.ToString("0.0"), ratio, rheumatismText, spotsText, wearText),
                pawn,
                MessageTypeDefOf.NeutralEvent,
                false);
        }

        #endregion

        #region 公共

        /// <summary>取 HediffDef；缺失时按需输出提示。</summary>
        private static HediffDef? GetDef(string defName, Pawn? pawn, bool showMissingMessage = false)
        {
            HediffDef? def = DefDatabase<HediffDef>.GetNamedSilentFail(defName);
            if (def == null && showMissingMessage)
            {
                Messages.Message("LT.Debug.OldAge.DefMissing".Translate(defName),
                    pawn, MessageTypeDefOf.RejectInput, false);
            }
            return def;
        }

        #endregion
    }
}
