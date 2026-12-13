using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终放行标记（D49）：由任务侧的 QuestPart 实现，声明「该任务角色允许参与善终判定」。
    /// 判定入口按原版范式遍历进行中任务的 PartsListForReading，找到实现本接口的 part 并核对其角色；
    /// 本篇只定义接口，具体实现随 05 的养老任务落地。
    /// </summary>
    public interface ILTNaturalDeathAllowed
    {
        /// <summary>该 part 是否允许指定 pawn 参与善终判定。</summary>
        bool AllowsNaturalDeath(Pawn pawn);
    }
}
