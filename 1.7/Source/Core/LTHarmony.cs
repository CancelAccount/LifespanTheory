using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// Harmony 入口：在 defs 加载完成后统一打补丁。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class LTHarmony
    {
        static LTHarmony()
        {
            new Harmony("Cancelation.LifespanTheory").PatchAll(typeof(LTHarmony).Assembly);
            LTLogger.Msg(LTLogModule.Patches,
                "Harmony 补丁已应用：LovinAgeFactor + SecondaryLovinChanceFactor + 夫妻叙事（婚礼/衰老/丧偶）+ 善终心情替换 + 养老任务（死因/相对年龄老年伤/招募拦截/路径偏移/离图防建队）。");
        }
    }
}
