using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// Mod 主入口：持有全局设置实例，并提供 Mod 设置页。
    /// 功能 patch（生命阶段折算的 LovinAgeFactor 覆写）在后续迭代中通过 Harmony 挂接。
    /// </summary>
    public class LTMod : Mod
    {
        /// <summary>全局设置实例，由构造函数初始化；语言系统就绪前不要读取翻译。</summary>
        public static LTSettings Settings = null!;

        /// <summary>
        /// 折算总开关（设置项 <c>enabled</c>）是否开启；含设置实例尚未初始化时的判空，供各补丁统一使用。
        /// 不包含善终机制的独立开关（见 <c>LTNaturalDeath.Enabled</c>）。
        /// </summary>
        public static bool ScaleEnabled => Settings != null && Settings.enabled;

        /// <summary>
        /// 寿命论倍率（设置项 <c>trueLifespanMultiplier</c>）当前值；设置尚未初始化时回落默认值 1 倍。
        /// 独立于折算总开关与善终开关；1 倍表示不介入，供成年衰老倍率补丁读取。
        /// </summary>
        public static float TrueLifespanMultiplier =>
            Settings != null ? Settings.trueLifespanMultiplier : LTConstants.DefaultTrueLifespanMultiplier;

        /// <summary>
        /// 构造函数：从 ModContentPack 加载（或创建）持久化设置。
        /// </summary>
        /// <param name="content">本 mod 的内容包，由游戏注入。</param>
        public LTMod(ModContentPack content) : base(content)
        {
            // D133：XML def 解析前挂接 HAR ResolveReferences 前缀，捕获种族显式声明的成年锚。
            LTAlienAnchorCapture.Install();
            Settings = GetSettings<LTSettings>();
        }

        /// <summary>设置页标题，显示在游戏选项的 Mod 设置列表中。</summary>
        public override string SettingsCategory() => "LT.SettingsCategory".Translate();

        /// <summary>
        /// 绘制设置页内容。除启用/日志开关外，提供「放行未成年恋爱」选项；
        /// 该项由关转开时触发一次闪电风暴彩蛋（LTPunishment），并受真实时间冷却限制，避免反复开关刷屏。
        /// </summary>
        /// <param name="inRect">设置页可用区域。</param>
        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);
            listing.CheckboxLabeled(
                "LT.Settings.Enabled".Translate(),
                ref Settings.enabled,
                "LT.Settings.EnabledTip".Translate());
#if DEBUG
            // 详细日志仅 Debug 包提供；Release 包中 LTLogger.Debug 调用已在编译期移除，不展示无效开关。
            listing.CheckboxLabeled(
                "LT.Settings.VerboseLog".Translate(),
                ref Settings.verboseLogging,
                "LT.Settings.VerboseLogTip".Translate());
#endif

            // 记录勾选前状态，用于识别「由关转开」的一次性触发。
            bool allowedBefore = Settings.allowMinorRomance;
            listing.CheckboxLabeled(
                "LT.Settings.AllowMinorRomance".Translate(),
                ref Settings.allowMinorRomance,
                "LT.Settings.AllowMinorRomanceTip".Translate());
            if (!allowedBefore && Settings.allowMinorRomance)
                LTPunishment.TriggerMinorRomanceStorm();

            string crossSpeciesLabel = "LT.Settings.CrossSpeciesFactor".Translate().Resolve()
                + "  " + Settings.crossSpeciesFactor.ToStringPercent();
            listing.Label(
                crossSpeciesLabel,
                -1f,
                new TipSignal("LT.Settings.CrossSpeciesFactorTip".Translate().Resolve()));
            Settings.crossSpeciesFactor = listing.Slider(
                Settings.crossSpeciesFactor,
                LTConstants.MinCrossSpeciesFactor,
                1f);

            string weddingGapLabel = "LT.Settings.WeddingGapThreshold".Translate().Resolve()
                + "  " + "LT.Settings.WeddingGapValue".Translate(Settings.weddingLifespanGapThreshold.ToString("0"));
            listing.Label(
                weddingGapLabel,
                -1f,
                new TipSignal("LT.Settings.WeddingGapThresholdTip".Translate().Resolve()));
            Settings.weddingLifespanGapThreshold = Mathf.Round(listing.Slider(
                Settings.weddingLifespanGapThreshold,
                LTConstants.MinWeddingLifespanGapThreshold,
                LTConstants.MaxWeddingLifespanGapThreshold));

            // 修短随化（老年）篇：寿命论倍率滑条（D28）与善终开关（D47）。
            // 设置页分组展示是总览既有约定，待统一分组 UI 时一并整理。
            string lifespanLabel = "LT.Settings.TrueLifespanMultiplier".Translate().Resolve()
                + "  " + "LT.Settings.TrueLifespanFactorValue".Translate(
                    Settings.trueLifespanMultiplier.ToString("0.#"));
            listing.Label(
                lifespanLabel,
                -1f,
                new TipSignal("LT.Settings.TrueLifespanMultiplierTip".Translate().Resolve()));
            float rawLifespanMultiplier = listing.Slider(
                Settings.trueLifespanMultiplier,
                LTConstants.MinTrueLifespanMultiplier,
                LTConstants.MaxTrueLifespanMultiplier);
            Settings.trueLifespanMultiplier = Mathf.Round(
                rawLifespanMultiplier / LTConstants.TrueLifespanMultiplierStep)
                * LTConstants.TrueLifespanMultiplierStep;
            listing.CheckboxLabeled(
                "LT.Settings.NaturalDeath".Translate(),
                ref Settings.naturalDeathEnabled,
                "LT.Settings.NaturalDeathTip".Translate());

            listing.End();
        }
    }
}
