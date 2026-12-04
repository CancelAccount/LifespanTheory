using System;
using System.Reflection;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 可选桥接：向 RimTalk 的 Pawn.Age 上下文注入等效年龄，避免 AI 把长生种当老人。
    /// 不硬引用 RimTalk.dll；未安装或 API 变化时静默跳过。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class LTRimTalkBridge
    {
        private const string ModId = "Cancelation.LifespanTheory";
        private const string SectionName = "lifespan_equivalent_age";

        static LTRimTalkBridge()
        {
            LongEventHandler.ExecuteWhenFinished(Register);
        }

        /// <summary>查找 RimTalk 的 ContextHookRegistry 并注册 Pawn.Age 之后的注入段。</summary>
        private static void Register()
        {
            try
            {
                Type? registry = GenTypes.GetTypeInAnyAssembly("RimTalk.API.ContextHookRegistry");
                Type? categories = GenTypes.GetTypeInAnyAssembly("RimTalk.API.ContextCategories");
                if (registry == null || categories == null)
                    return;

                Type? pawnCategories = categories.GetNestedType("Pawn", BindingFlags.Public);
                FieldInfo? ageField = pawnCategories?.GetField("Age", BindingFlags.Public | BindingFlags.Static);
                Type? positionType = registry.GetNestedType("InjectPosition", BindingFlags.Public);
                MethodInfo? inject = registry.GetMethod("InjectPawnSection", BindingFlags.Public | BindingFlags.Static);
                if (ageField == null || positionType == null || inject == null)
                    return;

                object? anchor = ageField.GetValue(null);
                if (anchor == null)
                    return;

                object after = Enum.Parse(positionType, "After");
                Func<Pawn, string> provider = BuildContext;
                inject.Invoke(null, new object[] { SectionName, ModId, anchor, after, provider, 100 });

                LTLogger.Debug(LTLogModule.Patches, "已向 RimTalk 注入等效年龄上下文。");
            }
            catch (Exception ex)
            {
                LTLogger.Warn(LTLogModule.Patches, "RimTalk 上下文注入失败：" + ex.Message);
            }
        }

        /// <summary>生成注入文本；不受支持的种族返回空串，让 RimTalk 跳过。</summary>
        private static string BuildContext(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || !LTAgeScaleUtility.IsSupported(pawn))
                return string.Empty;

            float equivalent = LTAgeScaleUtility.EquivalentAge(pawn);
            float actual = pawn.ageTracker.AgeBiologicalYearsFloat;
            float lifespan = LTAgeScaleUtility.EffectiveLifespan(pawn);

            return "LT.RimTalk.EquivalentAge".Translate(
                equivalent.ToString("0.#"),
                actual.ToString("0.#"),
                lifespan.ToString("0"));
        }
    }
}
