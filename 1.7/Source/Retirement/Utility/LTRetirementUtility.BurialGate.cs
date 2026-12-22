using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace LifespanTheory
{
    /// <summary>养老任务公共工具（partial）：送葬轻量门控扫描、休眠敌人避让与墓地选址（D114 / D75 / D85）。</summary>
    public static partial class LTRetirementUtility
    {
        // ================= 集合点与安葬地点 =================

        /// <summary>取一个殖民地内的集合点，供客人在逗留期靠近殖民地活动。</summary>
        public static IntVec3 FindGatherPoint(Map map)
        {
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            if (colonists.Count > 0)
                return colonists[0].Position;
            return new IntVec3(map.Size.x / 2, 0, map.Size.z / 2);
        }

        // ================= 送葬轻量门控与墓地选址 =================

        /// <summary>送葬轻量门控状态：非休眠敌人是否阻断送葬，以及墓地避让所需的休眠敌人与触发器房间。</summary>
        public sealed class BurialGateState
        {
            public bool blocked;
            public float radius = LTConstants.RetirementMinGateRadius;
            public readonly List<Thing> dormantEnemies = new List<Thing>();
            public readonly List<Room> triggerRooms = new List<Room>();
        }

        /// <summary>
        /// 扫描地图（：存在非休眠敌对 pawn / 敌对建筑时阻断送葬；同时收集休眠敌人、
        /// 未触发接近触发器最大半径与房间级触发器房间（D75 / D85 口径）。
        /// </summary>
        public static BurialGateState ScanBurialGate(Map? map)
        {
            BurialGateState state = new BurialGateState();
            if (map == null)
                return state;

            Faction player = Faction.OfPlayer;

            // 敌对 pawn：仅敌对派系成员 / 敌对生物，排除野生与狂暴动物、倒地敌人。
            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn pawn = spawned[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed)
                    continue;
                if (pawn.RaceProps.Animal || pawn.Downed)
                    continue;

                bool hostile = pawn.HostileTo(player)
                    || (pawn.Faction != null && pawn.Faction.HostileTo(player))
                    || pawn.kindDef.hostileToAll;
                if (!hostile)
                    continue;

                if (IsPawnDormant(pawn))
                    state.dormantEnemies.Add(pawn);
                else
                    state.blocked = true;
            }

            // 敌对建筑：休眠的不阻断，但纳入墓地避让的休眠敌人清单。
            List<Building> buildings = map.listerBuildings.allBuildingsNonColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building building = buildings[i];
                if (building == null || building.Destroyed)
                    continue;
                bool hostile = building.HostileTo(player)
                    || (building.Faction != null && building.Faction.HostileTo(player));
                if (!hostile)
                    continue;

                CompCanBeDormant? comp = building.TryGetComp<CompCanBeDormant>();
                if (comp != null && !comp.Awake)
                    state.dormantEnemies.Add(building);
                else
                    state.blocked = true;
            }

            // R：所有未触发的接近触发器最大 radius（不低于下限），并收集房间级触发器房间。
            List<Thing> allThings = map.listerThings.AllThings;
            for (int i = 0; i < allThings.Count; i++)
            {
                Thing thing = allThings[i];
                if (thing == null || thing.Destroyed)
                    continue;
                CompSendSignalOnMotion? motion = thing.TryGetComp<CompSendSignalOnMotion>();
                if (motion == null || motion.Sent)
                    continue;

                if (motion.Props.triggerOnPawnInRoom)
                {
                    Room room = thing.GetRoom(RegionType.Set_All);
                    if (room != null)
                        state.triggerRooms.Add(room);
                }
                if (motion.Props.radius > state.radius)
                    state.radius = motion.Props.radius;
            }

            if (state.radius < LTConstants.RetirementMinGateRadius)
                state.radius = LTConstants.RetirementMinGateRadius;
            return state;
        }

        /// <summary>休眠判定：CompCanBeDormant 未醒，或 Awake() 为 false（睡着、昏迷、停机）。</summary>
        public static bool IsPawnDormant(Pawn pawn)
        {
            if (pawn == null)
                return false;
            if (pawn.canBeDormant != null && !pawn.canBeDormant.Awake)
                return true;
            return !pawn.Awake();
        }

        /// <summary>指定格是否落在休眠敌人 R 格或房间级触发器禁区内。</summary>
        public static bool IsForbiddenByDormant(IntVec3 cell, Map map, BurialGateState state)
        {
            if (state == null)
                return false;

            for (int i = 0; i < state.dormantEnemies.Count; i++)
            {
                Thing thing = state.dormantEnemies[i];
                if (thing != null && !thing.Destroyed && thing.Spawned
                    && cell.DistanceTo(thing.Position) <= state.radius)
                    return true;
            }

            for (int i = 0; i < state.triggerRooms.Count; i++)
            {
                Room room = state.triggerRooms[i];
                if (room == null)
                    continue;
                if (room.ContainsCell(cell))
                    return true;
                foreach (IntVec3 border in room.BorderCells)
                {
                    if (border == cell)
                        return true;
                }
            }

            return false;
        }

        /// <summary>在 Home 区域外、不压殖民地建筑、避开休眠敌人禁区且子女可到达的可用格放置坟墓蓝图候选。</summary>
        public static bool TryFindGraveCell(Map map, BurialGateState gate, Pawn worker, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            if (map == null)
                return false;

            bool Valid(IntVec3 c)
            {
                if (map.areaManager.Home[c])
                    return false;
                if (!c.Standable(map))
                    return false;
                if (IsForbiddenByDormant(c, map, gate))
                    return false;
                if (c.GetEdifice(map) != null)
                    return false;
                if (worker != null && !worker.CanReach(c, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn))
                    return false;
                AcceptanceReport report = GenConstruct.CanPlaceBlueprintAt(
                    ThingDefOf.Grave, c, Rot4.North, map, false, null, null, null, false, false, false);
                return report.Accepted;
            }

            if (CellFinder.TryFindRandomEdgeCellWith(Valid, map, 0f, out cell))
                return true;

            for (int i = 0; i < 400; i++)
            {
                IntVec3 random = CellFinder.RandomCell(map);
                if (Valid(random))
                {
                    cell = random;
                    return true;
                }
            }
            return false;
        }
    }
}
