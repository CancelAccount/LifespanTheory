using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 养老任务 D58 死因捕获：QuestPart.Notify_PawnKilled 只有 DamageInfo，没有 exactCulprit，
    /// 在 Pawn.Kill 前缀把 culprit 暂存到对应 QuestPart，供死亡回调判断是否属 HediffGiver_Birthday 集合。
    /// </summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Kill), new[] { typeof(DamageInfo?), typeof(Hediff) })]
    public static class Patch_LTRetirementDeathCause
    {
        public static void Prefix(Pawn __instance, Hediff exactCulprit)
        {
            if (__instance == null || exactCulprit == null)
                return;
            LTRetirementUtility.FindActivePartForPawn(__instance)?.RecordDeathCulprit(__instance, exactCulprit);
        }
    }

    /// <summary>
    /// D95：养老任务生成的老人 / 子女，其老年伤与生日病改用相对年龄等效人类年龄 E 生成，
    /// 仅作用于 LTRetirementUtility 生成上下文内的 pawn。
    /// </summary>
    [HarmonyPatch(typeof(AgeInjuryUtility), nameof(AgeInjuryUtility.GenerateRandomOldAgeInjuries))]
    public static class Patch_LTRetirementOldAge
    {
        public static bool Prefix(Pawn pawn, bool tryNotToKillPawn)
        {
            if (LTRetirementUtility.RelativeOldAgeGenerationDepth <= 0)
                return true;

            LTRetirementUtility.GenerateRelativeOldAgeInjuries(pawn, tryNotToKillPawn);
            return false;
        }
    }

    /// <summary>
    /// D92 / D107：养老任务老人不可被招募。除 RecruitUtility.Recruit 外，
    /// 也拦截到达后直接 SetFaction 到玩家派系的路径（如招募 / 加入）；
    /// 到达时 QuestPart_PawnsArrive(joinPlayer) 触发的入派发生在 arrived 置位之前，予以放行。
    /// </summary>
    public static class Patch_LTRetirementRecruit
    {
        private static bool IsActiveElder(Pawn pawn, Faction? targetFaction)
        {
            if (pawn == null || targetFaction != Faction.OfPlayer)
                return false;
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePartForPawn(pawn);
            return part != null && !part.settled && part.arrived && part.elder == pawn;
        }

        [HarmonyPatch(typeof(RecruitUtility), nameof(RecruitUtility.Recruit))]
        public static class RecruitPrefix
        {
            public static bool Prefix(Pawn pawn, Faction faction)
            {
                if (!IsActiveElder(pawn, faction))
                    return true;
                Messages.Message(LTConstants.RetirementCannotRecruitMessageKey.Translate(pawn.LabelShort),
                    new LookTargets(pawn), MessageTypeDefOf.RejectInput, false);
                return false;
            }
        }

        [HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction), new[] { typeof(Faction), typeof(Pawn) })]
        public static class SetFactionPrefix
        {
            public static bool Prefix(Pawn __instance, Faction newFaction)
            {
                if (!IsActiveElder(__instance, newFaction))
                    return true;
                Messages.Message(LTConstants.RetirementCannotRecruitMessageKey.Translate(__instance.LabelShort),
                    new LookTargets(__instance), MessageTypeDefOf.RejectInput, false);
                return false;
            }
        }
    }

    /// <summary>
    /// D107：任务成员进入离图阶段后仍是玩家派系的临时殖民者（IsColonist）。
    /// 原版 JobDriver_Goto 到边缘调用 ExitMap(true, ...) 时会为玩家殖民者创建远行队；
    /// 这里对已获准离开的养老成员关闭该分支，让其直接 ExitMap 离图，不生成远行队。
    /// </summary>
    [HarmonyPatch(typeof(CaravanExitMapUtility), nameof(CaravanExitMapUtility.CanExitMapAndJoinOrCreateCaravanNow))]
    public static class Patch_LTRetirementExitNoCaravan
    {
        public static void Postfix(Pawn pawn, ref bool __result)
        {
            if (!__result || pawn == null)
                return;
            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePartForPawn(pawn);
            if (part != null && !part.settled && part.leaveAuthorized)
                __result = false;
        }
    }
}
