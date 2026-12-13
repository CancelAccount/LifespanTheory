using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 善终心情（D61）：description 里的人称代词按死者性别取原版代词键（Prohe / Proshe / Proit 等），随游戏语言走。
    /// 原版 Thought.Description 只格式化 {PAWN} 与 {OTHERPAWN}，没有代词占位符，因此这里覆写 Description：
    /// 代词占位符用 string.Replace 预替换后再交给原版 Formatted（自定义标签不能交给原版解析器，会报红字）；
    /// 失效提示（如「被精神病态抵消」）与原版一致照常追加。
    /// </summary>
    public class LTNaturalDeathThought : Thought_Memory
    {
        public override string Description
        {
            get
            {
                if (pawn == null || otherPawn == null)
                    return base.Description;

                string? text = CurStage.description ?? def.description;
                if (text == null)
                    return base.Description;

                // 代词占位符先自行替换，再交给原版格式化：
                // 原版解析器只认它登记过的标签，自定义标签会报「Could not resolve symbol」红字。
                text = text
                    .Replace("{OTHERPAWN_PRONOUN}", otherPawn.gender.GetPronoun())
                    .Replace("{OTHERPAWN_OBJECTIVE}", otherPawn.gender.GetObjective())
                    .Replace("{OTHERPAWN_POSSESSIVE}", otherPawn.gender.GetPossessive());

                text = text.Formatted(pawn.Named("PAWN"), otherPawn.Named("OTHERPAWN")).Resolve();

                string nullified = ThoughtUtility.ThoughtNullifiedMessage(pawn, def);
                if (!string.IsNullOrEmpty(nullified))
                    text += "\n\n(" + nullified + ")";

                return text;
            }
        }
    }
}
