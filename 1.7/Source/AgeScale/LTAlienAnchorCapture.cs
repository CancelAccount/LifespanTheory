using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 捕获种族显式声明的 HAR 成年锚（D133）。
    /// HAR 在 ThingDef_AlienRace.ResolveReferences 中会把未声明的 minAgeForAdulthood 写回
    /// 原版 PawnBioAndNameGenerator.MinAgeForAdulthood（20），导致鼠族等未声明该字段的种族被误判为 20。
    /// 本类在 Mod 构造阶段（XML 解析前）给 ResolveReferences 挂前缀，在原方法写回默认值前记录原始声明值。
    /// </summary>
    internal static class LTAlienAnchorCapture
    {
        private const string AlienRaceDefTypeName = "AlienRace.ThingDef_AlienRace";
        private const string ResolveReferencesMethodName = "ResolveReferences";
        private const string MinAgeForAdulthoodMemberName = "minAgeForAdulthood";
        private const string HarmonyId = "Cancelation.LifespanTheory.AlienAnchorCapture";

        private static readonly Dictionary<ThingDef, float> DeclaredAnchors = new Dictionary<ThingDef, float>();
        private static readonly HashSet<ThingDef> ProcessedDefs = new HashSet<ThingDef>();
        private static bool installed;
        private static bool harDetected;

        /// <summary>前缀补丁是否已成功安装。</summary>
        public static bool Installed => installed;

        /// <summary>是否检测到 HAR 程序集。</summary>
        public static bool HarDetected => harDetected;

        /// <summary>已捕获的显式成年锚声明数量。</summary>
        public static int DeclaredCount => DeclaredAnchors.Count;

        /// <summary>
        /// 安装前缀补丁；必须在 XML def 解析前调用（LTMod 构造函数）。
        /// 未安装 HAR 时直接跳过；HAR 方法缺失或补丁失败时记录警告并回落生命阶段成年锚。
        /// </summary>
        public static void Install()
        {
            if (installed)
                return;

            Type? alienRaceDefType = AccessTools.TypeByName(AlienRaceDefTypeName);
            if (alienRaceDefType == null)
                return;

            harDetected = true;
            MethodInfo? resolveMethod = AccessTools.Method(alienRaceDefType, ResolveReferencesMethodName);
            if (resolveMethod == null)
            {
                LTLogger.Warn(LTLogModule.Core,
                    $"未找到 {AlienRaceDefTypeName}.{ResolveReferencesMethodName}，无法捕获显式成年锚声明，将回落生命阶段成年锚。");
                return;
            }

            try
            {
                Harmony harmony = new Harmony(HarmonyId);
                MethodInfo? prefix = typeof(LTAlienAnchorCapture).GetMethod(
                    nameof(CapturePrefix), BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null)
                    throw new MissingMethodException(nameof(LTAlienAnchorCapture), nameof(CapturePrefix));

                harmony.Patch(resolveMethod, prefix: new HarmonyMethod(prefix));
                installed = true;
            }
            catch (Exception ex)
            {
                LTLogger.Warn(LTLogModule.Core,
                    $"安装 HAR 成年锚捕获补丁失败，将回落生命阶段成年锚：{ex.Message}");
            }
        }

        /// <summary>取种族 XML 显式声明的 HAR 成年锚；未声明（或未安装 HAR）时返回 false。</summary>
        public static bool TryGetDeclaredAnchor(ThingDef def, out float anchor)
        {
            return DeclaredAnchors.TryGetValue(def, out anchor);
        }

        /// <summary>
        /// 在 HAR ResolveReferences 写回默认值前读取原始声明值：
        /// 正数记为显式声明；≤0（未声明）不记录，由调用方回落生命阶段成年锚。
        /// 同一 def 只处理首次调用，避免热重载等重复 ResolveReferences 时把 HAR 注入的 20 误记为声明。
        /// </summary>
        private static void CapturePrefix(object __instance)
        {
            if (!(__instance is ThingDef def) || ProcessedDefs.Contains(def))
                return;

            float? rawAnchor = ReadRawAnchor(def);
            if (!rawAnchor.HasValue)
                return;

            ProcessedDefs.Add(def);
            if (rawAnchor.Value > 0f)
                DeclaredAnchors[def] = rawAnchor.Value;
        }

        /// <summary>读取 alienRace.generalSettings.minAgeForAdulthood 的原始值；相关字段尚未初始化时返回 null。</summary>
        private static float? ReadRawAnchor(ThingDef def)
        {
            object? alienRace = LTAgeScaleUtility.ReadMember(def, "alienRace");
            object? generalSettings = LTAgeScaleUtility.ReadMember(alienRace, "generalSettings");
            object? value = LTAgeScaleUtility.ReadMember(generalSettings, MinAgeForAdulthoodMemberName);

            if (value is int intValue)
                return intValue;
            if (value is float floatValue)
                return floatValue;
            return null;
        }
    }
}
