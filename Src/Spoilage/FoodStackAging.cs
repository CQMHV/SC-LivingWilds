// SPDX-License-Identifier: AGPL-3.0-only

using Game;
using GameEntitySystem;

namespace LivingWilds;

internal static class FoodStackAging
{
    private static readonly HashSet<ComponentInventoryBase> Pending = new();
    private static bool _separating;

    internal static void Age(ComponentInventoryBase inventory, int slot, long progress)
    {
        List<FoodCohort> original = FoodStackState.Read(inventory, slot);
        if (original.Count == 0)
            return;

        List<FoodCohort> advanced = new(original.Count);
        foreach (FoodCohort cohort in original)
        {
            int value = RotValue.Advance(cohort.Value, progress);
            if (value != 0)
                advanced.Add(new FoodCohort(value, cohort.Count));
        }

        FoodStackState.Write(inventory, slot, advanced);
        if (inventory is ComponentFurnace furnace)
            furnace.m_updateSmeltingRecipe = true;
        if (inventory is ComponentCraftingTable table && slot != table.ResultSlotIndex && slot != table.RemainsSlotIndex)
            table.UpdateCraftingResult();
        if (!FoodStackState.IsUniform(advanced))
            Queue(inventory);
    }

    internal static void Queue(ComponentInventoryBase inventory)
    {
        if (!_separating && FoodStackState.HasGroupedSlots(inventory))
            Pending.Add(inventory);
    }

    internal static void SeparateReady(Project project)
    {
        if (Pending.Count == 0)
            return;

        ComponentInventoryBase[] work = Pending.ToArray();
        Pending.Clear();
        _separating = true;
        try
        {
            foreach (ComponentInventoryBase inventory in work)
                if (inventory.Project == project && inventory.Entity.IsAddedToProject &&
                    inventory is not (ComponentFurnace or ComponentCraftingTable))
                    SeparateInventory(inventory);
        }
        finally
        {
            _separating = false;
        }
    }

    internal static void Forget(Project project) => Pending.RemoveWhere(inventory => inventory.Project == project);

    private static void SeparateInventory(ComponentInventoryBase inventory)
    {
        for (int slot = 0; slot < inventory.SlotsCount; slot++)
        {
            if (!FoodStackState.HasGroups(inventory, slot))
                continue;

            List<FoodCohort> cohorts = FoodStackState.Read(inventory, slot);
            while (!FoodStackState.IsUniform(cohorts))
            {
                int value = cohorts[0].Value;
                int oldestStageCount = cohorts.TakeWhile(cohort => cohort.Value == value ||
                    FoodStackState.SameStage(cohort.Value, value)).Sum(cohort => cohort.Count);
                int target = FindEmptySlot(inventory, value);
                if (target < 0)
                    break;

                int capacity = inventory.GetSlotCapacity(target, value);
                List<FoodCohort> moved = FoodStackState.Take(cohorts, Math.Min(capacity, oldestStageCount),
                    out List<FoodCohort> remaining);
                FoodStackState.Write(inventory, target, moved);
                FoodStackState.Write(inventory, slot, remaining);
                cohorts = remaining;
            }
        }
    }

    private static int FindEmptySlot(ComponentInventoryBase inventory, int value)
    {
        for (int slot = 0; slot < inventory.SlotsCount; slot++)
            if (inventory.GetSlotCount(slot) == 0 && inventory.GetSlotCapacity(slot, value) > 0)
                return slot;
        return -1;
    }
}
