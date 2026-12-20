using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终放行标记（D49）：由任务侧的 QuestPart 实现，声明「该任务角色允许参与善终判定」。
    /// 判定入口按原版范式遍历进行中任务的 PartsListForReading，找到实现本接口的 part 并核对其角色；
    /// 04 侧会跳过未处于启用状态的 QuestPartActivable，但实现方仍须自行保证以下契约：
    ///   1. 只对养老任务的「老人」返回 true，子女恒返回 false；
    ///   2. 任务已结算、老人不再属于任务成员或自身状态不满足时返回 false；
    ///   3. D83：善终 / 老年病只对第一次死亡生效——老人首次自然死亡后（含复活）
    ///      本方法须返回 false，避免复活后再次被放行善终或重复按寿终结算。
    /// 具体实现随 05 的养老任务落地。
    /// </summary>
    public interface ILTNaturalDeathAllowed
    {
        /// <summary>该 part 是否允许指定 pawn 参与善终判定；实现须满足接口注释中的契约。</summary>
        bool AllowsNaturalDeath(Pawn pawn);
    }
}
