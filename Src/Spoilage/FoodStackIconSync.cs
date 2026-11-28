// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using Game;
using Game.NetWork;

namespace LivingWilds;

internal readonly record struct FoodStackIconSlot(int InventoryId, ushort EntityId, int Index, int Value, int Count);

internal static class FoodStackIconSync
{
    private static readonly ConditionalWeakTable<ComponentInventoryBase, Dictionary<int, FoodStackIconSlot>> RemoteSlots = new();

    internal static bool IsMixed(ComponentInventoryBase inventory, int slot)
    {
        if ((uint)slot >= (uint)inventory.SlotsCount)
            return false;

        if (CommonLib.WorkType != WorkType.Client)
            return FoodStackState.HasMixedStages(inventory, slot);

        return RemoteSlots.TryGetValue(inventory, out var slots) && slots.TryGetValue(slot, out var icon) &&
            inventory.GetSlotValue(slot) == icon.Value && inventory.GetSlotCount(slot) == icon.Count;
    }

    internal static bool HasBothStages(IReadOnlyList<FoodCohort> cohorts)
    {
        if (cohorts.Count < 2)
            return false;

        bool gray = false;
        bool brown = false;
        foreach (FoodCohort cohort in cohorts)
        {
            Block block = BlocksManager.Blocks[Terrain.ExtractContents(cohort.Value)];
            if (block.GetRotPeriod(cohort.Value) <= 0)
                continue;

            bool spoiled = block.GetDamage(cohort.Value) > 0;
            gray |= !spoiled;
            brown |= spoiled;
            if (gray && brown)
                return true;
        }
        return false;
    }

    internal static void Clear(ComponentInventoryBase inventory) => RemoteSlots.Remove(inventory);

    internal static void Clear(ComponentInventoryBase inventory, int index)
    {
        if (RemoteSlots.TryGetValue(inventory, out var slots))
            slots.Remove(index);
    }

    internal static void Load(ComponentInventoryBase inventory, int index, IReadOnlyList<FoodCohort> cohorts)
    {
        if (HasBothStages(cohorts))
            Remember(inventory, Snapshot(inventory, index));
    }

    internal static void BeforeFlush(Dictionary<IInventory, List<int>> ___syncItems, out List<FoodStackIconSlot>? __state)
    {
        __state = null;
        if (CommonLib.WorkType != WorkType.Server || CommonLib.Net is null)
            return;

        foreach ((IInventory candidate, List<int> indices) in ___syncItems)
        {
            if (candidate is not ComponentInventoryBase inventory || !FoodStackState.HasGroupedSlots(inventory) ||
                !inventory.Entity.IsAddedToProject || !ReferenceEquals(inventory,
                    inventory.Project.FindSubsystem<SubsystemInventories>(true).GetInventoryById(inventory.Id)))
                continue;

            foreach (int index in indices)
                if (IsMixed(inventory, index))
                    (__state ??= []).Add(Snapshot(inventory, index));
        }
    }

    internal static void AfterFlush(List<FoodStackIconSlot>? __state)
    {
        if (__state is null || CommonLib.Net is not { } node)
            return;

        // The stock slot packet is already queued. Its update clears any previous icon state.
        foreach (FoodStackIconSlot icon in __state)
            node.QueuePackage(LivingWildsMessage.MixedFoodIcon(icon));
    }

    internal static void Receive(ProjectNet project, FoodStackIconSlot icon)
    {
        if (project.FindSubsystem<SubsystemInventories>(true).GetInventoryById(icon.InventoryId) is ComponentInventoryBase inventory &&
            inventory.Entity.EntityId == icon.EntityId && inventory.Entity.IsAddedToProject &&
            (uint)icon.Index < (uint)inventory.SlotsCount && icon.Count > 0 &&
            inventory.GetSlotValue(icon.Index) == icon.Value && inventory.GetSlotCount(icon.Index) == icon.Count)
            Remember(inventory, icon);
    }

    private static FoodStackIconSlot Snapshot(ComponentInventoryBase inventory, int index) =>
        new(inventory.Id, inventory.Entity.EntityId, index, inventory.GetSlotValue(index), inventory.GetSlotCount(index));

    private static void Remember(ComponentInventoryBase inventory, FoodStackIconSlot icon) =>
        RemoteSlots.GetValue(inventory, static _ => new())[icon.Index] = icon;
}
