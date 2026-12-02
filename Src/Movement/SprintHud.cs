// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using Engine;
using Engine.Graphics;
using Engine.Media;
using Game;

namespace LivingWilds;

internal static class SprintHud
{
    private static readonly ConditionalWeakTable<ComponentGui, BitmapButtonWidget?> Buttons = new();
    private static Subtexture? _normalTexture;
    private static Subtexture? _checkedTexture;

    internal static void Refresh(ComponentGui gui, ComponentPlayer player)
    {
        if (Buttons.GetValue(gui, CreateButton) is not { } button)
            return;

        bool visible = player.ComponentHealth.Health > 0f &&
            !player.ComponentSleep.IsSleeping &&
            player.ComponentRider.Mount is null &&
            !player.ComponentLocomotion.IsCreativeFlyEnabled;
        button.IsVisible = visible;
        if (!visible)
            return;

        if (button.IsClicked && gui.ModalPanelWidget is null && !DialogsManager.HasDialogs(player.GuiWidget))
            Sprinting.ToggleFromHud(player);

        bool enabled = Sprinting.IsEnabled(player);
        bool available = enabled || Sprinting.CanToggleOn(player);
        button.IsChecked = enabled;
        button.m_rectangleWidget.FillColor = available ? Color.White : new Color(165, 165, 165, 220);
    }

    internal static void DisposeTextures()
    {
        _normalTexture?.Texture.Dispose();
        _normalTexture = null;
        _checkedTexture?.Texture.Dispose();
        _checkedTexture = null;
    }

    private static BitmapButtonWidget? CreateButton(ComponentGui gui)
    {
        if (gui.m_crouchButtonWidget is not BitmapButtonWidget crouch || crouch.ParentWidget is not { } parent)
            return null;

        if (parent.Children.Find<BitmapButtonWidget>("LivingWilds.SprintButton", false) is { } existing)
            return existing;

        var button = new BitmapButtonWidget
        {
            Name = "LivingWilds.SprintButton",
            Size = crouch.Size,
            Margin = crouch.Margin,
            HorizontalAlignment = crouch.HorizontalAlignment,
            VerticalAlignment = crouch.VerticalAlignment,
            ClampToBounds = crouch.ClampToBounds,
            Color = crouch.Color,
            NormalSubtexture = _normalTexture ??= CreateButtonSubtexture(checkedState: false),
            ClickedSubtexture = _checkedTexture ??= CreateButtonSubtexture(checkedState: true)
        };
        button.m_rectangleWidget.Size = crouch.m_rectangleWidget.Size;
        button.m_rectangleWidget.TextureLinearFilter = crouch.m_rectangleWidget.TextureLinearFilter;
        button.m_imageWidget.IsVisible = false;
        button.m_labelWidget.IsVisible = false;

        int crouchIndex = parent.Children.IndexOf(crouch);
        int anchor = Math.Max(crouchIndex,
            Math.Max(parent.Children.IndexOf(gui.m_mountButtonWidget), parent.Children.IndexOf(gui.m_editItemButton)));
        if (crouch.Margin == Vector2.Zero && TryFindSpacerSize(parent, crouchIndex, out Vector2 spacerSize))
        {
            parent.Children.Insert(anchor + 1, new CanvasWidget { Size = spacerSize });
            parent.Children.Insert(anchor + 2, button);
        }
        else
        {
            parent.Children.Insert(anchor + 1, button);
        }

        return button;
    }

    private static bool TryFindSpacerSize(ContainerWidget parent, int index, out Vector2 size)
    {
        if (index > 0 && parent.Children[index - 1] is CanvasWidget prev && prev.GetType() == typeof(CanvasWidget))
        {
            size = prev.Size;
            return true;
        }
        if (index + 1 < parent.Children.Count && parent.Children[index + 1] is CanvasWidget next &&
            next.GetType() == typeof(CanvasWidget))
        {
            size = next.Size;
            return true;
        }
        size = Vector2.Zero;
        return false;
    }

    private static Subtexture CreateButtonSubtexture(bool checkedState)
    {
        const int size = 64;
        var image = new Image(size, size);
        Color fill = checkedState ? new Color(24, 72, 24, 155) : new Color(0, 0, 0, 128);
        Color border = checkedState ? new Color(115, 205, 95, 255) : new Color(120, 119, 106, 255);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float boxDist = LeftRoundedTabDistance(p, 0.2f, 63.8f, 0.2f, 63.8f, 21f);
                float outerAlpha = Math.Clamp(0.5f - boxDist, 0f, 1f);
                if (outerAlpha <= 0f)
                {
                    image.SetPixel(x, y, Color.Transparent);
                    continue;
                }

                float borderBlend = Math.Clamp(boxDist + 3.8f, 0f, 1f);
                Color baseColor = LerpColor(fill, border, borderBlend);
                float iconAlpha = SampleRunnerAlpha(p);
                Color finalColor = LerpColor(baseColor, Color.White, iconAlpha);
                finalColor.A = (byte)MathF.Round(finalColor.A * outerAlpha);
                image.SetPixel(x, y, finalColor);
            }
        }

        return new Subtexture(Texture2D.Load(image, 1), Vector2.Zero, Vector2.One);
    }

    private static float SampleRunnerAlpha(Vector2 p)
    {
        float dist = float.PositiveInfinity;
        dist = MathF.Min(dist, Vector2.Distance(p, new Vector2(36.5f, 17f)) - 4.7f);
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(33.5f, 23f), new Vector2(28f, 36.5f), 2.5f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(33.5f, 24.5f), new Vector2(42f, 27.5f), 2.2f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(42f, 27.5f), new Vector2(46.5f, 21.5f), 2.2f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(33f, 24.5f), new Vector2(24f, 27f), 2.2f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(24f, 27f), new Vector2(18.5f, 33.5f), 2.2f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(28f, 36.5f), new Vector2(38.5f, 39f), 2.4f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(38.5f, 39f), new Vector2(40.5f, 50f), 2.4f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(28f, 36.5f), new Vector2(21.5f, 44.5f), 2.4f));
        dist = MathF.Min(dist, CapsuleDistance(p, new Vector2(21.5f, 44.5f), new Vector2(14f, 48f), 2.4f));
        return Math.Clamp(0.6f - dist, 0f, 1f);
    }

    private static float LeftRoundedTabDistance(Vector2 p, float minX, float maxX, float minY, float maxY, float leftRadius)
    {
        float midX = (minX + maxX) * 0.5f;
        float midY = (minY + maxY) * 0.5f;
        float halfY = (maxY - minY) * 0.5f;
        float r = p.X < midX ? leftRadius : 0f;
        float qx = p.X < midX ? (minX + r - p.X) : (p.X - (maxX - r));
        float qy = MathF.Abs(p.Y - midY) - (halfY - r);
        float outside = new Vector2(MathF.Max(qx, 0f), MathF.Max(qy, 0f)).Length();
        float inside = MathF.Min(MathF.Max(qx, qy), 0f);
        return outside + inside - r;
    }

    private static float CapsuleDistance(Vector2 p, Vector2 a, Vector2 b, float radius)
    {
        Vector2 pa = p - a;
        Vector2 ba = b - a;
        float h = Math.Clamp(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba), 0f, 1f);
        return (pa - ba * h).Length() - radius;
    }

    private static Color LerpColor(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Color(
            (byte)MathF.Round(a.R + (b.R - a.R) * t),
            (byte)MathF.Round(a.G + (b.G - a.G) * t),
            (byte)MathF.Round(a.B + (b.B - a.B) * t),
            (byte)MathF.Round(a.A + (b.A - a.A) * t));
    }
}
