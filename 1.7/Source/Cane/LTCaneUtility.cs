using RimWorld;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// 拐杖（D30 / D138）的共用判定：是否装备拐杖、装备变更后如何让能力缓存失效。
    /// 两款拐杖（手工款 LT_Cane / 锻造款 LT_Cane_Smithed）效果完全一致。
    /// </summary>
    internal static class LTCaneUtility
    {
        /// <summary>手工款拐杖 ThingDef（按 defName 缓存，避免每次能力计算都查 DefDatabase）。</summary>
        private static ThingDef? caneDef;

        /// <summary>锻造款拐杖 ThingDef（按 defName 缓存）。</summary>
        private static ThingDef? caneSmithedDef;

        /// <summary>D141：养老任务自动装备时使用锻造款拐杖的最低来源派系科技等级。</summary>
        private const TechLevel SmithedCaneMinTechLevel = TechLevel.Industrial;

        /// <summary>手工款拐杖 ThingDef；本 mod 未加载到该 Def 时返回 null。</summary>
        internal static ThingDef? CaneDef
        {
            get
            {
                if (caneDef == null)
                    caneDef = DefDatabase<ThingDef>.GetNamedSilentFail(LTConstants.CaneDefName);
                return caneDef;
            }
        }

        /// <summary>锻造款拐杖 ThingDef；本 mod 未加载到该 Def 时返回 null。</summary>
        internal static ThingDef? CaneSmithedDef
        {
            get
            {
                if (caneSmithedDef == null)
                    caneSmithedDef = DefDatabase<ThingDef>.GetNamedSilentFail(LTConstants.CaneSmithedDefName);
                return caneSmithedDef;
            }
        }

        /// <summary>指定物品是否为两款拐杖之一。</summary>
        internal static bool IsCane(Thing? eq)
        {
            if (eq?.def == null)
                return false;

            return eq.def == CaneDef || eq.def == CaneSmithedDef;
        }

        /// <summary>pawn 的主武器是否为拐杖（无装备追踪器视为否）。</summary>
        internal static bool HasCaneEquipped(Pawn pawn)
        {
            ThingWithComps? primary = pawn.equipment?.Primary;
            return primary != null && IsCane(primary);
        }

        /// <summary>
        /// 装备变更后刷新能力缓存。原版只有 Apparel 的 equippedStatOffsets 才会调
        /// <c>PawnCapacitiesHandler.Notify_CapacityLevelsDirty</c>，武器装卸不会；
        /// 不刷新的话拐杖效果会被旧缓存挡住，卸下后也不会立即恢复。
        /// 仅在涉及拐杖时刷新，避免影响其他装备的性能与行为。
        /// </summary>
        internal static void NotifyEquipmentChanged(Pawn pawn, Thing eq)
        {
            if (pawn?.health?.capacities == null)
                return;

            if (!IsCane(eq) && !HasCaneEquipped(pawn))
                return;

            pawn.health.capacities.Notify_CapacityLevelsDirty();
        }

        /// <summary>无物品参数的场景（整体销毁 / 主武器被毁）：直接刷新，调用频率极低。</summary>
        internal static void NotifyEquipmentChanged(Pawn pawn)
        {
            pawn?.health?.capacities?.Notify_CapacityLevelsDirty();
        }

        /// <summary>
        /// D141：按任务来源派系科技等级选择拐杖款式——工业时代以前用手工款，工业时代及以后用锻造款；
        /// 对应 Def 缺失时回退另一款。
        /// </summary>
        private static ThingDef? SelectCaneDefForTechLevel(TechLevel sourceTechLevel)
        {
            bool useSmithed = sourceTechLevel >= SmithedCaneMinTechLevel;
            return useSmithed ? (CaneSmithedDef ?? CaneDef) : (CaneDef ?? CaneSmithedDef);
        }

        /// <summary>
        /// D140 / D141：养老任务老人到达后，若移动能力不高于拐杖下限（70%）且可以装备拐杖，则生成并装备拐杖。
        /// 可装备条件：Humanlike、有装备栏、具备 Manipulation 能力、<see cref="EquipmentUtility.CanEquip"/> 通过；
        /// 已有主武器时仅在其可卸下时丢弃替换，不可卸下或已装备拐杖时跳过。
        /// 款式按来源派系科技等级选择（D141）。不检查 WorkTags.Violent：养老老人到达时已被
        /// QuestPart_WorkDisabled 禁全部工作，该判定恒为真。
        /// </summary>
        internal static bool TryEquipCaneForLowMoving(Pawn? pawn, TechLevel sourceTechLevel)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed || pawn.RaceProps?.Humanlike != true)
                return false;
            if (pawn.equipment == null || pawn.health?.capacities == null)
                return false;
            if (HasCaneEquipped(pawn))
                return false;
            if (pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving) > LTConstants.CaneMovingFloor)
                return false;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
                return false;

            ThingDef? caneDef = SelectCaneDefForTechLevel(sourceTechLevel);
            if (caneDef == null || !(ThingMaker.MakeThing(caneDef, GenStuff.DefaultStuffFor(caneDef)) is ThingWithComps cane))
                return false;
            if (!EquipmentUtility.CanEquip(cane, pawn, out _, checkBonded: false))
            {
                cane.Destroy();
                return false;
            }

            ThingWithComps? primary = pawn.equipment.Primary;
            if (primary != null)
            {
                if (!EquipmentUtility.QuestLodgerCanUnequip(primary, pawn)
                    || !pawn.Spawned
                    || !pawn.equipment.TryDropEquipment(primary, out _, pawn.Position, forbid: true))
                {
                    cane.Destroy();
                    return false;
                }
            }

            pawn.equipment.AddEquipment(cane);
            return true;
        }
    }
}
