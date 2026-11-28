// SPDX-License-Identifier: AGPL-3.0-only

using Engine.Serialization;
using Game;
using GameEntitySystem;
using TemplatesDatabase;

namespace LivingWilds;

public sealed class DrinkClothing : ComponentClothing
{
    private const string ArmsKey = "Arms";

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        m_clothes[ArmArmorSlot.Arms] = [];
        base.Load(valuesDictionary, idToEntityMap);
        ValuesDictionary clothes = valuesDictionary.GetValue<ValuesDictionary>("Clothes");
        SetClothesInitial(ArmArmorSlot.Arms,
            HumanReadableConverter.ValuesListFromString<int>(';', clothes.GetValue(ArmsKey, string.Empty)));
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        base.Save(valuesDictionary, entityToIdMap);
        ValuesDictionary clothes = valuesDictionary.GetValue<ValuesDictionary>("Clothes");
        clothes.SetValue(ArmsKey, HumanReadableConverter.ValuesListToString(';', GetClothes(ArmArmorSlot.Arms).ToArray()));
    }

    public override int GetSlotProcessCapacity(int slotIndex, int value)
    {
        Block block = BlocksManager.Blocks[Terrain.ExtractContents(value)];
        bool armArmor = ArmArmorSlot.IsArmArmor(block, value);
        if (slotIndex == (int)ArmArmorSlot.Arms)
            return armArmor && GetSlotCount(slotIndex) == 0 ? 1 : 0;
        if (armArmor)
            return 0;

        return Consumables.Resolve(value, block).IsEdible ? 1 : base.GetSlotProcessCapacity(slotIndex, value);
    }

    public override void ProcessSlotItems(IInventory sourceInventory, int sourceSlotIndex, int slotIndex,
        int value, int count, int processCount, out int processedValue, out int processedCount)
    {
        Block block = BlocksManager.Blocks[Terrain.ExtractContents(value)];
        bool armArmor = ArmArmorSlot.IsArmArmor(block, value);
        if (slotIndex == (int)ArmArmorSlot.Arms || armArmor)
        {
            if (slotIndex == (int)ArmArmorSlot.Arms && armArmor && GetSlotCount(slotIndex) == 0 && processCount == 1)
                base.ProcessSlotItems(sourceInventory, sourceSlotIndex, slotIndex, value, count, processCount,
                    out processedValue, out processedCount);
            else
            {
                processedValue = value;
                processedCount = processCount;
            }
            return;
        }

        Consumable item = Consumables.Resolve(value, block);
        if (!item.IsEdible)
        {
            base.ProcessSlotItems(sourceInventory, sourceSlotIndex, slotIndex, value, count, processCount,
                out processedValue, out processedCount);
            return;
        }

        // The original drag processing has already removed the input and will return our output.
        processedValue = value;
        processedCount = processCount;
        if (processCount != 1 || LivingWildsLoader.World is not { IsAuthoritative: true } world ||
            world.Project != m_componentPlayer.Entity.Project)
            return;

        ModsManager.HookAction("ClothingProcessSlotItems",
            mod => mod.ClothingProcessSlotItems(m_componentPlayer, block, slotIndex, value, count));

        bool returnsBucket = block is BucketBlock;
        if (returnsBucket && sourceInventory.GetSlotCount(sourceSlotIndex) != 0)
        {
            if (item.WaterBucket)
                world.ReportConsumption(m_componentPlayer, DrinkResult.SplitStack);
            return;
        }

        if (!Consumption.TryEat(world, m_componentPlayer, value, item))
            return;

        if (returnsBucket)
        {
            int emptyBucket = block is WoodenBucketItem ? WoodenBucketBlock.Index : EmptyBucketBlock.Index;
            // Spoilage belongs to the contents and should not carry over to the empty bucket.
            int bucketValue = block.DefaultRotPeriod > 0 ? block.SetDamage(value, 0) : value;
            processedValue = Terrain.MakeBlockValue(emptyBucket, 0, Terrain.ExtractData(bucketValue));
            processedCount = 1;
        }
        else
        {
            processedValue = 0;
            processedCount = 0;
        }
    }
}
