// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Engine.Media;
using Game;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace LivingWilds;

internal sealed class HydrationHud
{
    private static readonly Color Blue = new(87, 186, 250);
    private static readonly ConditionalWeakTable<VitalStatsWidget, StatsWidgets> Stats = new();
    private static Subtexture? _drop;
    private readonly ValueBarWidget _bar;

    public HydrationHud(ComponentGui gui)
    {
        ValueBarWidget food = gui.FoodBarWidget;
        ContainerWidget row = food.ParentWidget;
        _bar = CreateBar("LivingWilds.WaterBar", food, Blue);
        _bar.BarSubtexture = _drop ??= CreateDrop();
        row.Children.Insert(row.Children.IndexOf(food) + 1, _bar);
    }

    private static ValueBarWidget CreateBar(string name, ValueBarWidget sample, Color color) => new()
    {
        Name = name,
        BarsCount = sample.BarsCount,
        BarSize = sample.BarSize,
        Spacing = sample.Spacing,
        Margin = sample.Margin,
        HalfBars = sample.HalfBars,
        BarBlending = sample.BarBlending,
        LayoutDirection = sample.LayoutDirection,
        HorizontalAlignment = sample.HorizontalAlignment,
        VerticalAlignment = sample.VerticalAlignment,
        TextureLinearFilter = sample.TextureLinearFilter,
        BarSubtexture = sample.BarSubtexture,
        UnlitBarColor = sample.UnlitBarColor,
        LitBarColor = color,
        LitBarColor2 = color,
        IsHitTestVisible = false
    };

    public void Refresh(float hydration, bool visible)
    {
        _bar.IsVisible = visible;
        _bar.Value = hydration / 100f;
    }

    public static void Flash(ComponentGui gui)
        => gui.FoodBarWidget.ParentWidget.Children.Find<ValueBarWidget>("LivingWilds.WaterBar", false)?.Flash(10);

    public static void DisposeTexture()
    {
        _drop?.Texture.Dispose();
        _drop = null;
    }

