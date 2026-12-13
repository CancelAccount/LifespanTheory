using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终死因 Hediff（D59）：对玩家隐藏——死因由独立 Letter 告知，比健康面板里的条目明显得多。
    /// 隐藏只影响显示：死亡链路的 exactCulprit、战斗日志与本 mod 的善终识别都按 hediff 存在性判定，不受影响。
    /// 复活成功后由 Patch_NaturalDeathResurrection 移除，避免复活的 pawn 后续死亡被误判为善终。
    /// </summary>
    public class LTNaturalDeathHediff : Hediff
    {
        /// <summary>健康面板与尸体信息中不显示。</summary>
        public override bool Visible => false;
    }
}
