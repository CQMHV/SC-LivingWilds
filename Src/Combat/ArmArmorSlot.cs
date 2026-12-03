// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using HarmonyLib;

namespace LivingWilds;

internal static class ArmArmorSlot
{
    internal const ClothingSlot Arms = (ClothingSlot)4;

    private const string PatchOwner = "LivingWilds.ArmArmorSlot";
    private const string LeftWidgetName = "LivingWilds.ArmArmorSlot.Left";
    private const string RightWidgetName = "LivingWilds.ArmArmorSlot.Right";
    private static bool _installed;

    internal static int GetSlotCount(ComponentClothing clothing) => clothing is DrinkClothing ? 5 : 4;

    private static InventorySlotWidget CreateArmSlot(string name, DrinkClothing clothing, bool hideHealthBar)
    {
        var slot = new InventorySlotWidget
        {
            Name = name,
            Size = new Vector2(52f, 100f),
            BevelColor = Color.Transparent,
            CenterColor = Color.Transparent,
            HideEditOverlay = true,
            HideInteractiveOverlay = true,
            HideFoodOverlay = true,
            HideHighlightRectangle = true,
            HideBlockIcon = true,
            HideHealthBar = hideHealthBar
        };
        slot.AssignInventorySlot(clothing, (int)Arms);
        return slot;
    }

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not add the arm armor slot: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 护臂穿戴槽加载失败。");
        }
    }

    internal static void Uninstall()
    {
        if (_installed)
            RemovePatches();
        _installed = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPatches()
    {
        var harmony = new Harmony(PatchOwner);
        var expandCount = new HarmonyMethod(typeof(ArmArmorSlot), nameof(ExpandSlotCount));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(ComponentClothing), nameof(ComponentClothing.SlotsCount)),
            postfix: expandCount);
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(ComponentClothing), nameof(ComponentClothing.VisibleSlotsCount)),
            postfix: expandCount);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentClothing), nameof(ComponentClothing.DropAllItems)),
            transpiler: new HarmonyMethod(typeof(ArmArmorSlot), nameof(IncludeArmDrops)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentClothing), nameof(ComponentClothing.Update)),
            transpiler: new HarmonyMethod(typeof(ArmArmorSlot), nameof(IncludeArmUpdates)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentClothing), nameof(ComponentClothing.UpdateRenderTargets)),
            transpiler: new HarmonyMethod(typeof(ArmArmorSlot), nameof(IncludeArmTextures)));
        harmony.Patch(AccessTools.DeclaredConstructor(typeof(ClothingWidget), [typeof(ComponentPlayer)]),
            postfix: new HarmonyMethod(typeof(ArmArmorSlot), nameof(OnClothingWidgetCreated)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static void OnClothingWidgetCreated(ClothingWidget __instance)
    {
        if (__instance.m_componentPlayer.ComponentClothing is not DrinkClothing clothing ||
            __instance.m_clothingStack.ParentWidget is not CanvasWidget clothingArea ||
            clothingArea.Children.Any(child => child.Name is LeftWidgetName or RightWidgetName))
            return;

        // Place transparent arm hit-zones over both arms beside the torso, matching the native clothing slots.
        bool hideHealthBar = clothing.m_subsystemGameInfo.WorldSettings.GameMode == GameMode.Creative;
        var leftArm = CreateArmSlot(LeftWidgetName, clothing, hideHealthBar: true);
        var rightArm = CreateArmSlot(RightWidgetName, clothing, hideHealthBar);
        rightArm.m_healthBarWidget.HorizontalAlignment = WidgetAlignment.Far;

        clothingArea.Children.InsertAfter(__instance.m_clothingStack, leftArm);
        clothingArea.SetWidgetPosition(leftArm, new Vector2(0f, 72f));
        clothingArea.Children.InsertAfter(leftArm, rightArm);
        clothingArea.SetWidgetPosition(rightArm, new Vector2(108f, 72f));
    }

    private static void ExpandSlotCount(ComponentClothing __instance, ref int __result)
    {
        if (__instance is DrinkClothing)
            __result = GetSlotCount(__instance);
    }

    private static IEnumerable<CodeInstruction> IncludeArmDrops(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo getSlots = AccessTools.DeclaredPropertyGetter(typeof(ComponentClothing), nameof(ComponentClothing.SlotsCount));
        CodeInstruction slots = code.Single(instruction => instruction.Calls(getSlots));
        slots.opcode = OpCodes.Call;
        slots.operand = AccessTools.DeclaredMethod(typeof(ArmArmorSlot), nameof(GetSlotCount));
        return code;
    }

    private static IEnumerable<CodeInstruction> IncludeArmUpdates(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo enumValues = AccessTools.Method(typeof(EnumUtils), nameof(EnumUtils.GetEnumValues), [typeof(Type)]);
        int[] rollups = Enumerable.Range(0, code.Count).Where(i => code[i].Calls(enumValues)).Reverse().ToArray();
        if (rollups.Length != 2)
            throw new InvalidOperationException("Could not find both clothing slot update loops.");

        foreach (int index in rollups)
        {
            code.InsertRange(index + 1, [new CodeInstruction(OpCodes.Ldarg_0),
                CodeInstruction.Call(typeof(ArmArmorSlot), nameof(AppendArmUpdateSlot))]);
        }
        return code;
    }

    private static IList<int> AppendArmUpdateSlot(IList<int> slots, ComponentClothing clothing) =>
        clothing is DrinkClothing ? [.. slots, (int)Arms] : slots;

    private static IEnumerable<CodeInstruction> IncludeArmTextures(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        FieldInfo innerOrder = AccessTools.Field(typeof(ComponentClothing), nameof(ComponentClothing.m_innerSlotsOrder));
        FieldInfo outerOrder = AccessTools.Field(typeof(ComponentClothing), nameof(ComponentClothing.m_outerSlotsOrder));
        int[] indices =
        [
            Enumerable.Range(0, code.Count).Single(i => code[i].LoadsField(innerOrder)),
            Enumerable.Range(0, code.Count).Single(i => code[i].LoadsField(outerOrder))
        ];
        foreach (int index in indices.OrderByDescending(i => i))
        {
            code.InsertRange(index + 1, [new CodeInstruction(OpCodes.Ldarg_0),
                CodeInstruction.Call(typeof(ArmArmorSlot), nameof(AppendArmTextureSlot))]);
        }
        return code;
    }

    private static ClothingSlot[] AppendArmTextureSlot(ClothingSlot[] slots, ComponentClothing clothing) =>
        clothing is DrinkClothing ? [.. slots, Arms] : slots;
}