    private static Subtexture CreateDrop()
    {
        // Draw a droplet with a dark outline and two shades. The value bar applies the water tint.
        string[] rows =
        [
            "................",
            ".......##.......",
            "......#++#......",
            "......#++#......",
            ".....#++++#.....",
            ".....#++oo#.....",
            "....#+w+ooo#....",
            "....#+w+ooo#....",
            "...#++w+oooo#...",
            "...#++++oooo#...",
            "...#++++oooo#...",
            "...#+++ooooo#...",
            "....#oooooo#....",
            ".....######.....",
            "................",
            "................"
        ];
        var image = new Image(rows[0].Length, rows.Length);
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                Color color = rows[y][x] switch
                {
                    '#' => new Color(28, 35, 46),
                    'w' => Color.White,
                    '+' => new Color(222, 240, 252),
                    'o' => new Color(136, 175, 224),
                    _ => Color.Transparent
                };
                image.SetPixel(x, y, color);
            }
        }
        return new Subtexture(Texture2D.Load(image, 1), Vector2.Zero, Vector2.One);
    }

    public static void RefreshStats(VitalStatsWidget widget, float hydration, HydrationFactors factors)
    {
        StatsWidgets stats = Stats.GetValue(widget, InsertStatsRows);
        stats.Bar.Value = hydration / 100f;
        stats.FactorLabel.Text = string.Format(CultureInfo.InvariantCulture, "x {0:0.00}", factors.Total);
    }

    private static StatsWidgets InsertStatsRows(VitalStatsWidget widget)
    {
        ValueBarWidget foodBar = widget.Children.Find<ValueBarWidget>("FoodValueBar", true);
        LinkWidget foodLabel = widget.Children.Find<LinkWidget>("FoodLink", true);
        var foodFrame = (CanvasWidget)foodBar.ParentWidget;
        var foodRow = (StackPanelWidget)foodFrame.ParentWidget;
        LinkWidget label = CopyLink(foodLabel, "LivingWilds.StatsLabel");
        label.IsHitTestVisible = false;
        ValueBarWidget bar = CreateBar("LivingWilds.StatsBar", foodBar, Blue);
        float rowHeight = InsertRow(foodRow, "LivingWilds.StatsRow", label, CopyFrame(foodFrame, bar));

        LabelWidget hungerValue = widget.Children.Find<LabelWidget>("HungerLabel", true);
        LinkWidget hungerLink = widget.Children.Find<LinkWidget>("HungerLink", true);
        var hungerFrame = (CanvasWidget)hungerValue.ParentWidget;
        var hungerRow = (StackPanelWidget)hungerFrame.ParentWidget;
        LinkWidget factorLink = CopyLink(hungerLink, "LivingWilds.FactorLink");
        factorLink.m_clickableWidget.OnClick += () => ShowFactorDialog(widget.m_componentPlayer);
        var factorLabel = new LabelWidget
        {
            Name = "LivingWilds.FactorLabel",
            Size = hungerValue.Size,
            Font = hungerValue.Font,
            FontScale = hungerValue.FontScale,
            TextAnchor = hungerValue.TextAnchor,
            Color = hungerValue.Color,
            DropShadow = hungerValue.DropShadow,
            HorizontalAlignment = hungerValue.HorizontalAlignment,
            VerticalAlignment = hungerValue.VerticalAlignment
        };
        float factorRowHeight = InsertRow(hungerRow, "LivingWilds.FactorRow", factorLink, CopyFrame(hungerFrame, factorLabel));

        widget.Size = new Vector2(widget.Size.X, widget.Size.Y + Math.Max(rowHeight, factorRowHeight));
        hungerRow.ParentWidget.VerticalAlignment = WidgetAlignment.Near;
        return new StatsWidgets(bar, factorLabel);
    }

    private static LinkWidget CopyLink(LinkWidget sample, string name) => new()
    {
        Name = name,
        Text = "水分",
        Size = sample.Size,
        Font = sample.Font,
        FontScale = sample.FontScale,
        TextAnchor = sample.TextAnchor,
        Color = sample.Color,
        DropShadow = sample.DropShadow,
        HorizontalAlignment = sample.HorizontalAlignment,
        VerticalAlignment = sample.VerticalAlignment,
        IsHitTestVisible = sample.IsHitTestVisible
    };

    private static CanvasWidget CopyFrame(CanvasWidget sample, Widget content)
    {
        var border = sample.Children.Find<BevelledRectangleWidget>(true);
        var frame = new CanvasWidget { Size = sample.Size };
        frame.Children.Add(new BevelledRectangleWidget
        {
            BevelSize = border.BevelSize,
            CenterColor = border.CenterColor,
            BevelColor = border.BevelColor,
            AmbientLight = border.AmbientLight,
            DirectionalLight = border.DirectionalLight
        }, content);
        return frame;
    }

    private static float InsertRow(StackPanelWidget sample, string name, LinkWidget label, CanvasWidget frame)
    {
        ContainerWidget column = sample.ParentWidget;
        int insertion = column.Children.IndexOf(sample) + 1;
        Vector2 rowGap = ((CanvasWidget)column.Children[insertion]).Size;
        Vector2 labelGap = ((CanvasWidget)sample.Children[1]).Size;
        var row = new StackPanelWidget { Name = name, Direction = sample.Direction };
        row.Children.Add(label, new CanvasWidget { Size = labelGap }, frame);
        column.Children.Insert(insertion, new CanvasWidget { Size = rowGap });
        column.Children.Insert(insertion + 1, row);
        return frame.Size.Y + rowGap.Y;
    }

    private static void ShowFactorDialog(ComponentPlayer player)
    {
        if (LivingWildsLoader.World is not { } world || world.Project != player.Entity.Project)
            return;

        HydrationFactors factors = world.GetHydrationFactors(player.PlayerData);
        string sex = player.PlayerData.PlayerClass == PlayerClass.Female ? "女性" : "男性";
        float level = MathF.Floor(player.PlayerData.Level);
        string mode = LanguageControl.Get(["GameMode", factors.GameMode.ToString()]);
        ComponentLevel.Factor[] details =
        [
            new() { Description = $"性别（{sex}）", Value = factors.Sex },
            new() { Description = $"等级（{level:0}）", Value = factors.Level },
            new() { Description = $"世界模式（{mode}）", Value = factors.Mode }
        ];
        DialogsManager.ShowDialog(player.GuiWidget,
            new LevelFactorDialog("水分消耗倍率", "水分消耗速度由以下倍率相乘决定。", details, factors.Total));
    }

    private sealed record StatsWidgets(ValueBarWidget Bar, LabelWidget FactorLabel);
}
