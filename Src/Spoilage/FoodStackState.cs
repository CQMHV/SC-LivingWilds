// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Runtime.CompilerServices;
using Game;
using Game.NetWork;
using TemplatesDatabase;

namespace LivingWilds;

internal readonly record struct FoodCohort(int Value, int Count);

internal static class FoodStackState
{
    private const string SaveKey = "LivingWildsFoodCohorts";
    private static readonly ConditionalWeakTable<ComponentInventoryBase, InventoryState> Inventories = new();

    private sealed class InventoryState
    {
        internal readonly Dictionary<int, Stack> Stacks = new();
        internal int WriteDepth;
    }

    private sealed record Stack(List<FoodCohort> Cohorts, int Count);

    internal static List<FoodCohort> Read(ComponentInventoryBase inventory, int slot)
    {
        if ((uint)slot >= (uint)inventory.m_slots.Count)
            return [];

        ComponentInventoryBase.Slot native = inventory.m_slots[slot];
        if (Inventories.TryGetValue(inventory, out InventoryState? state) &&
            Reconcile(state, native, slot) is Stack stack)
            return new List<FoodCohort>(stack.Cohorts);

        return native.Value != 0 && native.Count > 0 ? [new FoodCohort(native.Value, native.Count)] : [];
    }

    internal static void Write(ComponentInventoryBase inventory, int slot, IReadOnlyList<FoodCohort> cohorts, bool notify = true)
    {
        ComponentInventoryBase.Slot native = inventory.m_slots[slot];
        List<FoodCohort> compact = new(cohorts.Count);
        foreach (FoodCohort cohort in cohorts)
            Add(cohort, compact);

        int total = compact.Sum(cohort => cohort.Count);
        int representative = compact.Count == 0 ? 0 : compact[0].Value;
        InventoryState state = Inventories.GetValue(inventory, static _ => new InventoryState());
        bool changed = native.Value != representative || native.Count != total;
        if (!changed && notify && CommonLib.WorkType == WorkType.Server)
        {
            bool wasMixed = state.Stacks.TryGetValue(slot, out Stack? previous) && FoodStackIconSync.HasBothStages(previous.Cohorts);
            if (wasMixed != FoodStackIconSync.HasBothStages(compact))
                SubsystemInventories.pushSyncItem(inventory, slot);
        }

        Store(state, slot, compact, total);
        if (!changed)
            return;

        native.Value = representative;
        native.Count = total;
        if (notify)
        {
            state.WriteDepth++;
            try
            {
                inventory.OnSlotChange(slot);
            }
            finally
            {
                state.WriteDepth--;
            }
        }
    }

    internal static bool IsWriting(ComponentInventoryBase inventory) =>
        Inventories.TryGetValue(inventory, out InventoryState? state) && state.WriteDepth != 0;

    internal static bool HasGroups(ComponentInventoryBase inventory, int slot) =>
        Inventories.TryGetValue(inventory, out InventoryState? state) && state.Stacks.ContainsKey(slot);

    internal static bool HasGroupedSlots(ComponentInventoryBase inventory) =>
        Inventories.TryGetValue(inventory, out InventoryState? state) && state.Stacks.Count != 0;

    internal static bool HasMixedStages(ComponentInventoryBase inventory, int slot) =>
        Inventories.TryGetValue(inventory, out InventoryState? state) && state.Stacks.Count != 0 &&
        Reconcile(state, inventory.m_slots[slot], slot) is { } stack && FoodStackIconSync.HasBothStages(stack.Cohorts);

    internal static void Reconcile(ComponentInventoryBase inventory, int slot)
    {
        if (Inventories.TryGetValue(inventory, out InventoryState? state) && state.WriteDepth == 0 &&
            (uint)slot < (uint)inventory.m_slots.Count)
            Reconcile(state, inventory.m_slots[slot], slot);
    }

    private static Stack? Reconcile(InventoryState state, ComponentInventoryBase.Slot native, int slot)
    {
        if (!state.Stacks.TryGetValue(slot, out Stack? stack))
            return null;

        if (native.Count <= 0 || native.Value != stack.Cohorts[0].Value)
        {
            state.Stacks.Remove(slot);
            return null;
        }

        int change = native.Count - stack.Count;
        if (change == 0)
            return stack;

        if (change < 0)
        {
            // The furnace and crafting table can reduce native ingredient counts directly.
            Take(stack.Cohorts, -change, out List<FoodCohort> remaining);
            native.Value = remaining[0].Value;
            return Store(state, slot, remaining, native.Count);
        }

        FoodCohort first = stack.Cohorts[0];
        stack.Cohorts[0] = first with { Count = first.Count + change };
        return Store(state, slot, stack.Cohorts, native.Count);
    }

    internal static List<FoodCohort> Take(IReadOnlyList<FoodCohort> cohorts, int count, out List<FoodCohort> remaining)
    {
        List<FoodCohort> taken = new();
        remaining = new List<FoodCohort>(cohorts.Count);
        count = Math.Max(count, 0);
        foreach (FoodCohort cohort in cohorts)
        {
            int take = Math.Min(count, cohort.Count);
            if (take > 0)
                taken.Add(cohort with { Count = take });
            if (take < cohort.Count)
                remaining.Add(cohort with { Count = cohort.Count - take });
            count -= take;
        }
        return taken;
    }

