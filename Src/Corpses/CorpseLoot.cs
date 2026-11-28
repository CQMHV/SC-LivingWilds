// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using Engine;
using Game;
using Game.NetWork;
using GameEntitySystem;
using TemplatesDatabase;

namespace LivingWilds;

public sealed class CorpseLoot : Component, IInventory
{
    private readonly List<(int Value, int Count)> _items = new();
    private CorpseDecay _decay = null!;
    private bool _capturing;
    private bool _scattering;
    private bool _scattered;

    internal IReadOnlyList<(int Value, int Count)> Items => _items.Where(item => item.Count > 0).ToArray();

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        base.Load(valuesDictionary, idToEntityMap);
        _decay = Entity.FindComponent<CorpseDecay>(true)!;
        _items.Clear();
        ValuesDictionary savedItems = valuesDictionary.GetValue("Items", new ValuesDictionary());
        foreach (object entry in savedItems.Values)
        {
            if (entry is not ValuesDictionary item)
                continue;

            int value = item.GetValue("Value", 0);
            int count = item.GetValue("Count", 0);
            if (value != 0 && count > 0)
                _items.Add((value, count));
        }
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        base.Save(valuesDictionary, entityToIdMap);
        ValuesDictionary savedItems = new();
        for (int index = 0; index < _items.Count; index++)
        {
            (int value, int count) = _items[index];
            if (count == 0)
                continue;

            ValuesDictionary item = new();
            item.SetValue("Value", value);
            item.SetValue("Count", count);
            savedItems.SetValue(index.ToString(CultureInfo.InvariantCulture), item);
        }
        valuesDictionary.SetValue("Items", savedItems);
    }

    internal bool TryCapture(ComponentPlayer player, Action publish)
    {
        if (CommonLib.WorkType == WorkType.Client || _capturing || Entity.IsAddedToProject || _items.Count != 0)
            return false;

        _capturing = true;
        List<Action> restore = new();
        try
        {
            foreach (IInventory? inventory in player.Entity.FindComponents<IInventory>())
            {
                if (inventory is null or ComponentCreativeInventory or ComponentFurnitureInventory)
                    continue;

                if (inventory is ComponentClothing clothing)
                    CaptureClothing(clothing, restore);
                else
                    CaptureInventory(inventory, restore);
            }

            publish();
            if (Entity.IsAddedToProject)
                return true;
        }
        catch (Exception exception)
        {
            Log.Warning($"[LivingWilds] Could not finish publishing corpse loot: {exception.Message}");
            // AddEntity marks the entity added before notifying subsystems.
            if (Entity.IsAddedToProject)
                return true;
        }
        finally
        {
            if (!Entity.IsAddedToProject)
            {
                for (int index = restore.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        restore[index]();
                    }
                    catch (Exception exception)
                    {
                        Log.Warning($"[LivingWilds] Could not restore a corpse loot slot: {exception.Message}");
                    }
                }
                _items.Clear();
            }
            _capturing = false;
        }
        return false;
    }

    internal bool TryScatter(Vector3 position)
    {
        if (CommonLib.WorkType == WorkType.Client || _capturing || _scattering || _scattered)
            return false;

        SubsystemPickables pickables = Project.FindSubsystem<SubsystemPickables>(true);
        _scattering = true;
        try
        {
            while (_items.Count != 0)
            {
                int index = _items.Count - 1;
                (int value, int count) = _items[index];
                if (count == 0)
                {
                    _items.RemoveAt(index);
                    continue;
                }

                int oldCount = pickables.Pickables.Count;
                try
                {
                    if (pickables.AddPickable(value, count, position, null, null) is null)
                        return false;
                }
                catch (Exception exception)
                {
                    Log.Warning($"[LivingWilds] Could not finish dropping a corpse loot stack: {exception.Message}");
                    // AddPickable can fail while queuing the network message after creating the item.
                    if (pickables.Pickables.Count != oldCount + 1)
                        return false;
                    Pickable created = pickables.Pickables[oldCount];
                    if (created.Value != value || created.Count != count || created.Position != position)
                        return false;
                }
                _items.RemoveAt(index);
            }
            _scattered = true;
            return true;
        }
        finally
        {
            _scattering = false;
        }
    }

    // The item scanner discovers inventories on entities. This one has no registered
    // inventory ID, visible slots, or network operations, so it cannot be opened for looting.
    Project IInventory.Project => Project;
    int IInventory.Id => -1;
    // The final slot lets the original scanner age a fresh raw-meat value along with the loot.
    // It belongs to the corpse's decay state and never enters the list of things it can drop.
    int IInventory.SlotsCount => _items.Count + 1;
    int IInventory.VisibleSlotsCount { get => 0; set { } }
    int IInventory.ActiveSlotIndex { get => -1; set { } }

    int IInventory.GetSlotValue(int slotIndex) => ReadSlot(slotIndex).Value;
    int IInventory.GetSlotCount(int slotIndex) => ReadSlot(slotIndex).Count;

    int IInventory.GetSlotCapacity(int slotIndex, int value) => CanModifyScannedSlot(slotIndex) && value != 0
        ? BlocksManager.Blocks[Terrain.ExtractContents(value)].GetMaxStacking(value)
        : 0;

    int IInventory.RemoveSlotItems(int slotIndex, int count)
    {
        if (!CanModifyScannedSlot(slotIndex) || count <= 0)
            return 0;

        (int value, int oldCount) = ReadSlot(slotIndex);
        int removed = Math.Min(count, oldCount);
        int remaining = oldCount - removed;
        // The native scanner replaces a stack by removing and adding at the same index.
        WriteSlot(slotIndex, value, remaining);
        return removed;
    }

    void IInventory.AddSlotItems(int slotIndex, int value, int count)
    {
        if (CanModifyScannedSlot(slotIndex) && value != 0 && count > 0 && ReadSlot(slotIndex).Count == 0)
            WriteSlot(slotIndex, value, count);
    }

    void IInventory.SetSlotValue(int slotIndex, object obj) { }
    void IInventory.OnSlotChange(int slotIndex) { }
    bool IInventory.AddNetSlotItems(int slotIndex, int value, int count) => false;
    int IInventory.RemoveNetSlotItems(int slotIndex, int count) => 0;
    int IInventory.GetSlotProcessCapacity(int slotIndex, int value) => 0;
    void IInventory.DropAllItems(Vector3 position) { }
    void IInventory.DropSlotItems(int slotIndex, Vector3 position, Vector3 velocity) { }

    void IInventory.ProcessSlotItems(IInventory sourceInventory, int sourceSlotIndex, int slotIndex,
        int value, int count, int processCount, out int processedValue, out int processedCount)
    {
        processedValue = value;
        processedCount = count;
    }

    private (int Value, int Count) ReadSlot(int slotIndex)
    {
        if ((uint)slotIndex < _items.Count)
            return _items[slotIndex];
        if (slotIndex == _items.Count && _decay.RotSampleValue != 0)
            return (_decay.RotSampleValue, 1);
        return default;
    }

    private void WriteSlot(int slotIndex, int value, int count)
    {
        if (slotIndex == _items.Count)
            _decay.RotSampleValue = count > 0 ? value : 0;
        else
            _items[slotIndex] = count > 0 ? (value, count) : default;
    }

    private bool CanModifyScannedSlot(int slotIndex) =>
        ((uint)slotIndex < _items.Count || (slotIndex == _items.Count && _decay.Stage == 0)) &&
        CommonLib.WorkType != WorkType.Client && Entity.IsAddedToProject && !_capturing && !_scattering && !_scattered;

    private void CaptureInventory(IInventory inventory, List<Action> restore)
    {
        ComponentCraftingTable? crafting = inventory as ComponentCraftingTable;
        if (crafting != null)
            restore.Add(crafting.UpdateCraftingResult);

        for (int index = 0; index < inventory.SlotsCount; index++)
        {
            // The output preview is computed from the physical items in the crafting grid.
            if (index == crafting?.ResultSlotIndex)
                continue;

            int value = inventory.GetSlotValue(index);
            int count = inventory.GetSlotCount(index);
            if (value == 0 || count <= 0)
                continue;

            int slot = index;
            List<FoodCohort>? cohorts = inventory is ComponentInventoryBase stock && FoodStackState.HasGroups(stock, slot)
                ? FoodStackState.Read(stock, slot)
                : null;
            restore.Add(() =>
            {
                if (cohorts is not null && inventory is ComponentInventoryBase groupedInventory)
                    FoodStackState.Write(groupedInventory, slot, cohorts);
                else
                    RestoreInventorySlot(inventory, slot, value, count);
            });
            if (inventory.RemoveSlotItems(index, count) != count || inventory.GetSlotCount(index) != 0)
                throw new InvalidOperationException($"Inventory slot {index} refused to release its full stack.");
            if (cohorts is not null)
                foreach (FoodCohort cohort in cohorts)
                    _items.Add((cohort.Value, cohort.Count));
            else
                _items.Add((value, count));
        }
    }

    private void CaptureClothing(ComponentClothing clothing, List<Action> restore)
    {
        int slotCount = ArmArmorSlot.GetSlotCount(clothing);
        for (int index = 0; index < slotCount; index++)
        {
            ClothingSlot slot = (ClothingSlot)index;
            int[] layers = clothing.GetClothes(slot).ToArray();
            if (layers.Length == 0)
                continue;

            restore.Add(() => SetClothingSlot(clothing, slot, layers));
            SetClothingSlot(clothing, slot, Array.Empty<int>());
            foreach (int value in layers)
                _items.Add((value, 1));
        }
    }

    private static void RestoreInventorySlot(IInventory inventory, int slot, int value, int count)
    {
        if (inventory is ComponentInventoryBase stockInventory)
        {
            stockInventory.SetSlotValue(slot, new ComponentInventoryBase.Slot { Value = value, Count = count });
            return;
        }

        int remaining = inventory.GetSlotCount(slot);
        if (remaining < count)
            inventory.AddSlotItems(slot, value, count - remaining);
    }

    private static void SetClothingSlot(ComponentClothing clothing, ClothingSlot slot, int[] layers)
    {
        clothing.SetClothes(slot, layers);
        clothing.OnSlotChange((int)slot);
    }
}
