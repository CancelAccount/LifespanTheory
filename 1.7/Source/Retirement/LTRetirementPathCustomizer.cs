using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Unity.Collections;
using UnityEngine;
using Verse;

namespace LifespanTheory
{
    /// <summary>
    /// D74 / D75：给休眠敌人 R 格与房间级触发器区域加寻路代价偏移（抬高而非禁止），
    /// 由 Patch_LTRetirementPathCustomizer 挂到养老成员的 PathRequest 上。
    /// </summary>
    public class LTRetirementPathCustomizer : PathRequest.IPathGridCustomizer
    {
        private const ushort AvoidOffset = 1000;

        private readonly Map map;
        private NativeArray<ushort> grid;
        private int lastBuildTick = -1;

        public LTRetirementPathCustomizer(Map map)
        {
            this.map = map;
            grid = new NativeArray<ushort>(map.cellIndices.NumGridCells, Allocator.Persistent,
                NativeArrayOptions.ClearMemory);
        }

        public NativeArray<ushort> GetOffsetGrid()
        {
            EnsureUpToDate();
            return grid;
        }

        /// <summary>每 250 tick 最多重建一次偏移网格，与任务轮询同频。</summary>
        private void EnsureUpToDate()
        {
            int now = Find.TickManager.TicksGame;
            if (lastBuildTick >= 0 && now - lastBuildTick < GenTicks.TickRareInterval)
                return;
            lastBuildTick = now;

            for (int i = 0; i < grid.Length; i++)
                grid[i] = 0;

            LTRetirementUtility.GateState gate = LTRetirementUtility.ScanGate(map);
            if (gate.dormantEnemies.Count == 0 && gate.triggerRooms.Count == 0)
                return;

            float radius = gate.radius;
            int cellRadius = Mathf.CeilToInt(radius);
            for (int i = 0; i < gate.dormantEnemies.Count; i++)
            {
                Thing thing = gate.dormantEnemies[i];
                if (thing == null || thing.Destroyed || !thing.Spawned)
                    continue;

                IntVec3 center = thing.Position;
                int minX = Mathf.Max(0, center.x - cellRadius);
                int maxX = Mathf.Min(map.Size.x - 1, center.x + cellRadius);
                int minZ = Mathf.Max(0, center.z - cellRadius);
                int maxZ = Mathf.Min(map.Size.z - 1, center.z + cellRadius);
                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        IntVec3 c = new IntVec3(x, 0, z);
                        if (c.DistanceTo(center) <= radius)
                            grid[map.cellIndices.CellToIndex(c)] = AvoidOffset;
                    }
                }
            }

            for (int i = 0; i < gate.triggerRooms.Count; i++)
            {
                Room room = gate.triggerRooms[i];
                if (room == null)
                    continue;
                foreach (IntVec3 c in room.Cells)
                {
                    if (c.InBounds(map))
                        grid[map.cellIndices.CellToIndex(c)] = AvoidOffset;
                }
                foreach (IntVec3 c in room.BorderCells)
                {
                    if (c.InBounds(map))
                        grid[map.cellIndices.CellToIndex(c)] = AvoidOffset;
                }
            }
        }
    }

    /// <summary>把养老门控路径偏移挂到任务成员的路径请求上（仅离开 / 送葬阶段）。</summary>
    [HarmonyPatch(typeof(PathFinder), nameof(PathFinder.PushRequest))]
    public static class Patch_LTRetirementPathCustomizer
    {
        private static readonly Dictionary<Map, LTRetirementPathCustomizer> Cache =
            new Dictionary<Map, LTRetirementPathCustomizer>();

        public static void Prefix(PathRequest request)
        {
            if (request == null || request.pawn == null || request.customizer != null)
                return;

            Pawn pawn = request.pawn;
            Map? map = pawn.Map;
            if (map == null)
                return;
            if (!pawn.IsQuestLodger())
                return;

            LTRetirementQuestPart? part = LTRetirementUtility.FindActivePartForPawn(pawn);
            if (part == null || part.settled || !part.arrived)
                return;
            if (!part.leaveAuthorized && !part.burialPending)
                return;
            if (part.mapParent?.Map != map)
                return;

            if (!Cache.TryGetValue(map, out LTRetirementPathCustomizer? customizer))
            {
                customizer = new LTRetirementPathCustomizer(map);
                Cache[map] = customizer;
            }
            request.customizer = customizer;
        }
    }
}
