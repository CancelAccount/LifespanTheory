using HarmonyLib;
using Verse;

namespace RomanceAgePatch
{
    /// <summary>
    /// Harmony 入口：在 defs 加载完成后统一打补丁。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class RAHarmony
    {
        static RAHarmony()
        {
            new Harmony("Cancelation.RomanceAgePatch").PatchAll(typeof(RAHarmony).Assembly);
            RALogger.Msg(RALogModule.Patches, "Harmony 补丁已应用：LovinAgeFactor + SecondaryLovinChanceFactor。");
        }
    }
}