    internal static void MergeOrAppend(List<FoodCohort> cohorts, IEnumerable<FoodCohort> added)
    {
        foreach (FoodCohort cohort in added)
            Add(cohort, cohorts);

        if (cohorts.Count > 1 && IsUniform(cohorts))
        {
            FoodCohort[] oldestFirst = cohorts.OrderByDescending(cohort => RotValue.GetProgressUnits(cohort.Value)).ToArray();
            cohorts.Clear();
            cohorts.AddRange(oldestFirst);
        }
    }

    internal static bool SameStage(int value, int other)
    {
        int key = RotValue.GetStackKey(value);
        return key != 0 && key == RotValue.GetStackKey(other);
    }

    internal static bool IsUniform(IReadOnlyList<FoodCohort> cohorts)
    {
        if (cohorts.Count < 2)
            return true;

        int first = cohorts[0].Value;
        for (int index = 1; index < cohorts.Count; index++)
            if (cohorts[index].Value != first && !SameStage(first, cohorts[index].Value))
                return false;
        return true;
    }

    private static void Add(FoodCohort cohort, List<FoodCohort> cohorts)
    {
        if (cohort.Value == 0 || cohort.Count <= 0)
            return;

        for (int index = 0; index < cohorts.Count; index++)
        {
            FoodCohort existing = cohorts[index];
            if (existing.Value == cohort.Value)
            {
                cohorts[index] = existing with { Count = checked(existing.Count + cohort.Count) };
                return;
            }
        }
        cohorts.Add(cohort);
    }

    private static Stack? Store(InventoryState state, int slot, List<FoodCohort> cohorts, int count)
    {
        if (cohorts.Count <= 1)
        {
            state.Stacks.Remove(slot);
            return null;
        }

        Stack stack = new(cohorts, count);
        state.Stacks[slot] = stack;
        return stack;
    }

    internal static void Load(ComponentInventoryBase __instance, ValuesDictionary valuesDictionary)
    {
        bool remote = CommonLib.WorkType == WorkType.Client;
        if (remote)
            FoodStackIconSync.Clear(__instance);
        if (Inventories.TryGetValue(__instance, out InventoryState? state))
            state.Stacks.Clear();
        if (!valuesDictionary.ContainsKey(SaveKey) || valuesDictionary[SaveKey] is not ValuesDictionary saved)
            return;

        foreach ((string key, object entry) in saved)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ||
                (uint)slot >= (uint)__instance.m_slots.Count || entry is not ValuesDictionary stored)
                continue;

            ComponentInventoryBase.Slot native = __instance.m_slots[slot];
            if (stored.Count < 2 || stored.Count > native.Count)
                continue;

            List<FoodCohort> cohorts = new(stored.Count);
            long total = 0;
            for (int index = 0; index < stored.Count; index++)
            {
                string name = index.ToString(CultureInfo.InvariantCulture);
                if (!stored.ContainsKey(name) || stored[name] is not ValuesDictionary item ||
                    !item.ContainsKey("Value") || item["Value"] is not int value || value == 0 ||
                    !item.ContainsKey("Count") || item["Count"] is not int count || count <= 0)
                    break;

                total += count;
                if (total > native.Count)
                    break;
                Add(new FoodCohort(value, count), cohorts);
                if (index == stored.Count - 1 && total == native.Count && cohorts[0].Value == native.Value)
                {
                    if (remote)
                        FoodStackIconSync.Load(__instance, slot, cohorts);
                    else
                    {
                        state ??= Inventories.GetValue(__instance, static _ => new InventoryState());
                        Store(state, slot, cohorts, native.Count);
                    }
                }
            }
        }
    }

    internal static void Save(ComponentInventoryBase __instance, ValuesDictionary valuesDictionary)
    {
        if (!Inventories.TryGetValue(__instance, out InventoryState? state))
            return;

        ValuesDictionary saved = new();
        ValuesDictionary nativeSlots = valuesDictionary.GetValue<ValuesDictionary>("Slots");
        foreach (int slot in state.Stacks.Keys.ToArray())
        {
            if ((uint)slot >= (uint)__instance.m_slots.Count)
                continue;

            ComponentInventoryBase.Slot native = __instance.m_slots[slot];
            Stack? stack = Reconcile(state, native, slot);
            string key = slot.ToString(CultureInfo.InvariantCulture);
            if (native.Count > 0 && nativeSlots.ContainsKey("Slot" + key))
                nativeSlots.GetValue<ValuesDictionary>("Slot" + key).SetValue("Contents", native.Value);
            if (stack is null)
                continue;

            ValuesDictionary stored = new();
            for (int index = 0; index < stack.Cohorts.Count; index++)
            {
                FoodCohort cohort = stack.Cohorts[index];
                ValuesDictionary item = new();
                item.SetValue("Value", cohort.Value);
                item.SetValue("Count", cohort.Count);
                stored.SetValue(index.ToString(CultureInfo.InvariantCulture), item);
            }
            saved.SetValue(key, stored);
        }
        if (saved.Count != 0 || valuesDictionary.ContainsKey(SaveKey))
            valuesDictionary.SetValue(SaveKey, saved);
    }
}
