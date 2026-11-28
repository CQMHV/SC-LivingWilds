// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using GameEntitySystem;

namespace LivingWilds;

internal sealed class RotTemperature(Terrain terrain)
{
    internal const int ColdUnits = 3;
    internal const int NormalUnits = 4;
    internal const int HotUnits = 6;

    private const int ColdThreshold = 5;
    private const int HotThreshold = 12;
    private readonly Dictionary<Point3, int> _ratesByCell = new();

    internal int ForItem(ScannedItemData item)
    {
        return item.Container switch
        {
            WorldItem itemOnGround => At(Terrain.ToCell(itemOnGround.Position)),
            Component inventory => InEntity(inventory.Entity),
            IMovingBlockSet movingBlocks => InMovingBlock(movingBlocks, item.IndexInContainer),
            _ => NormalUnits,
        };
    }

    internal int At(Point3 cell)
    {
        if (_ratesByCell.TryGetValue(cell, out int units))
            return units;

        units = ReadUnits(cell);
        _ratesByCell.Add(cell, units);
        return units;
    }

    private int ReadUnits(Point3 cell)
    {
        // An unloaded column has no climate data yet. Its default zero is not a cold biome.
        if (terrain.GetChunkAtCell(cell.X, cell.Z) is not { State: > TerrainChunkState.InvalidContents4 })
            return NormalUnits;

        int temperature = terrain.GetSeasonalTemperature(cell.X, cell.Z)
            + SubsystemWeather.GetTemperatureAdjustmentAtHeight(cell.Y);
        return temperature switch
        {
            <= ColdThreshold => ColdUnits,
            >= HotThreshold => HotUnits,
            _ => NormalUnits,
        };
    }

    private int InEntity(Entity entity)
    {
        if (entity.FindComponent<ComponentBlockEntity>() is { } block)
            return At(block.Coordinates);

        var frame = entity.FindComponent<ComponentBody>() ?? entity.FindComponent<ComponentFrame>();
        return frame is null ? NormalUnits : At(Terrain.ToCell(frame.Position));
    }

    private int InMovingBlock(IMovingBlockSet movingBlocks, int index)
    {
        var blocks = movingBlocks.Blocks;
        if ((uint)index >= (uint)blocks.Count)
            return NormalUnits;

        Point3 cell = Terrain.ToCell(movingBlocks.Position) + blocks[index].Offset;
        return At(cell);
    }
}
