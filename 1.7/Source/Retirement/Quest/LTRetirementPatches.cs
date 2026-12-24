using System.Collections.Generic;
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
    /// D129：坟墓框架完工瞬间立即把新建成坟墓的墓主指定为老人，消除“建成→领取搬运 Job”之间被其它尸体占用的窗口。
    /// 蓝图 / 框架不是容器（Frame.Accepts 只接受建造材料），无法预先放入尸体，因此改为在 Frame.CompleteConstruction
    /// 返回前同步锁定墓主；完成后 __instance.Map 已被销毁置空，按剩余 Position 在全地图查找新生成的 Building_Grave。
    /// </summary>
    [HarmonyPatch(typeof(Frame), nameof(Frame.CompleteConstruction))]
    public static class Patch_LTRetirementGraveBuilt
    {
        public static void Postfix(Frame __instance)
        {
            if (__instance == null || __instance.BuildDef != ThingDefOf.Grave)
                return;

            IntVec3 cell = __instance.Position;
            List<Map>? maps = Find.Maps;
            if (maps == null)
                return;
            for (int m = 0; m < maps.Count; m++)
            {
                Map map = maps[m];
                if (!cell.InBounds(map))
                    continue;
                List<Thing> things = map.thingGrid.ThingsListAt(cell);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building_Grave grave && !grave.Destroyed)
                    {
                        LTRetirementQuestPart? part = LTRetirementUtility.FindBurialPartAt(map, cell);
                        if (part != null)
                        {
                            part.Notify_GraveBuilt(grave);
                            return;
                        }
                    }
                }
            }
        }
    }

}
