// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

internal sealed class BodyStatusWidget : CanvasWidget
{
    private const float PanelWidth = 614f;
    private const float MinPanelHeight = 426f;
    private static readonly Color PanelShade = new(0, 0, 0, 96);
    private static readonly Color MutedColor = new(208, 208, 202);
    private static readonly Color HealthyColor = new(92, 214, 92);
    private static readonly Color LightInjuryColor = new(220, 214, 92);

    private readonly ComponentPlayer _player;
    private readonly LabelWidget _subtitle;
    private readonly List<RegionRow> _regions = [];
    private readonly MetricRow _maxHealthRow;
    private readonly MetricRow _meleeRow;
    private readonly MetricRow _digRow;
    private readonly MetricRow _accuracyRow;
    private readonly MetricRow _mobilityRow;
    private readonly MetricRow _healingRow;
    private readonly MetricRow _bleedingRow;
    private readonly MetricRow _recoveryRow;
    private readonly MetricRow _bandageRow;
    private readonly MetricRow _kitRow;

    internal BodyStatusWidget(ComponentGui gui, VitalStatsWidget stats, InjurySnapshot snapshot)
    {
        _player = gui.m_componentPlayer;
        Name = "LivingWilds.BodyStatus";
        Size = new Vector2(PanelWidth, Math.Max(stats.Size.Y, MinPanelHeight));
        HorizontalAlignment = WidgetAlignment.Center;
        VerticalAlignment = WidgetAlignment.Center;

        Children.Add(new BevelledRectangleWidget { BevelSize = 3f });

        LabelWidget titleStyle = stats.m_titleLabel;
        ValueBarWidget barStyle = stats.m_healthValueBar;
        Color linkGreen = stats.m_healthLink.Color;
        float baseScale = titleStyle.FontScale;

        var back = new BevelledButtonWidget
        {
            Text = "返回",
            Font = titleStyle.Font,
            FontScale = baseScale * 0.9f,
            Size = new Vector2(92f, 42f)
        };
        AddPositioned(back, 18f, 12f);
        back.m_clickableWidget.OnClick += () =>
        {
            if (ReferenceEquals(gui.ModalPanelWidget, this))
                gui.ModalPanelWidget = stats;
        };

        LabelWidget title = AddLabel(this, "部位状态", 124f, 12f, 366f, 26f, baseScale, Color.White,
            TextAnchor.HorizontalCenter | TextAnchor.VerticalCenter);
        title.Font = titleStyle.Font;
        _subtitle = AddLabel(this, string.Empty, 124f, 40f, 366f, 20f, baseScale * 0.85f, MutedColor,
            TextAnchor.HorizontalCenter | TextAnchor.VerticalCenter);

        for (int index = 0; index < InjuryHud.Regions.Length; index++)
        {
            var (region, name) = InjuryHud.Regions[index];
            var card = new CanvasWidget { Size = new Vector2(336f, 50f) };
            AddPositioned(card, 20f, 70f + index * 55f);
            card.Children.Add(new BevelledRectangleWidget { BevelSize = -2f, CenterColor = PanelShade });

            var accent = new RectangleWidget { Size = new Vector2(4f, 42f), OutlineThickness = 0f };
            AddChild(card, accent, 4f, 4f);

            AddLabel(card, name, 14f, 3f, 52f, 22f, baseScale * 0.9f, Color.White, TextAnchor.Left | TextAnchor.VerticalCenter);
            LabelWidget condition = AddLabel(card, string.Empty, 68f, 3f, 182f, 22f, baseScale * 0.82f, HealthyColor, TextAnchor.Left | TextAnchor.VerticalCenter);
            LabelWidget integrity = AddLabel(card, string.Empty, 252f, 3f, 72f, 22f, baseScale * 0.88f, Color.White, TextAnchor.Right | TextAnchor.VerticalCenter);

            var barFrame = new CanvasWidget { Size = new Vector2(158f, 20f) };
            AddChild(card, barFrame, 14f, 26f);
            barFrame.Children.Add(new BevelledRectangleWidget { BevelSize = -2f, CenterColor = Color.Transparent });
            var bar = new ValueBarWidget
            {
                LayoutDirection = LayoutDirection.Horizontal,
                BarsCount = 10,
                HalfBars = true,
                BarBlending = false,
                BarSize = new Vector2(14f, 14f),
                BarSubtexture = barStyle.BarSubtexture,
                UnlitBarColor = barStyle.UnlitBarColor,
                HorizontalAlignment = WidgetAlignment.Center,
                VerticalAlignment = WidgetAlignment.Center,
                IsHitTestVisible = false
            };
            barFrame.Children.Add(bar);

            LabelWidget effect = AddLabel(card, string.Empty, 178f, 25f, 146f, 21f, baseScale * 0.76f, MutedColor, TextAnchor.Right | TextAnchor.VerticalCenter);
            _regions.Add(new RegionRow(region, name, accent, condition, integrity, bar, effect));
        }

        var effectsPanel = new CanvasWidget { Size = new Vector2(224f, 190f) };
        AddPositioned(effectsPanel, 370f, 70f);
        effectsPanel.Children.Add(new BevelledRectangleWidget { BevelSize = -2f, CenterColor = PanelShade });
        AddLabel(effectsPanel, "伤势影响", 12f, 6f, 200f, 24f, baseScale * 0.9f, linkGreen, TextAnchor.Left | TextAnchor.VerticalCenter);

        _maxHealthRow = AddMetricRow(effectsPanel, "生命上限", 34f, 21f);
        _meleeRow = AddMetricRow(effectsPanel, "近战伤害", 55f, 21f);
        _digRow = AddMetricRow(effectsPanel, "挖掘速度", 76f, 21f);
        _accuracyRow = AddMetricRow(effectsPanel, "近战命中", 97f, 21f);
        _mobilityRow = AddMetricRow(effectsPanel, "移动速度", 118f, 21f);
        _healingRow = AddMetricRow(effectsPanel, "自然回血", 139f, 21f);
        _bleedingRow = AddMetricRow(effectsPanel, "流血失血", 160f, 21f);

        var recoveryPanel = new CanvasWidget { Size = new Vector2(224f, 126f) };
        AddPositioned(recoveryPanel, 370f, 268f);
        recoveryPanel.Children.Add(new BevelledRectangleWidget { BevelSize = -2f, CenterColor = PanelShade });
        AddLabel(recoveryPanel, "恢复与治疗", 12f, 6f, 200f, 24f, baseScale * 0.9f, linkGreen, TextAnchor.Left | TextAnchor.VerticalCenter);

        _recoveryRow = AddMetricRow(recoveryPanel, "部位恢复", 36f, 24f);
        _bandageRow = AddMetricRow(recoveryPanel, "绷带止血", 64f, 24f);
        _kitRow = AddMetricRow(recoveryPanel, "医疗修复", 92f, 24f);

        AddLabel(this, "治疗顺序：头 → 躯干 → 右臂 → 左臂 → 左腿 → 右腿 · 受损 ≤50% · 损坏 0%",
            20f, 399f, 574f, 20f, baseScale * 0.76f, MutedColor,
            TextAnchor.HorizontalCenter | TextAnchor.VerticalCenter);

        Refresh(snapshot);

        LabelWidget AddLabel(CanvasWidget parent, string text, float x, float y, float width, float height,
            float fontScale, Color color, TextAnchor anchor)
        {
            var label = new LabelWidget
            {
                Text = text,
                Font = titleStyle.Font,
                FontScale = fontScale,
                DropShadow = titleStyle.DropShadow,
                Color = color,
                TextAnchor = anchor,
                Ellipsis = true,
                Size = new Vector2(width, height)
            };
            AddChild(parent, label, x, y);
            return label;
        }

        MetricRow AddMetricRow(CanvasWidget parent, string caption, float y, float height)
        {
            AddLabel(parent, caption, 12f, y, 74f, height, baseScale * 0.8f, MutedColor, TextAnchor.Left | TextAnchor.VerticalCenter);
            LabelWidget value = AddLabel(parent, string.Empty, 88f, y, 124f, height, baseScale * 0.8f, Color.White, TextAnchor.Right | TextAnchor.VerticalCenter);
            return new MetricRow(value);
        }
    }

