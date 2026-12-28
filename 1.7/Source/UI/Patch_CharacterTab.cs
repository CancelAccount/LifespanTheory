using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 角色信息页（ITab_Pawn_Character）等效年龄行的公共状态与缓存：
    /// 高度扩展与内容绘制共用同一判定；等效年龄文案只在 pawn、卡片尺寸或显示数值变化时重建，
    /// 避免每帧调用 PawnCardSize 与反复分配翻译字符串。
    /// </summary>
    internal static class LTCharacterTab
    {
        /// <summary>原版角色卡内边距（ITab_Pawn_Character.UpdateSize 的 (17,17)*2）。</summary>
        private const float CardPadding = 17f;

        /// <summary>原版 UpdateSize 写入的 size = PawnCardSize + (17,17)*2。</summary>
        public static readonly Vector2 CardPaddingTotal = new Vector2(CardPadding * 2f, CardPadding * 2f);

        /// <summary>ITab_Pawn_Character.PawnToShowInfoAbout 为 private 属性，通过反射只读访问。</summary>
        private static readonly PropertyInfo? PawnProperty =
            AccessTools.Property(typeof(ITab_Pawn_Character), "PawnToShowInfoAbout");

        /// <summary>InspectTabBase.size 为 protected 字段；原版 UpdateSize 每次完整重写该值。</summary>
        public static readonly FieldInfo? SizeField =
            AccessTools.Field(typeof(InspectTabBase), "size");

        private static Pawn? cachedPawn;
        private static Vector2 cachedCardSize;
        private static int cachedEquivalentTenths;
        private static int cachedActualYears;
        private static int cachedLifespanYears;
        private static int cachedAdultTenths;
        private static bool cachedMinor;
        private static string? cachedText;

        /// <summary>取页面当前显示的 pawn；反射不可用时返回 null。</summary>
        public static Pawn? PawnOf(ITab_Pawn_Character tab)
        {
            return PawnProperty?.GetValue(tab) as Pawn;
        }

        /// <summary>该页面是否应显示并绘制等效年龄行（折算开启、选中存活 pawn、且受支持）。</summary>
        public static bool ShouldDraw(Pawn? pawn)
        {
            return LTMod.ScaleEnabled && pawn != null && !pawn.Dead && LTAgeScaleUtility.IsSupported(pawn);
        }

        /// <summary>
        /// 刷新缓存：仅当 pawn、卡片尺寸或显示精度下的数值发生变化时才重建文案。
        /// </summary>
        /// <param name="pawn">当前选中且受支持的 pawn。</param>
        /// <param name="cardSize">原版角色卡尺寸（不含本 mod 追加的行高）。</param>
        /// <returns>当前缓存文案。</returns>
        public static string Refresh(Pawn pawn, Vector2 cardSize)
        {
            float equivalent = LTAgeScaleUtility.EquivalentAge(pawn);
            float actual = pawn.ageTracker.AgeBiologicalYearsFloat;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);
            float adultAnchor = LTAgeScaleUtility.AdultAnchor(pawn);

            // 与文案格式化精度对齐的比较键（"0.0" 与 "0"），避免年龄连续增长导致每帧重建字符串。
            int equivalentTenths = Mathf.FloorToInt(equivalent * 10f + 0.5f);
            int actualYears = Mathf.FloorToInt(actual + 0.5f);
            int lifespanYears = Mathf.FloorToInt(lifespan + 0.5f);
            int adultTenths = Mathf.FloorToInt(adultAnchor * 10f + 0.5f);

            // D134：未成年人（按显示的实际年龄小于成年锚）追加“X 岁成年”声明，避免等效年龄被误解。
            bool isMinor = adultAnchor > 0f && actualYears < adultAnchor;

            if (cachedText == null
                || !ReferenceEquals(pawn, cachedPawn)
                || cachedCardSize != cardSize
                || cachedEquivalentTenths != equivalentTenths
                || cachedActualYears != actualYears
                || cachedLifespanYears != lifespanYears
                || cachedAdultTenths != adultTenths
                || cachedMinor != isMinor)
            {
                cachedPawn = pawn;
                cachedCardSize = cardSize;
                cachedEquivalentTenths = equivalentTenths;
                cachedActualYears = actualYears;
                cachedLifespanYears = lifespanYears;
                cachedAdultTenths = adultTenths;
                cachedMinor = isMinor;
                cachedText = isMinor
                    ? "LT.CharacterTab.EquivalentAgeMinor".Translate(
                        equivalent.ToString("0.0"),
                        actual.ToString("0"),
                        lifespan.ToString("0"),
                        adultAnchor.ToString("0.#"))
                    : "LT.CharacterTab.EquivalentAge".Translate(
                        equivalent.ToString("0.0"),
                        actual.ToString("0"),
                        lifespan.ToString("0"));
            }

            return cachedText!;
        }

        /// <summary>取当前缓存（由本帧 UpdateSize 刷新）；pawn 不匹配或尚无缓存时返回 false。</summary>
        public static bool TryGetCached(Pawn pawn, out Vector2 cardSize, out string? text)
        {
            if (ReferenceEquals(pawn, cachedPawn) && cachedText != null)
            {
                cardSize = cachedCardSize;
                text = cachedText;
                return true;
            }

            cardSize = default;
            text = null;
            return false;
        }

        /// <summary>清空缓存并释放对 pawn 的引用（不绘制时调用）。</summary>
        public static void ClearCache()
        {
            cachedPawn = null;
            cachedText = null;
        }
    }

    /// <summary>
    /// 角色信息页（ITab_Pawn_Character）的等效年龄显示。
    /// 先扩高标签页，再在角色卡下方追加一行，避免文本被裁剪。
    /// </summary>
    [HarmonyPatch(typeof(ITab_Pawn_Character), "UpdateSize")]
    public static class Patch_CharacterTab_UpdateSize
    {
        /// <summary>仅在将绘制等效年龄行时增加一行高度，并按需刷新文案缓存。</summary>
        public static void Postfix(ITab_Pawn_Character __instance)
        {
            if (LTCharacterTab.SizeField == null
                || LTCharacterTab.SizeField.GetValue(__instance) is not Vector2 size)
                return;

            Pawn? pawn = LTCharacterTab.PawnOf(__instance);
            if (!LTCharacterTab.ShouldDraw(pawn) || pawn == null)
            {
                LTCharacterTab.ClearCache();
                return;
            }

            Vector2 cardSize = size - LTCharacterTab.CardPaddingTotal;
            LTCharacterTab.Refresh(pawn, cardSize);

            LTCharacterTab.SizeField.SetValue(
                __instance,
                size + new Vector2(0f, LTConstants.CharacterTabExtraHeight));
        }
    }

    /// <summary>在角色卡底部绘制等效年龄、实际年龄与有效寿命。</summary>
    [HarmonyPatch(typeof(ITab_Pawn_Character), "FillTab")]
    public static class Patch_CharacterTab_FillTab
    {
        /// <summary>仅对受支持且存活的 pawn 追加显示；优先使用 UpdateSize 阶段刷新的缓存。</summary>
        public static void Postfix(ITab_Pawn_Character __instance)
        {
            Pawn? pawn = LTCharacterTab.PawnOf(__instance);
            if (!LTCharacterTab.ShouldDraw(pawn) || pawn == null)
                return;

            if (!LTCharacterTab.TryGetCached(pawn, out Vector2 cardSize, out string? text) || text == null)
            {
                // 兜底：常规路径下原版 FillTab 会先调用 UpdateSize，缓存已就绪；此处仅防御非标准调用顺序。
                cardSize = CharacterCardUtility.PawnCardSize(pawn);
                text = LTCharacterTab.Refresh(pawn, cardSize);
            }

            GameFont oldFont = Text.Font;
            Text.Font = GameFont.Small;
            Widgets.Label(
                new Rect(17f, 17f + cardSize.y + 2f, cardSize.x, LTConstants.CharacterTabExtraHeight),
                text);
            Text.Font = oldFont;
        }
    }
}
