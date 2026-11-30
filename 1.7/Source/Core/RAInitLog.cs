using Verse;

namespace RomanceAgePatch
{
    /// <summary>
    /// 启动初始化日志（启动期运行一次）：在 Player.log 中留一行可检索的部署标记，
    /// 并标明当前加载的是调试版还是发行版 dll（两版同名，容易互相覆盖）。
    /// 在 Def 全部加载完成后由 StaticConstructorOnStartupUtility 调用，与 RAHarmony 同期。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class RAInitLog
    {
        /// <summary>
        /// 初始化文案（正文由作者填写；颜色统一走 RALogger.Emphasize 的印象色）
        /// </summary>
        private const string InitText = "<b>听说这里有寿命论的气息啊！</b>";

        static RAInitLog()
        {
            RALogger.Msg(RALogModule.Core,
                RALogger.Emphasize(InitText) + "｜包类型：" + RABuildType.Name);
        }
    }
}