    internal void Refresh(InjurySnapshot snapshot)
    {
        float maxHealth = InjuryEffects.GetMaxHealth(snapshot);
        float currentHealth = Math.Clamp(_player.ComponentHealth.Health, 0f, 1f);
        _subtitle.Text = $"{_player.PlayerData.Name} · 生命 {currentHealth * 100f:0}% / 上限 {maxHealth * 100f:0}%";

        BodyInjuries.RecoveryState recoveryState = BodyInjuries.GetRecoveryState(_player);
        bool recoveryActive = recoveryState is BodyInjuries.RecoveryState.Harmless
            or BodyInjuries.RecoveryState.Sleeping or BodyInjuries.RecoveryState.Awake;

        foreach (RegionRow row in _regions)
        {
            float integrity = snapshot.Integrity(row.Region);
            InjuryHud.Condition condition = InjuryHud.GetCondition(snapshot, row.Region);
            bool bleeding = snapshot.HasWound(row.Region);
            Color statusColor = GetStatusColor(integrity, condition, bleeding);

            row.Accent.FillColor = statusColor;
            row.Bar.Value = integrity / InjurySnapshot.FullIntegrity;
            row.Bar.LitBarColor = statusColor;
            row.Bar.LitBarColor2 = statusColor;
            row.Integrity.Text = FormatIntegrity(integrity);
            row.Integrity.Color = integrity < InjurySnapshot.FullIntegrity ? statusColor : Color.White;

            string baseStatus = condition switch
            {
                InjuryHud.Condition.Damaged => "损坏",
                InjuryHud.Condition.Impaired => "受损",
                _ => integrity < InjurySnapshot.FullIntegrity ? "轻伤" : "正常"
            };
            row.Condition.Text = bleeding
                ? condition == InjuryHud.Condition.Normal && integrity >= InjurySnapshot.FullIntegrity ? "流血" : $"{baseStatus} · 流血"
                : baseStatus;
            row.Condition.Color = statusColor;

            row.Effect.Text = GetRegionEffectText(row.Region, integrity, condition, bleeding, recoveryActive);
            row.Effect.Color = condition == InjuryHud.Condition.Damaged || bleeding ? statusColor : MutedColor;
        }

        float armEfficiency = InjuryEffects.GetArmEfficiency(snapshot);
        float walkingPenalty = InjuryEffects.GetWalkingPenalty(snapshot);
        bool headDamaged = snapshot.IsDamaged(InjuryRegion.Head);
        bool torsoDamaged = snapshot.IsDamaged(InjuryRegion.Torso);
        int wounds = snapshot.WoundCount;

        SetMetric(_maxHealthRow, $"{maxHealth * 100f:0}%",
            maxHealth < 1f ? InjuryHud.DamagedColor : Color.White);
        SetMetric(_meleeRow, $"{armEfficiency * 100f:0}%",
            armEfficiency <= 0.5f ? InjuryHud.DamagedColor : armEfficiency < 1f ? InjuryHud.ImpairedColor : Color.White);
        SetMetric(_digRow, $"{armEfficiency * 100f:0}%",
            armEfficiency <= 0.5f ? InjuryHud.DamagedColor : armEfficiency < 1f ? InjuryHud.ImpairedColor : Color.White);
        SetMetric(_accuracyRow, headDamaged ? $"-{InjuryEffects.HeadHitChancePenalty * 100f:0}%" : "正常",
            headDamaged ? InjuryHud.DamagedColor : Color.White);
        SetMetric(_mobilityRow, walkingPenalty > 0f ? $"-{walkingPenalty * 100f:0}% · 禁奔跑" : "正常",
            walkingPenalty >= 0.5f ? InjuryHud.DamagedColor : walkingPenalty > 0f ? InjuryHud.ImpairedColor : Color.White);
        SetMetric(_healingRow, torsoDamaged ? $"{InjuryEffects.DamagedTorsoRecoveryFactor * 100f:0}%" : "100%",
            torsoDamaged ? InjuryHud.DamagedColor : Color.White);
        SetMetric(_bleedingRow, wounds == 0 ? "无" : $"{wounds}处 (-{wounds * BodyInjuries.BleedHealthLoss * 100f:0}%/10s)",
            wounds > 0 ? InjuryHud.DamagedColor : Color.White);

        string recoveryText = !snapshot.HasRecoverableRegions
            ? (snapshot.DamagedMask != 0 ? "损坏需医疗包" : "已全部完好")
            : recoveryState switch
            {
                BodyInjuries.RecoveryState.Harmless => "无害快速恢复中",
                BodyInjuries.RecoveryState.Sleeping => "睡眠恢复中",
                BodyInjuries.RecoveryState.Awake => "清醒恢复中",
                _ => "饱食不足暂停"
            };
        Color recoveryColor = !snapshot.HasRecoverableRegions
            ? (snapshot.DamagedMask != 0 ? InjuryHud.DamagedColor : HealthyColor)
            : (recoveryActive ? HealthyColor : InjuryHud.ImpairedColor);
        SetMetric(_recoveryRow, recoveryText, recoveryColor);

        string? nextWound = FirstMatchingRegionName(snapshot, static (s, r) => s.HasWound(r));
        SetMetric(_bandageRow, nextWound is null ? "无需止血" : $"优先：{nextWound}",
            nextWound is null ? MutedColor : InjuryHud.DamagedColor);

        string? nextDamaged = FirstMatchingRegionName(snapshot, static (s, r) => s.IsDamaged(r));
        SetMetric(_kitRow, nextDamaged is null ? "无损坏部位" : $"优先：{nextDamaged}",
            nextDamaged is null ? MutedColor : InjuryHud.DamagedColor);
    }

