// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using Engine;
using Game;
using Game.NetWork;

namespace LivingWilds;

internal static class TerrainRot
{
    private static readonly ConditionalWeakTable<SubsystemTerrain, HashSet<Point3>> Cells = new();

    // The native terrain scanner discovers eligible cells already stored in a chunk.
    internal static bool OnPoll(SubsystemRotBlockBehavior __instance, int value, int x, int y, int z)
    {
        if (CommonLib.WorkType != WorkType.Client && __instance.m_isRotEnabled && IsRottingBlock(value))
            Cells.GetOrCreateValue(__instance.SubsystemTerrain).Add(new Point3(x, y, z));
        return false;
    }

    // Normal placements and block changes can be recorded before the next terrain poll.
    internal static void OnCellChanged(SubsystemTerrain __instance, int x, int y, int z, int value)
    {
        if (CommonLib.WorkType == WorkType.Client)
            return;

        var cell = new Point3(x, y, z);
        Cells.TryGetValue(__instance, out var cells);
        if (!IsRottingBlock(value) && cells?.Contains(cell) != true)
            return;

        int actualValue = __instance.Terrain.GetCellValue(x, y, z);
        if (IsRottingBlock(actualValue) &&
            __instance.Project.FindSubsystem<SubsystemBlocksScanner>(false) is { } scanner &&
            scanner.m_pollableBehaviorsByContents[Terrain.ExtractContents(actualValue)]
                .Any(behavior => behavior is SubsystemRotBlockBehavior { m_isRotEnabled: true }))
        {
            (cells ?? Cells.GetOrCreateValue(__instance)).Add(cell);
        }
        else
        {
            cells?.Remove(cell);
        }
    }

    internal static void Advance(SubsystemRotBlockBehavior behavior, int checks, RotTemperature temperature)
    {
        SubsystemTerrain subsystemTerrain = behavior.SubsystemTerrain;
        if (!Cells.TryGetValue(subsystemTerrain, out var cells))
            return;

        Terrain terrain = subsystemTerrain.Terrain;
        // A successful ChangeCell can call OnCellChanged and mutate the set.
        foreach (Point3 cell in cells.ToArray())
        {
            if (terrain.GetChunkAtCell(cell.X, cell.Z) is not { } chunk)
            {
                cells.Remove(cell);
                continue;
            }
            if (chunk.State <= TerrainChunkState.InvalidContents4)
                continue;

            int value = terrain.GetCellValue(cell.X, cell.Y, cell.Z);
            if (!IsRottingBlock(value))
            {
                cells.Remove(cell);
                continue;
            }

            int nextValue = RotValue.Advance(value, (long)temperature.At(cell) * checks);
            if (nextValue != value)
                subsystemTerrain.ChangeCell(cell.X, cell.Y, cell.Z, nextValue);
        }
    }

    internal static void KeepRotInPumpkinDrops(int oldValue, List<BlockDropValue> dropValues)
    {
        int data = Terrain.ExtractData(oldValue);
        if (!BasePumpkinBlock.GetIsDead(data) || BasePumpkinBlock.GetSize(data) < 1 || dropValues.Count == 0)
            return;

        // The original pumpkin method appends one drop, rebuilding its data from size and old damage.
        int index = dropValues.Count - 1;
        BlockDropValue drop = dropValues[index];
        if (Terrain.ExtractContents(drop.Value) == Terrain.ExtractContents(oldValue))
        {
            drop.Value = Terrain.ReplaceData(drop.Value, data);
            dropValues[index] = drop;
        }
    }

    private static bool IsRottingBlock(int value)
    {
        int contents = Terrain.ExtractContents(value);
        return contents != AirBlock.Index && BlocksManager.Blocks[contents] is { } block &&
            block.IsPlaceable_(value) && block.GetRotPeriod(value) > 0;
    }
}
