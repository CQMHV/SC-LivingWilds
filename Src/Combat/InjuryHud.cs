// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

internal static class InjuryHud
{
    private static readonly (InjuryRegion Region, string Name)[] Regions =
    [
        (InjuryRegion.Head, "头部"),
        (InjuryRegion.Torso, "躯干"),
        (InjuryRegion.LeftArm, "左臂"),
        (InjuryRegion.RightArm, "右臂"),
        (InjuryRegion.LowerBody, "腿和脚")
    ];

    private static readonly Color DamagedColor = new(255, 114, 103);
    private static readonly Color ImpairedColor = new(255, 201, 105);
    private static readonly ConditionalWeakTable<ComponentGui, Observation> Observations = new();
    private static readonly ConditionalWeakTable<VitalStatsWidget, StatsLink> Stats = new();

    internal static void Refresh(ComponentGui gui, InjurySnapshot snapshot)
    {
        Observations.GetOrCreateValue(gui).Refresh(gui, snapshot);
        if (gui.ModalPanelWidget is VitalStatsWidget stats)
            Stats.GetValue(stats, static widget => new StatsLink(widget)).Refresh(snapshot);
    }

    private enum Condition { Normal, Impaired, Damaged }

    private static Condition GetCondition(InjurySnapshot snapshot, InjuryRegion region) =>
        snapshot.IsDamaged(region) ? Condition.Damaged
        : snapshot.Integrity(region) <= 50f ? Condition.Impaired
        : Condition.Normal;

    private sealed class Observation
    {
        private ComponentPlayer? _player;
        private InjurySnapshot _previous;

        internal void Refresh(ComponentGui gui, InjurySnapshot snapshot)
        {
            ComponentPlayer player = gui.m_componentPlayer;
            if (!ReferenceEquals(_player, player) || player.ComponentHealth.Health <= 0f)
            {
                _player = player;
                _previous = snapshot;
                return;
            }

            if (_previous == snapshot)
                return;

            List<string>? changes = null;
            bool damaged = false;
            foreach (var (region, name) in Regions)
            {
                Condition previous = GetCondition(_previous, region);
                Condition current = GetCondition(snapshot, region);
                if (previous == current)
                    continue;

                changes ??= [];
                if (current == Condition.Damaged)
                {
                    changes.Add($"{name}已损坏");
                    damaged = true;
                }
                else if (previous == Condition.Damaged)
                    changes.Add($"{name}损坏已解除");
                else if (current == Condition.Impaired)
                    changes.Add($"{name}受损");
                else
                    changes.Add($"{name}已脱离受损状态");
            }

            _previous = snapshot;
            if (changes is not null)
                gui.DisplaySmallMessage(string.Join("，", changes) + "。",
                    damaged ? DamagedColor : Color.White, blinking: damaged, playNotificationSound: damaged);
        }
    }

    private sealed class StatsLink
    {
        private readonly VitalStatsWidget _widget;
        private readonly LinkWidget _link;
        private readonly Color _normalColor;
        private InjurySnapshot _snapshot = InjurySnapshot.Healthy;

        internal StatsLink(VitalStatsWidget widget)
        {
            _widget = widget;
            LinkWidget sample = widget.m_healthLink;
            _normalColor = sample.Color;
            _link = new LinkWidget
            {
                Name = "LivingWilds.InjuryStatus",
                Text = "部位状态",
                Size = new Vector2(120f, 44f),
                Font = sample.Font,
                FontScale = sample.FontScale,
                TextAnchor = TextAnchor.Left | TextAnchor.VerticalCenter,
                Color = _normalColor,
                DropShadow = sample.DropShadow
            };
            _link.m_clickableWidget.OnClick += ShowDetails;

            // Match the health link's styling without adding rows to either column.
            widget.Children.Add(_link);
            widget.SetWidgetPosition(_link, new Vector2(16f, 12f));
        }

        internal void Refresh(InjurySnapshot snapshot)
        {
            _snapshot = snapshot;
            Condition worst = Condition.Normal;
            foreach (var (region, _) in Regions)
            {
                Condition condition = GetCondition(snapshot, region);
                if (condition > worst)
                    worst = condition;
            }

            _link.Color = worst switch
            {
                Condition.Damaged => DamagedColor,
                Condition.Impaired => ImpairedColor,
                _ => _normalColor
            };
        }

        private void ShowDetails()
        {
            var lines = new List<string>(Regions.Length + 1)
            {
                $"生命上限 {InjuryEffects.GetMaxHealth(_snapshot) * 100f:0}%"
            };
            foreach (var (region, name) in Regions)
            {
                string status = GetCondition(_snapshot, region) switch
                {
                    Condition.Damaged => "损坏",
                    Condition.Impaired => "受损",
                    _ => "正常"
                };
                lines.Add($"{name}  {_snapshot.Integrity(region):0.#}%  {status}");
            }

            DialogsManager.ShowDialog(_widget.m_componentPlayer.GuiWidget,
                new MessageDialog("部位状态", string.Join("\n", lines), "关闭", string.Empty,
                    new Vector2(450f, 290f), null!));
        }
    }
}