    private static string? FirstMatchingRegionName(InjurySnapshot snapshot, Func<InjurySnapshot, InjuryRegion, bool> predicate)
    {
        foreach (var (region, name) in InjuryHud.Regions)
        {
            if (predicate(snapshot, region))
                return name;
        }
        return null;
    }

    private static void SetMetric(MetricRow row, string text, Color color)
    {
        row.Value.Text = text;
        row.Value.Color = color;
    }

    private static Color GetStatusColor(float integrity, InjuryHud.Condition condition, bool bleeding) =>
        bleeding || condition == InjuryHud.Condition.Damaged ? InjuryHud.DamagedColor
        : condition == InjuryHud.Condition.Impaired ? InjuryHud.ImpairedColor
        : integrity < InjurySnapshot.FullIntegrity ? LightInjuryColor
        : HealthyColor;

    private static string FormatIntegrity(float integrity)
    {
        if (integrity <= 0f)
            return "0%";
        if (integrity >= InjurySnapshot.FullIntegrity)
            return "100%";
        if (integrity < 0.1f)
            return "<0.1%";

        float floored = MathF.Floor(integrity * 10f) / 10f;
        if (integrity > 50f && floored <= 50f)
            floored = 50.1f;
        floored = Math.Min(floored, 99.9f);
        return $"{floored:0.#}%";
    }

