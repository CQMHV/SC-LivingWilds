// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using Game.NetWork;
using HarmonyLib;
using TemplatesDatabase;

namespace LivingWilds;

internal static class FoodStackHooks
{
    private const string PatchOwner = "LivingWilds.FoodStacks";
    [ThreadStatic]
    private static Transfer? _transfer;
    private static bool _installed;
    private static bool Authority => CommonLib.WorkType != WorkType.Client;

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not install food stacking: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 食物分组堆叠加载失败。");
        }
    }

    internal static void Uninstall()
    {
        if (_installed)
            RemovePatches();
        _installed = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPatches()
    {
        var harmony = new Harmony(PatchOwner);
        Type inventory = typeof(ComponentInventoryBase);
        Type widget = typeof(InventorySlotWidget);
        Patch(inventory, nameof(ComponentInventoryBase.AddNetSlotItems), nameof(Add));
        Patch(inventory, nameof(ComponentInventoryBase.RemoveNetSlotItems), nameof(Remove));
        Patch(inventory, nameof(ComponentInventoryBase.OnSlotChange), nameof(OnSlotChange));
        Patch(inventory, nameof(ComponentInventoryBase.SetSlotValue), after: nameof(OnNativeValue));
        Patch(inventory, nameof(ComponentInventoryBase.Load), after: nameof(Load));
        Patch(inventory, nameof(ComponentInventoryBase.Save), after: nameof(Save));
        Patch(inventory, "FindAcquireSlotForItem", nameof(FindAcquireSlot));
        Patch(inventory, nameof(ComponentInventoryBase.DropSlotItems), nameof(DropInventorySlot));
        Patch(typeof(ComponentPlayer), "DoDrop", nameof(DropActiveSlot));
        Patch(widget, nameof(InventorySlotWidget.HandleMoveItem), nameof(BeginMove), finish: nameof(EndTransfer));
        Patch(widget, nameof(InventorySlotWidget.HandleDragDrop), nameof(BeginDrag), finish: nameof(EndTransfer));
        FoodStackRecipes.Install(harmony);

        void Patch(Type target, string method, string? before = null, string? after = null, string? finish = null)
        {
            MethodInfo original = AccessTools.Method(target, method) ?? throw new MissingMethodException(target.FullName, method);
            harmony.Patch(original, prefix: GetHook(before), postfix: GetHook(after), finalizer: GetHook(finish));
        }

        static HarmonyMethod? GetHook(string? name) => name is null ? null :
            new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FoodStackHooks), name));
    }

    private static bool Add(ComponentInventoryBase __instance, int slotIndex, int value, int count, ref bool __result)
    {
        if (!Authority || count <= 0 || !ValidSlot(__instance, slotIndex))
            return true;

        Transfer.Batch? batch = _transfer?.FindIncoming(__instance, slotIndex, value, count);
        int representative = __instance.GetSlotValue(slotIndex);
        if (batch is null && !FoodStackState.SameStage(representative, value))
            return true;

        if (batch is null && representative == value && !FoodStackState.HasGroups(__instance, slotIndex))
            return true;

        List<FoodCohort> destination = FoodStackState.Read(__instance, slotIndex);
        int occupied = destination.Sum(cohort => cohort.Count);
        bool returning = batch?.ReturnsTo(__instance, slotIndex) == true;
        if (count > __instance.GetSlotCapacity(slotIndex, value) - occupied ||
            (occupied > 0 && !returning && (!FoodStackState.IsUniform(destination) ||
                !FoodStackState.SameStage(destination[0].Value, value))))
        {
            __result = false;
            return false;
        }

        List<FoodCohort> incoming = batch?.Claim(count) ?? [new FoodCohort(value, count)];
        if (returning && occupied > 0 && (!FoodStackState.IsUniform(destination) ||
            !FoodStackState.SameStage(destination[0].Value, value)))
        {
            incoming.AddRange(destination);
            destination = incoming;
        }
        else
        {
            FoodStackState.MergeOrAppend(destination, incoming);
        }
        FoodStackState.Write(__instance, slotIndex, destination, notify: false);
        FoodStackAging.Queue(__instance);
        __result = true;
        return false;
    }

    private static bool Remove(ComponentInventoryBase __instance, int slotIndex, int count, ref int __result)
    {
        if (!Authority || count <= 0 || !ValidSlot(__instance, slotIndex) ||
            !FoodStackState.HasGroups(__instance, slotIndex))
            return true;

        List<FoodCohort> before = FoodStackState.Read(__instance, slotIndex);
        List<FoodCohort> removed = FoodStackState.Take(before, count, out List<FoodCohort> remaining);
        if (removed.Count > 0)
            _transfer?.Record(__instance, slotIndex, before[0].Value, removed);
        FoodStackState.Write(__instance, slotIndex, remaining, notify: false);
        FoodStackAging.Queue(__instance);
        __result = removed.Sum(cohort => cohort.Count);
        return false;
    }

    private static void OnSlotChange(ComponentInventoryBase __instance, int slotIndex)
    {
        if (!Authority || FoodStackState.IsWriting(__instance))
            return;

        FoodStackState.Reconcile(__instance, slotIndex);
        FoodStackAging.Queue(__instance);
    }

    private static void OnNativeValue(ComponentInventoryBase __instance, int slotIndex)
    {
        if (Authority)
            OnSlotChange(__instance, slotIndex);
        else
            FoodStackIconSync.Clear(__instance, slotIndex);
    }

    private static void Save(ComponentInventoryBase __instance, ValuesDictionary valuesDictionary)
    {
        if (Authority)
            FoodStackState.Save(__instance, valuesDictionary);
    }

    private static void Load(ComponentInventoryBase __instance, ValuesDictionary valuesDictionary)
    {
        FoodStackState.Load(__instance, valuesDictionary);
        if (Authority)
            FoodStackAging.Queue(__instance);
    }

    private static bool FindAcquireSlot(IInventory inventory, int value, ref int __result)
    {
        if (!Authority || inventory is not ComponentInventoryBase storage || RotValue.GetStackKey(value) == 0)
            return true;

        for (int slot = 0; slot < inventory.SlotsCount; slot++)
        {
            int count = inventory.GetSlotCount(slot);
            int current = inventory.GetSlotValue(slot);
            if (count > 0 && FoodStackState.SameStage(current, value) && count < inventory.GetSlotCapacity(slot, value) &&
                (!FoodStackState.HasGroups(storage, slot) || FoodStackState.IsUniform(FoodStackState.Read(storage, slot))))
            {
                __result = slot;
                return false;
            }
        }
        for (int slot = 0; slot < inventory.SlotsCount; slot++)
            if (inventory.GetSlotCount(slot) == 0 && inventory.GetSlotCapacity(slot, value) > 0)
            {
                __result = slot;
                return false;
            }

        __result = -1;
        return false;
    }

    private static bool BeginMove(IInventory sourceInventory, int sourceSlotIndex, IInventory targetInventory,
        int targetSlotIndex, int count, out Transfer? __state, ref bool __result)
    {
        __state = OpenTransfer(sourceInventory, sourceSlotIndex, targetInventory, targetSlotIndex);
        if (!Authority || !TryMerge(sourceInventory, sourceSlotIndex, targetInventory, targetSlotIndex, count, out bool moved))
            return true;

        __result = moved;
        return false;
    }

    private static bool BeginDrag(IInventory sourceInventory, int sourceSlotIndex, DragMode dragMode,
        IInventory targetInventory, int targetSlotIndex, bool processingOnly, out Transfer? __state, ref bool __result)
    {
        __state = OpenTransfer(sourceInventory, sourceSlotIndex, targetInventory, targetSlotIndex);
        if (!Authority || processingOnly || !ValidSlot(sourceInventory, sourceSlotIndex) ||
            !ValidSlot(targetInventory, targetSlotIndex))
            return true;

        int source = sourceInventory.GetSlotValue(sourceSlotIndex);
        if (source == 0 || targetInventory.GetSlotProcessCapacity(targetSlotIndex, source) > 0)
            return true;

        int count = dragMode == DragMode.SingleItem ? 1 : sourceInventory.GetSlotCount(sourceSlotIndex);
        if (!TryMerge(sourceInventory, sourceSlotIndex, targetInventory, targetSlotIndex, count, out bool moved))
            return true;

        __result = moved;
        return false;
    }

    private static bool TryMerge(IInventory source, int sourceSlot, IInventory target, int targetSlot,
        int requested, out bool moved)
    {
        moved = false;
        if (source is not ComponentInventoryBase from || target is not ComponentInventoryBase to ||
            !ValidSlot(source, sourceSlot) || !ValidSlot(target, targetSlot) || (source == target && sourceSlot == targetSlot) ||
            target.GetSlotCount(targetSlot) <= 0)
            return false;

        int value = source.GetSlotValue(sourceSlot);
        int targetValue = target.GetSlotValue(targetSlot);
        if (!FoodStackState.SameStage(value, targetValue))
            return false;
        if (source.Project.FindSubsystem<SubsystemGameInfo>(false)?.WorldSettings.IsBlockDiable(value) == true)
            return false;

        List<FoodCohort> destination = FoodStackState.Read(to, targetSlot);
        if (!FoodStackState.IsUniform(destination))
        {
            CorrectPrediction(from, sourceSlot, to, targetSlot);
            return true;
        }

        List<FoodCohort> origin = FoodStackState.Read(from, sourceSlot);
        int stageCount = origin.TakeWhile(cohort => FoodStackState.SameStage(value, cohort.Value)).Sum(cohort => cohort.Count);
        int space = target.GetSlotCapacity(targetSlot, value) - target.GetSlotCount(targetSlot);
        int count = Math.Min(Math.Min(requested, space), stageCount);
        if (count <= 0)
        {
            CorrectPrediction(from, sourceSlot, to, targetSlot);
            return true;
        }

        int removed = source.RemoveSlotItems(sourceSlot, count);
        if (removed > 0)
        {
            int before = target.GetSlotCount(targetSlot);
            target.AddSlotItems(targetSlot, value, removed);
            moved = target.GetSlotCount(targetSlot) == before + removed;
            if (!moved)
                FoodStackState.Write(from, sourceSlot, origin);
        }
        return true;
    }

    private static void CorrectPrediction(ComponentInventoryBase from, int sourceSlot, ComponentInventoryBase to, int targetSlot)
    {
        if (CommonLib.WorkType == WorkType.Server)
        {
            from.OnSlotChange(sourceSlot);
            to.OnSlotChange(targetSlot);
        }
    }

    private static Transfer? OpenTransfer(IInventory source, int sourceSlot, IInventory target, int targetSlot)
    {
        if (!Authority || !ValidSlot(source, sourceSlot) || !ValidSlot(target, targetSlot))
            return null;

        return _transfer = new Transfer(source, sourceSlot, target, targetSlot, _transfer);
    }

    private static void EndTransfer(Transfer? __state)
    {
        if (__state is not null)
            _transfer = __state.Parent;
    }

    private static bool DropInventorySlot(ComponentInventoryBase __instance, int slotIndex, Vector3 position, Vector3 velocity)
    {
        if (!Authority || !FoodStackState.HasGroups(__instance, slotIndex))
            return true;

        DropGroups(__instance, slotIndex, position, velocity);
        return false;
    }

    private static bool DropActiveSlot(ComponentPlayer __instance)
    {
        if (!Authority || __instance.ComponentMiner.Inventory is not ComponentInventoryBase inventory ||
            !FoodStackState.HasGroups(inventory, inventory.ActiveSlotIndex))
            return true;

        Vector3 position = PlayerItemUsePosition.Calculate(__instance.ComponentBody, 0f, 0f, 0.25f);
        Vector3 velocity = 8f * Matrix.CreateFromQuaternion(__instance.ComponentCreatureModel.EyeRotation).Forward;
        DropGroups(inventory, inventory.ActiveSlotIndex, position, velocity);
        return false;
    }

    private static void DropGroups(ComponentInventoryBase inventory, int slot, Vector3 position, Vector3 velocity)
    {
        var pickables = inventory.Project.FindSubsystem<SubsystemPickables>(true);
        List<FoodCohort> cohorts = FoodStackState.Read(inventory, slot);
        int exported = 0;
        try
        {
            foreach (FoodCohort cohort in cohorts)
            {
                int previousCount = pickables.Pickables.Count;
                try
                {
                    if (pickables.AddPickable(cohort.Value, cohort.Count, position, velocity, null) is null)
                        break;
                }
                catch (Exception error)
                {
                    Log.Warning($"[{PatchOwner}] Could not finish dropping a food group: {error.Message}");
                    // The native call can add the item before it attempts to queue the network message.
                    if (pickables.Pickables.Count != previousCount + 1)
                        break;
                    Pickable created = pickables.Pickables[previousCount];
                    if (created.Value != cohort.Value || created.Count != cohort.Count || created.Position != position)
                        break;
                }
                exported += cohort.Count;
            }
        }
        finally
        {
            if (exported > 0)
                inventory.RemoveSlotItems(slot, exported);
        }
    }

    private static bool ValidSlot(IInventory inventory, int slot) => (uint)slot < (uint)inventory.SlotsCount;

    private sealed class Transfer(IInventory source, int sourceSlot, IInventory target, int targetSlot, Transfer? parent)
    {
        private readonly List<Batch> _removed = new(2);
        internal Transfer? Parent { get; } = parent;

        internal void Record(IInventory inventory, int slot, int value, List<FoodCohort> cohorts)
        {
            if (inventory == source && slot == sourceSlot)
                _removed.Add(new Batch(inventory, slot, target, targetSlot, value, cohorts));
            else if (inventory == target && slot == targetSlot)
                _removed.Add(new Batch(inventory, slot, source, sourceSlot, value, cohorts));
        }

        internal Batch? FindIncoming(IInventory inventory, int slot, int value, int count) =>
            _removed.FirstOrDefault(batch => batch.Has(value, count) && batch.GoesTo(inventory, slot)) ??
            _removed.FirstOrDefault(batch => batch.Has(value, count) && batch.ReturnsTo(inventory, slot));

        internal sealed class Batch(IInventory from, int fromSlot, IInventory to, int toSlot, int representative, List<FoodCohort> cohorts)
        {
            private List<FoodCohort> _remaining = cohorts;
            internal bool ReturnsTo(IInventory inventory, int slot) => inventory == from && slot == fromSlot;
            internal bool GoesTo(IInventory inventory, int slot) => inventory == to && slot == toSlot;
            internal bool Has(int value, int count) => value == representative && _remaining.Sum(cohort => cohort.Count) >= count;

            internal List<FoodCohort> Claim(int count)
            {
                List<FoodCohort> claimed = FoodStackState.Take(_remaining, count, out List<FoodCohort> left);
                _remaining = left;
                return claimed;
            }
        }
    }
}
