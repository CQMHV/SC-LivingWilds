// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

internal sealed class BodyStatusWidget : CanvasWidget
{
    private static readonly Vector2 PanelSize = new(428f, 348f);
    private static readonly Color MutedColor = new(190, 201, 192);
    private static readonly Color CardColor = new(48, 59, 54);
    private static readonly Color CardBorder = new(76, 91, 83);
    private static readonly Vector2[] CardPositions =
    [
        new(20f, 76f), new(296f, 111f), new(20f, 162f), new(296f, 162f), new(20f, 239f)
    ];

    private readonly CanvasWidget _panel = new() { Size = PanelSize };
    private readonly BodyDiagramWidget _diagram = new(PanelSize);
    private readonly LabelWidget _maxHealth;
    private readonly List<RegionCard> _cards = [];
    private float _panelScale;

    internal BodyStatusWidget(ComponentGui gui, VitalStatsWidget stats, InjurySnapshot snapshot)
    {
        Name = "LivingWilds.BodyStatus";
        VerticalAlignment = WidgetAlignment.Center;
        Children.Add(_panel);

        _panel.Children.Add(new RectangleWidget
        {
            FillColor = new Color(36, 44, 40, 250),
            OutlineColor = new Color(110, 128, 117)
        });
        _panel.Children.Add(_diagram);

        LinkWidget style = stats.m_healthLink;
        LabelWidget title = AddLabel("部位状态", 20f, 9f, 150f, 33f);
        title.FontScale = style.FontScale;
        _maxHealth = AddLabel(string.Empty, 20f, 42f, 200f, 20f);
        _maxHealth.Color = MutedColor;

        var back = new BevelledButtonWidget
        {
            Text = "返回",
            Font = style.Font,
            FontScale = style.FontScale * 0.79f,
            Size = new Vector2(86f, 34f)
        };
        AddPositioned(back, 322f, 13f);
        back.m_clickableWidget.OnClick += () =>
        {
            if (ReferenceEquals(gui.ModalPanelWidget, this))
                gui.ModalPanelWidget = stats;
        };

        for (int index = 0; index < InjuryHud.Regions.Length; index++)
        {
            var (region, name) = InjuryHud.Regions[index];
            Vector2 position = CardPositions[index];
            var background = new RectangleWidget
            {
                Size = new Vector2(112f, 44f),
                FillColor = CardColor,
                OutlineColor = CardBorder
            };
            AddPositioned(background, position.X, position.Y);
            var indicator = new RectangleWidget
            {
                Size = new Vector2(3f, 42f),
                OutlineThickness = 0f
            };
            AddPositioned(indicator, position.X + 1f, position.Y + 1f);

            AddLabel(name, position.X + 10f, position.Y + 3f, 42f, 19f);
            LabelWidget integrity = AddLabel(string.Empty, position.X + 51f, position.Y + 3f, 53f, 19f);
            integrity.TextAnchor = TextAnchor.Right | TextAnchor.VerticalCenter;
            LabelWidget condition = AddLabel(string.Empty, position.X + 10f, position.Y + 23f, 94f, 17f);
            condition.FontScale = style.FontScale * 0.71f;
            _cards.Add(new RegionCard(region, indicator, integrity, condition));
        }

        LabelWidget hint = AddLabel("治疗依次处理头部、躯干、右臂、左臂、腿脚。", 20f, 315f, 388f, 23f);
        hint.FontScale = style.FontScale * 0.72f;
        hint.Color = MutedColor;
        Refresh(snapshot);

        LabelWidget AddLabel(string text, float x, float y, float width, float height)
        {
            var label = new LabelWidget
            {
                Text = text,
                Font = style.Font,
                FontScale = style.FontScale * 0.78f,
                DropShadow = style.DropShadow,
                TextAnchor = TextAnchor.Left | TextAnchor.VerticalCenter,
                Size = new Vector2(width, height)
            };
            AddPositioned(label, x, y);
            return label;
        }
    }

    public override void MeasureOverride(Vector2 parentAvailableSize)
    {
        _panelScale = Math.Clamp(Math.Min(parentAvailableSize.X / PanelSize.X, parentAvailableSize.Y / PanelSize.Y), 0f, 1f);
        _panel.IsVisible = _panelScale > 0f;
        if (_panel.IsVisible)
            _panel.Measure(PanelSize);
        DesiredSize = PanelSize * _panelScale;
    }

    public override void ArrangeOverride()
    {
        if (!_panel.IsVisible)
            return;

        _panel.LayoutTransform = Matrix.CreateScale(_panelScale, _panelScale, 1f);
        _panel.Arrange(Vector2.Zero, PanelSize);
    }

    internal void Refresh(InjurySnapshot snapshot)
    {
        _diagram.Refresh(snapshot);
        _maxHealth.Text = $"生命上限 {InjuryEffects.GetMaxHealth(snapshot) * 100f:0}%";
        foreach (RegionCard card in _cards)
        {
            float integrity = snapshot.Integrity(card.Region);
            InjuryHud.Condition condition = InjuryHud.GetCondition(snapshot, card.Region);
            bool bleeding = snapshot.HasWound(card.Region);

            card.Integrity.Text = integrity is > 0f and < 0.1f ? "<0.1%" : $"{integrity:0.#}%";
            string status = condition switch
            {
                InjuryHud.Condition.Damaged => "损坏",
                InjuryHud.Condition.Impaired => "受损",
                _ => integrity < InjurySnapshot.FullIntegrity ? "受伤" : "正常"
            };
            card.Condition.Text = bleeding
                ? condition == InjuryHud.Condition.Normal ? "流血" : $"{status} · 流血"
                : status;
            Color color = BodyDiagramWidget.StatusColor(snapshot, card.Region);
            card.Indicator.FillColor = color;
            card.Condition.Color = color;
        }
    }

    private void AddPositioned(Widget widget, float x, float y)
    {
        _panel.Children.Add(widget);
        _panel.SetWidgetPosition(widget, new Vector2(x, y));
    }

    private sealed record RegionCard(InjuryRegion Region, RectangleWidget Indicator, LabelWidget Integrity, LabelWidget Condition);
}
