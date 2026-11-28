// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Engine.Graphics;
using Game;
using HarmonyLib;

namespace LivingWilds;

internal static class FoodStackIcons
{
    private const string PatchOwner = "LivingWilds.FoodStackIcons";
    private static bool _installed;

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not install mixed food icons: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 半灰半棕食物图标加载失败。");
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
        Type widget = typeof(InventorySlotWidget);
        harmony.Patch(AccessTools.DeclaredConstructor(widget, Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(FoodStackIcons), nameof(ReplaceOverlay)));
        harmony.Patch(AccessTools.DeclaredMethod(widget, "MeasureOverride"),
            transpiler: new HarmonyMethod(typeof(FoodStackIcons), nameof(KeepMixedOverlayVisible)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SubsystemInventories), nameof(SubsystemInventories.flushSyncItems)),
            prefix: new HarmonyMethod(typeof(FoodStackIconSync), nameof(FoodStackIconSync.BeforeFlush)),
            postfix: new HarmonyMethod(typeof(FoodStackIconSync), nameof(FoodStackIconSync.AfterFlush)));
    }

    private static void ReplaceOverlay(InventorySlotWidget __instance)
    {
        RectangleWidget original = __instance.m_foodOverlayWidget;
        if (original.ParentWidget is not { } parent)
            return;

        int index = parent.Children.IndexOf(original);
        if (index < 0)
            return;

        var overlay = new MixedOverlay(__instance)
        {
            Size = original.Size,
            Margin = original.Margin,
            HorizontalAlignment = original.HorizontalAlignment,
            VerticalAlignment = original.VerticalAlignment,
            IsHitTestVisible = original.IsHitTestVisible,
            Subtexture = original.Subtexture,
            Texcoord1 = original.Texcoord1,
            Texcoord2 = original.Texcoord2,
            TextureLinearFilter = original.TextureLinearFilter,
            TextureWrap = original.TextureWrap,
            FlipHorizontal = original.FlipHorizontal,
            FlipVertical = original.FlipVertical,
            FillColor = original.FillColor,
            OutlineColor = original.OutlineColor,
            OutlineThickness = original.OutlineThickness,
            Depth = original.Depth,
            DepthWriteEnabled = original.DepthWriteEnabled
        };
        parent.Children.RemoveAt(index);
        parent.Children.Insert(index, overlay);
        __instance.m_foodOverlayWidget = overlay;
    }

    private static IEnumerable<CodeInstruction> KeepMixedOverlayVisible(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var hideOverlay = AccessTools.PropertyGetter(typeof(InventorySlotWidget), nameof(InventorySlotWidget.HideFoodOverlay));
        var setVisibility = AccessTools.PropertySetter(typeof(Widget), nameof(Widget.IsVisible));
        int hide = code.FindIndex(instruction => instruction.Calls(hideOverlay));
        int set = hide >= 0 ? code.FindIndex(hide + 1, instruction => instruction.Calls(setVisibility)) : -1;
        if (set < 0)
            throw new InvalidOperationException("The native food-overlay visibility check was not found.");

        // A remainder at the front can be fully rotten even while gray and brown food are behind it.
        var loadSlot = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[set]);
        code.InsertRange(set, [loadSlot, CodeInstruction.Call(typeof(FoodStackIcons), nameof(ShouldShowOverlay))]);
        return code;
    }

    private static bool ShouldShowOverlay(bool visible, InventorySlotWidget slot) =>
        visible || (!slot.HideFoodOverlay && IsMixed(slot));

    private static bool IsMixed(InventorySlotWidget slot) => slot.m_inventory is ComponentInventoryBase inventory &&
        FoodStackIconSync.IsMixed(inventory, slot.m_slotIndex);

    private sealed class MixedOverlay(InventorySlotWidget slot) : RectangleWidget
    {
        private static readonly Color Gray = new(160, 160, 160);
        private static readonly Color Brown = new(128, 64, 0);

        public override void Draw(DrawContext dc)
        {
            if (!_installed || !IsMixed(slot) || Subtexture is not { } texture || TextureWrap)
            {
                base.Draw(dc);
                return;
            }

            var batch = dc.PrimitivesRenderer2D.TexturedBatch(texture.Texture, useAlphaTest: true,
                depthStencilState: DepthWriteEnabled ? DepthStencilState.DepthWrite : DepthStencilState.None,
                samplerState: TextureLinearFilter ? SamplerState.LinearClamp : SamplerState.PointClamp);
            Vector2 start = MapCoordinates(texture, Texcoord1);
            Vector2 end = MapCoordinates(texture, Texcoord2);
            if (FlipHorizontal)
                (start.X, end.X) = (end.X, start.X);
            if (FlipVertical)
                (start.Y, end.Y) = (end.Y, start.Y);

            float middleX = ActualSize.X * 0.5f;
            float middleU = (start.X + end.X) * 0.5f;
            QueueHalf(batch, 0f, middleX, start.X, middleU, start.Y, end.Y, Gray);
            QueueHalf(batch, middleX, ActualSize.X, middleU, end.X, start.Y, end.Y, Brown);
        }

        private static Vector2 MapCoordinates(Subtexture texture, Vector2 coords) => new(
            MathUtils.Lerp(texture.TopLeft.X, texture.BottomRight.X, coords.X),
            MathUtils.Lerp(texture.TopLeft.Y, texture.BottomRight.Y, coords.Y));

        private void QueueHalf(TexturedBatch2D batch, float left, float right, float uLeft, float uRight,
            float vTop, float vBottom, Color color)
        {
            Matrix transform = GlobalTransform;
            float height = ActualSize.Y;
            batch.QueueQuad(Vector2.Transform(new Vector2(left, 0f), transform),
                Vector2.Transform(new Vector2(right, 0f), transform),
                Vector2.Transform(new Vector2(right, height), transform),
                Vector2.Transform(new Vector2(left, height), transform), Depth,
                new Vector2(uLeft, vTop), new Vector2(uRight, vTop), new Vector2(uRight, vBottom), new Vector2(uLeft, vBottom),
                color * GlobalColorTransform);
        }
    }
}