    private static string GetRegionEffectText(InjuryRegion region, float integrity, InjuryHud.Condition condition,
        bool bleeding, bool recoveryActive)
    {
        if (condition == InjuryHud.Condition.Damaged)
        {
            return region switch
            {
                InjuryRegion.Head => "命中-20% 血限-10%",
                InjuryRegion.Torso => "血限-10% 回血60%",
                InjuryRegion.LeftArm or InjuryRegion.RightArm => "近战-25% 挖掘-25%",
                InjuryRegion.LeftLeg or InjuryRegion.RightLeg => "移速-25% 禁奔跑",
                _ => "已损坏"
            };
        }
        if (bleeding)
            return $"每{BodyInjuries.BleedInterval:0}秒 -{BodyInjuries.BleedHealthLoss * 100f:0}%生命";
        if (condition == InjuryHud.Condition.Impaired)
            return recoveryActive ? "受损 · 恢复中" : "受损 · 暂停恢复";
        if (integrity < InjurySnapshot.FullIntegrity)
            return recoveryActive ? "自然恢复中" : "饱食不足暂停";
        return "状态完好";
    }

    private void AddPositioned(Widget widget, float x, float y) => AddChild(this, widget, x, y);

    private static void AddChild(CanvasWidget parent, Widget widget, float x, float y)
    {
        parent.Children.Add(widget);
        parent.SetWidgetPosition(widget, new Vector2(x, y));
    }

    private sealed record RegionRow(InjuryRegion Region, string Name, RectangleWidget Accent,
        LabelWidget Condition, LabelWidget Integrity, ValueBarWidget Bar, LabelWidget Effect);

    private sealed record MetricRow(LabelWidget Value);
}
