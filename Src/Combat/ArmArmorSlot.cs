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
    private const string WidgetName = "LivingWilds.ArmArmorSlot";
    private static bool _installed;

    internal static int GetSlotCount(ComponentClothing clothing) => clothing is DrinkClothing ? 5 : 4;

    internal static bool IsArmArmor(Block block, int value) =>
        block is ClothingBlock && block.GetClothingData(Terrain.ExtractData(value))?.Slot == Arms;

    internal static void AddWidget(ClothingWidget widget)
    {
        if (!_installed || widget.m_componentPlayer.ComponentClothing is not DrinkClothing clothing ||
            widget.m_vitalStatsButton.ParentWidget?.ParentWidget is not CanvasWidget controls ||
            controls.Children.Any(child => child.Name == WidgetName))
            return;

        // The original controls are centered, leaving space below the sleep button.
        var panel = new CanvasWidget { Name = WidgetName, Size = new Vector2(70f, 66f) };
        controls.Children.Add(panel);
        controls.SetWidgetPosition(panel, new Vector2(0f, 214f));

        var label = new LabelWidget
        {
            Text = "手臂",
            Color = new Color(255, 255, 255, 192),
            HorizontalAlignment = WidgetAlignment.Center,
            VerticalAlignment = WidgetAlignment.Near,
            IsHitTestVisible = false
        };
        panel.Children.Add(label);

        var slot = new InventorySlotWidget
        {
            Size = new Vector2(44f, 44f),
            HideEditOverlay = true,
            HideFoodOverlay = true,
            HideInteractiveOverlay = true,
            HideHealthBar = clothing.m_subsystemGameInfo.WorldSettings.GameMode == GameMode.Creative
        };
        slot.AssignInventorySlot(clothing, (int)Arms);
        panel.Children.Add(slot);
        panel.SetWidgetPosition(slot, new Vector2(13f, 22f));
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
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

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
        int index = Enumerable.Range(0, code.Count).Single(i => code[i].LoadsField(innerOrder));
        code.InsertRange(index + 1, [new CodeInstruction(OpCodes.Ldarg_0),
            CodeInstruction.Call(typeof(ArmArmorSlot), nameof(AppendArmTextureSlot))]);
        return code;
    }

    private static ClothingSlot[] AppendArmTextureSlot(ClothingSlot[] slots, ComponentClothing clothing) =>
        clothing is DrinkClothing ? [.. slots, Arms] : slots;
}
