using HarmonyLib;
using RimWorld;
using Verse;

namespace RomanceAgePatch
{
    /// <summary>
    /// 以 Harmony 只读方式访问 Pawn_RelationsTracker 的私有 pawn 字段。
    /// 原字段为 private（Pawn_RelationsTracker#L1159），此处不修改其可见性，仅通过委托读取。
    /// </summary>
    internal static class RAPawnAccess
    {
        private static readonly AccessTools.FieldRef<Pawn_RelationsTracker, Pawn> PawnRef =
            AccessTools.FieldRefAccess<Pawn_RelationsTracker, Pawn>("pawn");

        /// <summary>取关系追踪器所属的 Pawn。</summary>
        public static Pawn Owner(Pawn_RelationsTracker tracker) => PawnRef(tracker);
    }
}
