using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 兼容性检查（M5）：启动后报告与恋爱链路可能竞合的模组，只写日志。
    ///
    /// 两层检测：
    /// 1. Harmony 补丁表：凡 patch 了 LovinAgeFactor / SecondaryLovinChanceFactor 的外部程序集都会被列出。
    ///    这一层不依赖对方 packageId，对方改名或换包也不失效。
    /// 2. 已知模组安装提示：对登记过的 packageId 给出更具体的说明，覆盖不走 patch 的实现方式。
    ///
    /// 不改变任何行为；检测失败静默降级，不影响游戏启动。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class LTCompatCheck
    {
        static LTCompatCheck()
        {
            // 等所有 mod 完成 patch 后再读补丁表，否则会漏掉后加载者。
            LongEventHandler.ExecuteWhenFinished(Run);
        }

        /// <summary>执行两层检查；任何异常都不允许影响启动。</summary>
        private static void Run()
        {
            try
            {
                ReportForeignPatches();
                ReportKnownMods();
            }
            catch (Exception ex)
            {
                LTLogger.Warn(LTLogModule.Core,
                    "兼容检查异常已忽略：" + ex.GetType().Name + "：" + ex.Message);
            }
        }

        /// <summary>
        /// 列出改写恋爱门槛方法的全部外部程序集。
        /// HAR 属预期同点改写（本 mod 以 Priority.Last 最后裁决），不告警。
        /// </summary>
        private static void ReportForeignPatches()
        {
            Assembly own = typeof(LTCompatCheck).Assembly;
            HashSet<string> reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (MethodBase target in TargetMethods())
            {
                if (target == null)
                    continue;

                Patches info = Harmony.GetPatchInfo(target);
                if (info == null)
                    continue;

                Collect(info.Prefixes, target, own, reported);
                Collect(info.Postfixes, target, own, reported);
                Collect(info.Transpilers, target, own, reported);
                Collect(info.Finalizers, target, own, reported);
            }
        }

        /// <summary>
        /// 逐个补丁来源登记；同一程序集只告警一次，避免多补丁刷屏。
        /// </summary>
        private static void Collect(
            IEnumerable<Patch> patches, MethodBase target, Assembly own, HashSet<string> reported)
        {
            if (patches == null)
                return;

            foreach (Patch patch in patches)
            {
                MethodInfo? patchMethod = patch?.PatchMethod;
                Type? declaring = patchMethod?.DeclaringType;
                if (declaring == null)
                    continue;

                Assembly assembly = declaring.Assembly;
                if (assembly == own)
                    continue;

                string? name = assembly.GetName().Name;
                if (string.IsNullOrEmpty(name))
                    continue;
                if (IsExpectedAlias(name))
                    continue;

                if (!reported.Add(name))
                    continue;

                LTLogger.Warn(LTLogModule.Core,
                    "检测到外部模组同时改写 " + target.Name + "：" + name
                    + "。可能与年龄差或跨种族判定竞争；若告白结果异常，请调整加载顺序或关闭对应功能。");
            }
        }

        /// <summary>
        /// 已知同点改写但属预期的程序集：HAR（AlienRace）自带 transpiler/postfix，
        /// 本 mod 以 Priority.Last 保证最后裁决，因此不计入冲突。
        /// </summary>
        private static bool IsExpectedAlias(string? assemblyName)
        {
            return assemblyName != null
                && assemblyName.StartsWith(LTConstants.HumanAlienRacesAssemblyPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>本 mod 关心的两个恋爱门槛方法（均只有单个 Pawn 参数重载）。</summary>
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(
                typeof(Pawn_RelationsTracker),
                nameof(Pawn_RelationsTracker.LovinAgeFactor),
                new[] { typeof(Pawn) });
            yield return AccessTools.Method(
                typeof(Pawn_RelationsTracker),
                nameof(Pawn_RelationsTracker.SecondaryLovinChanceFactor),
                new[] { typeof(Pawn) });
        }

        /// <summary>
        /// 对登记过的已知模组给出更具体的说明。
        /// 只提示已启用的模组，未启用不打扰。
        /// </summary>
        private static void ReportKnownMods()
        {
            foreach (ModMetaData mod in ModLister.AllInstalledMods)
            {
                if (mod == null || !mod.Active)
                    continue;

                if (LTConstants.KnownConflictMods.TryGetValue(mod.PackageIdNonUnique, out string? note)
                    && !string.IsNullOrEmpty(note))
                    LTLogger.Debug(LTLogModule.Core, "已启用 " + mod.Name + "（" + mod.PackageIdNonUnique + "）：" + note);
            }
        }
    }
}
