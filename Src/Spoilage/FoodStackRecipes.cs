// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using Game;
using Game.NetWork;
using HarmonyLib;

namespace LivingWilds;

internal static class FoodStackRecipes
{
    private readonly record struct FurnaceOutputs(List<FoodCohort>? Result, List<FoodCohort>? Remains);

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentFurnace), nameof(ComponentFurnace.FindSmeltingRecipe)),
            transpiler: Patch(nameof(MatchOutputStages)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentFurnace), nameof(ComponentFurnace.Update)),
            prefix: Patch(nameof(BeforeSmelting)), postfix: Patch(nameof(AfterSmelting)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentCraftingTable), nameof(ComponentCraftingTable.UpdateCraftingResult)),
            transpiler: Patch(nameof(CountCraftableIngredients)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentCraftingTable), nameof(ComponentCraftingTable.RemoveSlotItems)),
            prefix: Patch(nameof(BeforeCrafting)), postfix: Patch(nameof(AfterCrafting)),
            transpiler: Patch(nameof(MatchOutputStages)));
    }

    private static HarmonyMethod Patch(string name) => new(typeof(FoodStackRecipes), name);

    private static IEnumerable<CodeInstruction> MatchOutputStages(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        FieldInfo result = AccessTools.Field(typeof(CraftingRecipe), nameof(CraftingRecipe.ResultValue));
        FieldInfo remains = AccessTools.Field(typeof(CraftingRecipe), nameof(CraftingRecipe.RemainsValue));
        MethodInfo slotValue = AccessTools.PropertyGetter(typeof(ComponentInventoryBase.Slot), nameof(ComponentInventoryBase.Slot.Value));
        MethodInfo match = AccessTools.DeclaredMethod(typeof(FoodStackRecipes), nameof(ItemsMatch));
        List<CodeInstruction> code = instructions.ToList();
        var patched = new List<CodeInstruction>(code.Count + 2);
        int matches = 0;

        for (int index = 0; index < code.Count; index++)
        {
            CodeInstruction instruction = code[index];
            bool previousOperandsAreOutputValues = index >= 4 &&
                (code[index - 1].Calls(slotValue) && code[index - 3].LoadsField(result) ||
                 code[index - 1].LoadsField(remains) && (code[index - 3].Calls(slotValue) || code[index - 4].Calls(slotValue)));
            if (previousOperandsAreOutputValues && (instruction.opcode == OpCodes.Bne_Un || instruction.opcode == OpCodes.Bne_Un_S))
            {
                matches++;
                var comparison = new CodeInstruction(OpCodes.Call, match);
                comparison.labels.AddRange(instruction.labels);
                comparison.blocks.AddRange(instruction.blocks);
                patched.Add(comparison);
                patched.Add(new CodeInstruction(instruction.opcode == OpCodes.Bne_Un_S ? OpCodes.Brfalse_S : OpCodes.Brfalse, instruction.operand));
            }
            else
            {
                patched.Add(instruction);
            }
        }

        int expected = __originalMethod.DeclaringType == typeof(ComponentFurnace) ? 2 : 1;
        if (matches != expected)
            throw new InvalidOperationException($"Expected {expected} output comparisons in {__originalMethod}, found {matches}.");
        return patched;
    }

    private static bool ItemsMatch(int first, int second) => first == second || FoodStackState.SameStage(first, second);

    private static IEnumerable<CodeInstruction> CountCraftableIngredients(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo slotCount = AccessTools.DeclaredMethod(typeof(ComponentInventoryBase), nameof(ComponentInventoryBase.GetSlotCount));
        MethodInfo craftableCount = AccessTools.DeclaredMethod(typeof(FoodStackRecipes), nameof(GetCraftableCount));
        List<CodeInstruction> code = instructions.ToList();
        int replacements = 0;
        foreach (CodeInstruction instruction in code)
        {
            if (instruction.Calls(slotCount))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = craftableCount;
                replacements++;
            }
        }
        if (replacements != 1)
            throw new InvalidOperationException($"Expected one ingredient count in UpdateCraftingResult, found {replacements}.");
        return code;
    }

    private static int GetCraftableCount(ComponentCraftingTable inventory, int slot)
    {
        int count = inventory.GetSlotCount(slot);
        if (count <= 1 || !FoodStackState.HasGroups(inventory, slot))
            return count;

        List<FoodCohort> cohorts = FoodStackState.Read(inventory, slot);
        int craftable = 0;
        foreach (FoodCohort cohort in cohorts)
        {
            // A full inventory can temporarily keep later stages behind the current ingredient.
            if (!ItemsMatch(cohorts[0].Value, cohort.Value))
                break;
            craftable += cohort.Count;
        }
        return craftable;
    }

    private static void BeforeSmelting(ComponentFurnace __instance, float dt, out FurnaceOutputs __state)
    {
        __state = default;
        if (CommonLib.WorkType == WorkType.Client ||
            (__instance.m_smeltingRecipe == null && !__instance.m_updateSmeltingRecipe) ||
            __instance.m_smeltingProgress + 0.15f * dt < 1f)
            return;

        __state = new FurnaceOutputs(Snapshot(__instance, __instance.ResultSlotIndex), Snapshot(__instance, __instance.RemainsSlotIndex));
    }

    private static void AfterSmelting(ComponentFurnace __instance, FurnaceOutputs __state)
    {
        RestoreOutput(__instance, __instance.ResultSlotIndex, __state.Result);
        RestoreOutput(__instance, __instance.RemainsSlotIndex, __state.Remains);
    }

    private static void BeforeCrafting(ComponentCraftingTable __instance, int slotIndex, out List<FoodCohort>? __state)
    {
        __state = slotIndex == __instance.ResultSlotIndex && CommonLib.WorkType != WorkType.Client
            ? Snapshot(__instance, __instance.RemainsSlotIndex)
            : null;
    }

    private static void AfterCrafting(ComponentCraftingTable __instance, List<FoodCohort>? __state) =>
        RestoreOutput(__instance, __instance.RemainsSlotIndex, __state);

    private static List<FoodCohort>? Snapshot(ComponentInventoryBase inventory, int slot) =>
        inventory.GetSlotCount(slot) > 0 && RotValue.GetStackKey(inventory.GetSlotValue(slot)) != 0
            ? FoodStackState.Read(inventory, slot)
            : null;

    private static void RestoreOutput(ComponentInventoryBase inventory, int slot, List<FoodCohort>? previous)
    {
        if (previous is not { Count: > 0 })
            return;

        int added = inventory.GetSlotCount(slot) - previous.Sum(cohort => cohort.Count);
        if (added <= 0)
            return;

        int producedValue = inventory.GetSlotValue(slot);
        if (previous[0].Value != producedValue && !FoodStackState.SameStage(previous[0].Value, producedValue))
            return;

        FoodStackState.MergeOrAppend(previous, [new FoodCohort(producedValue, added)]);
        FoodStackState.Write(inventory, slot, previous);
    }
}
