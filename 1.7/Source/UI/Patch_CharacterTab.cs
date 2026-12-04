using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 角色信息页（ITab_Pawn_Character）的等效年龄显示。
    /// 先扩高标签页，再在角色卡下方追加一行，避免文本被裁剪。
    /// </summary>
    [HarmonyPatch(typeof(ITab_Pawn_Character), "UpdateSize")]
    public static class Patch_CharacterTab_UpdateSize
    {
        private static readonly FieldInfo SizeField =
            AccessTools.Field(typeof(InspectTabBase), "size");

        /// <summary>在原版尺寸基础上增加一行高度。</summary>
        public static void Postfix(ITab_Pawn_Character __instance)
        {
            if (SizeField == null || SizeField.GetValue(__instance) is not Vector2 size)
                return;

            SizeField.SetValue(__instance, size + new Vector2(0f, LTConstants.CharacterTabExtraHeight));
        }
    }

    /// <summary>在角色卡底部绘制等效年龄、实际年龄与有效寿命。</summary>
    [HarmonyPatch(typeof(ITab_Pawn_Character), "FillTab")]
    public static class Patch_CharacterTab_FillTab
    {
        private static readonly PropertyInfo PawnProperty =
            AccessTools.Property(typeof(ITab_Pawn_Character), "PawnToShowInfoAbout");

        /// <summary>仅对受支持且存活的 pawn 追加显示。</summary>
        public static void Postfix(ITab_Pawn_Character __instance)
        {
            if (LTMod.Settings == null || !LTMod.Settings.enabled || PawnProperty == null)
                return;

            if (PawnProperty.GetValue(__instance) is not Pawn pawn)
                return;

            if (pawn.Dead || !LTAgeScaleUtility.IsSupported(pawn))
                return;

            Vector2 cardSize = CharacterCardUtility.PawnCardSize(pawn);
            float equivalent = LTAgeScaleUtility.EquivalentAge(pawn);
            float actual = pawn.ageTracker.AgeBiologicalYearsFloat;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);

            string text = "LT.CharacterTab.EquivalentAge".Translate(
                equivalent.ToString("0.0"),
                actual.ToString("0"),
                lifespan.ToString("0"));

            GameFont oldFont = Text.Font;
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(17f, 17f + cardSize.y + 2f, cardSize.x, LTConstants.CharacterTabExtraHeight), text);
            Text.Font = oldFont;
        }
    }
}
