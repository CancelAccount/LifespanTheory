using HarmonyLib;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 拐杖（D30）的缓存失效补丁：原版 <see cref="Pawn_EquipmentTracker"/> 装卸武器不会让
    /// <c>PawnCapacitiesHandler</c> 的能力缓存失效（只有 Apparel 的 equippedStatOffsets 会），
    /// 这里在主武器相关的变更入口补一次刷新，保证拄拐立即生效、卸下立即恢复。
    /// </summary>
    internal static class Patch_CaneEquipmentDirty
    {
        /// <summary>装上装备（含主武器）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.AddEquipment))]
        private static class AddEquipment
        {
            private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps newEq)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, newEq);
        }

        /// <summary>从装备栏移除（不含落地 / 转容器）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.Remove))]
        private static class Remove
        {
            private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps eq)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, eq);
        }

        /// <summary>卸下并丢到地面（玩家手动卸下、死亡掉落等）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.TryDropEquipment))]
        private static class TryDropEquipment
        {
            private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps eq)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, eq);
        }

        /// <summary>转移到容器（装进武器架 / 打包）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.TryTransferEquipmentToContainer))]
        private static class TryTransferEquipmentToContainer
        {
            private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps eq)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, eq);
        }

        /// <summary>销毁单件装备。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.DestroyEquipment))]
        private static class DestroyEquipment
        {
            private static void Postfix(Pawn_EquipmentTracker __instance, ThingWithComps eq)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, eq);
        }

        /// <summary>直接改写主武器（私有 setter）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), "Primary", MethodType.Setter)]
        private static class PrimarySetter
        {
            private static void Postfix(Pawn_EquipmentTracker __instance)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn, __instance.Primary);
        }

        /// <summary>主武器被毁（无物品参数，直接刷新）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), "Notify_PrimaryDestroyed")]
        private static class NotifyPrimaryDestroyed
        {
            private static void Postfix(Pawn_EquipmentTracker __instance)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn);
        }

        /// <summary>清空并销毁全部装备（无物品参数，直接刷新）。</summary>
        [HarmonyPatch(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.DestroyAllEquipment))]
        private static class DestroyAllEquipment
        {
            private static void Postfix(Pawn_EquipmentTracker __instance)
                => LTCaneUtility.NotifyEquipmentChanged(__instance.pawn);
        }
    }
}
