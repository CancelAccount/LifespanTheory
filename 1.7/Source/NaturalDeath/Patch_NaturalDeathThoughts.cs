using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终心情（D48 / D50 / D55 / D60 / D62 / D63）：善终死亡时不发放任何原版死亡心情，
    /// 改为按与死者的社交关系主动发放两档「寿终正寝」：
    /// 血亲 -3 / 15 天；朋友（好感 ≥ 20）与远亲 -2 / 5 天；仇人与相识不发放。
    /// 不再区分目击与未目击（D63）。挂在 GetThoughts（公开静态，先清空两条列表再填充）。
    /// </summary>
    [HarmonyPatch(typeof(PawnDiedOrDownedThoughtsUtility), nameof(PawnDiedOrDownedThoughtsUtility.GetThoughts))]
    public static class Patch_NaturalDeathThoughts
    {
        /// <summary>核心血亲（血亲档）：其余 familyByBloodRelation 关系（叔伯姑舅 / 侄甥 / 堂表 / 曾祖辈等）归远亲档。</summary>
        private static readonly HashSet<string> CloseKinDefNames = new HashSet<string>
        {
            "Parent", "Child", "Sibling", "HalfSibling", "Grandparent", "Grandchild"
        };

        /// <summary>善终时要清掉的原版死亡心情 defName（个体通道之外，个别 mod 可能走全体通道）。</summary>
        private static readonly string[] VanillaDeathThoughtDefNames =
        {
            "KnowColonistDied", "KnowPrisonerDiedInnocent",
            "WitnessedDeathAlly", "WitnessedDeathNonAlly", "WitnessedDeathFamily", "WitnessedDeathBloodlust",
            "MySonDied", "MyDaughterDied", "MyHusbandDied", "MyWifeDied",
            "MyFianceDied", "MyFianceeDied", "MyLoverDied", "MyBrotherDied", "MySisterDied",
            "MyGrandchildDied", "MyFatherDied", "MyMotherDied", "MyNieceDied", "MyNephewDied",
            "MyHalfSiblingDied", "MyAuntDied", "MyUncleDied", "MyGrandparentDied",
            "MyCousinDied", "MyKinDied"
        };

        /// <summary>朋友档的好感阈值，沿用原版 KilledMyFriend 的口径。</summary>
        private const int FriendOpinionThreshold = 20;

        private static HashSet<ThoughtDef>? vanillaDeathThoughts;
        private static ThoughtDef? friendDef;
        private static ThoughtDef? kinDef;

        public static void Postfix(
            Pawn victim,
            PawnDiedOrDownedThoughtsKind thoughtsKind,
            List<IndividualThoughtToAdd> outIndividualThoughts,
            List<ThoughtToAddToAll> outAllColonistsThoughts)
        {
            if (thoughtsKind != PawnDiedOrDownedThoughtsKind.Died)
                return;
            if (!LTNaturalDeath.IsNaturalDeathVictim(victim))
                return;

            EnsureDefs();

            // 善终无凶手，原版个体列表里只有死亡相关条目：整体清空，不再区分目击 / 未目击。
            outIndividualThoughts.Clear();
            RemoveVanillaDeathThoughts(outAllColonistsThoughts);

            // 按社交关系主动发放：血亲 > 远亲 / 朋友 > 其余不发。
            List<Pawn> all = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn recipient = all[i];
                if (recipient == null || recipient == victim || recipient.Dead)
                    continue;
                if (recipient.needs?.mood == null)
                    continue;
                if (!PawnUtility.ShouldGetThoughtAbout(recipient, victim))
                    continue;

                ThoughtDef? def = DefFor(recipient, victim);
                if (def == null)
                    continue;

                outIndividualThoughts.Add(new IndividualThoughtToAdd(def, recipient, victim));
            }
        }

        /// <summary>按与死者的关系定档（D63 / D64 / D65）；null 表示仇人 / 相识 / 已由 03 承担，不发放。</summary>
        private static ThoughtDef? DefFor(Pawn recipient, Pawn victim)
        {
            if (recipient.relations == null)
                return null;

            // 配偶（D64 / D65）：默认按血亲档、不看好感；
            // 但寿命差达标的配偶由 03 的丧偶心情（-5 / 30 天）承担，善终不再重复发放。
            // 判定与 03 的 GiveSpouseDiedThought 完全一致（折算总开关 + TryGetLifespanGap），避免两边都不发。
            if (recipient.relations.DirectRelationExists(PawnRelationDefOf.Spouse, victim))
            {
                bool spouseThoughtByMarriage = LTMod.Settings != null
                    && LTMod.Settings.enabled
                    && LTMarriageNarrative.TryGetLifespanGap(victim, recipient, out _);
                return spouseThoughtByMarriage ? null : kinDef;
            }

            PawnRelationDef? relation = recipient.GetMostImportantRelation(victim);
            if (relation != null && relation.familyByBloodRelation)
                return CloseKinDefNames.Contains(relation.defName) ? kinDef : friendDef;

            return recipient.relations.OpinionOf(victim) >= FriendOpinionThreshold ? friendDef : null;
        }

        private static void RemoveVanillaDeathThoughts(List<ThoughtToAddToAll> list)
        {
            if (list == null || list.Count == 0 || vanillaDeathThoughts == null)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (vanillaDeathThoughts.Contains(list[i].thoughtDef))
                    list.RemoveAt(i);
            }
        }

        private static void EnsureDefs()
        {
            if (vanillaDeathThoughts != null)
                return;

            vanillaDeathThoughts = new HashSet<ThoughtDef>();
            for (int i = 0; i < VanillaDeathThoughtDefNames.Length; i++)
            {
                ThoughtDef? def = DefDatabase<ThoughtDef>.GetNamedSilentFail(VanillaDeathThoughtDefNames[i]);
                if (def != null)
                    vanillaDeathThoughts.Add(def);
            }

            friendDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(LTConstants.NaturalDeathThoughtFriendDefName);
            kinDef = DefDatabase<ThoughtDef>.GetNamedSilentFail(LTConstants.NaturalDeathThoughtKinDefName);
        }
    }
}
