// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using GameEntitySystem;
using System.Text.Json;

namespace LivingWilds;

internal enum DrinkResult : byte
{
    None, Raw, Boiled, Sick, SplitStack
}

internal enum ThirstWarning : byte
{
    None, Thirsty, VeryThirsty, SeverelyThirsty, Dehydrated
}

internal readonly record struct HydrationFactors(float Sex, float Level, float Mode, GameMode GameMode)
{
    internal float Total => Sex * Level * Mode;
}

internal sealed class LivingWildsWorld : IUpdateable
{
    private const float Maximum = 100f;
    internal const float InitialHydration = 80f;
    // Match the native food costs for time, movement, digging and jumping.
    private const float RestCost = Maximum / 2880f;
    private const float SwimMovementCost = Maximum / 1440f;
    private const float JumpCost = Maximum / 1200f;
    private const double DamageInterval = 50.0;
    private const double ReminderInterval = 240.0;
    private const double ReminderOffset = 13.0;
    private const float SleepingDehydrationDamage = 0.05f;
    private const float AwakeDehydrationDamage = 2f * SleepingDehydrationDamage;
    private const float SaveInterval = 15f;

    private readonly SubsystemPlayers _players;
    private readonly SubsystemGameInfo _gameInfo;
    private readonly SubsystemTime _time;
    private readonly string? _savePath;
    private readonly Dictionary<string, PlayerHydration> _states = new();
    private readonly WorkType _mode;
    private bool _dirty;
    private float _saveTime;
    private double _nextPoll;
    private float _remoteHydration = InitialHydration;

    internal BodyInjuries Injuries { get; }
    public Project Project { get; }
    public UpdateOrder UpdateOrder => UpdateOrder.Default;
    public bool IsAuthoritative => _mode != WorkType.Client;

    public LivingWildsWorld(Project project, WorkType mode)
    {
        Project = project;
        _mode = mode;
        _players = project.FindSubsystem<SubsystemPlayers>();
        _gameInfo = project.FindSubsystem<SubsystemGameInfo>();
        _time = project.FindSubsystem<SubsystemTime>();
        Injuries = new BodyInjuries(this, mode, _gameInfo);
        if (IsAuthoritative)
        {
            _savePath = Storage.CombinePaths(_gameInfo.DirectoryName, "LivingWilds.json");
            Load();
        }
    }

    public float GetHydration(ComponentPlayer player)
        => IsAuthoritative ? State(player.PlayerData).Hydration : _remoteHydration;

    public bool UsesHydration(ComponentPlayer player)
    {
        GameMode mode = CommonLib.GetEffectiveGameMode(player.PlayerData);
        return mode != GameMode.Creative &&
            (mode != GameMode.Adventure || _gameInfo.WorldSettings.AreAdventureSurvivalMechanicsEnabled);
    }

    public void Update(float dt)
    {
        if (!IsAuthoritative)
        {
            if (_players.MainPlayer is not null && Time.RealTime >= _nextPoll && CommonLib.Net is { } client)
            {
                _nextPoll = Time.RealTime + 1.5;
                client.QueuePackage(LivingWildsMessage.Poll());
            }
            return;
        }

        FoodStackAging.SeparateReady(Project);
        bool damageTick = _time.PeriodicGameTimeEvent(DamageInterval, 0.0);
        bool reminderTick = _time.PeriodicGameTimeEvent(ReminderInterval, ReminderOffset);
        float elapsed = _time.GameTimeDelta;
        foreach (ComponentPlayer player in _players.ComponentPlayers)
        {
            if (player.ComponentHealth.Health <= 0f || !UsesHydration(player))
                continue;
            if (_mode == WorkType.Server && !player.PlayerData.IsMainPlayer &&
                player.PlayerData.Client is not { State: ClientState.Playing })
                continue;

            Injuries.Update(player);
            if (player.ComponentHealth.Health <= 0f)
                continue;

            PlayerHydration state = State(player.PlayerData);
            float previous = state.Hydration;
            state.Hydration = Math.Max(0f, previous - GetDepletion(player, elapsed));
            _dirty |= state.Hydration != previous;
            if (state.Hydration <= 0f)
            {
                if (damageTick)
                {
                    float damage = player.ComponentSleep.IsSleeping ? SleepingDehydrationDamage : AwakeDehydrationDamage;
                    player.ComponentHealth.Injure(damage, null!, false, "脱水");
                    Warn(player, state.Hydration, ThirstWarning.Dehydrated);
                }

                continue;
            }

            if (!player.ComponentSleep.IsSleeping)
            {
                bool remind = reminderTick && !player.ComponentSickness.IsSick;
                ThirstWarning warning = GetLowWaterWarning(previous, state.Hydration, remind);
                if (warning != ThirstWarning.None)
                    Warn(player, state.Hydration, warning);
            }
        }

        _saveTime += dt;
        if (_saveTime >= SaveInterval)
            Flush();
    }

    private static ThirstWarning GetLowWaterWarning(float previous, float hydration, bool remind) => hydration switch
    {
        < 10f when remind || previous >= 10f => ThirstWarning.SeverelyThirsty,
        < 25f when remind || previous >= 25f => ThirstWarning.VeryThirsty,
        < 50f when remind || previous >= 50f => ThirstWarning.Thirsty,
        _ => ThirstWarning.None
    };

    private void Warn(ComponentPlayer player, float hydration, ThirstWarning warning)
    {
        if (_mode == WorkType.Server && player.PlayerData.Client is { State: ClientState.Playing, IsLocalRemote: false } client)
            CommonLib.Net?.QueuePackage(LivingWildsMessage.Warning(client, hydration, warning));
        else
            ReportWarning(player, warning);
    }

    private static void ReportWarning(ComponentPlayer player, ThirstWarning warning)
    {
        string? text = warning switch
        {
            ThirstWarning.Thirsty => "你口渴了。",
            ThirstWarning.VeryThirsty => "你很渴。",
            ThirstWarning.SeverelyThirsty => "你渴得厉害。",
            ThirstWarning.Dehydrated => "你正在脱水！",
            _ => null
        };
        if (text is null || player.PlayerData.GameWidget is null)
            return;

        ComponentGui gui = player.ComponentGui;
        gui.DisplaySmallMessage(text, Color.White, true, warning is ThirstWarning.VeryThirsty or ThirstWarning.SeverelyThirsty);
        if (warning == ThirstWarning.Dehydrated)
            HydrationHud.Flash(gui);
    }

    private float GetDepletion(ComponentPlayer player, float elapsed)
    {
        ComponentBody body = player.ComponentBody;
        ComponentLocomotion locomotion = player.ComponentLocomotion;
        float eyeHeight = player.ComponentCreatureModel.EyePosition.Y - body.Position.Y;
        bool swimming = body.ImmersionDepth > eyeHeight ||
            (body.ImmersionFactor > 0.33f && !body.StandingOnValue.HasValue);

        float movement = locomotion.LastWalkOrder?.Length() ?? 0f;
        float moveRate = swimming ? SwimMovementCost : RestCost;
        float effectiveMovement = swimming ? movement : Sprinting.GetHydrationMovement(player, movement);
        float jump = locomotion.LastJumpOrder;

        float multiplier = GetHydrationFactors(player.PlayerData).Total;
        if (_mode == WorkType.Server && player.ComponentSleep.IsSleeping &&
            player.ComponentSleep.m_subsystemUpdate.UpdatesPerFrame == 1)
            multiplier *= _gameInfo.WorldSettings.RecoverFator;

        float exertion = player.ComponentMiner.DigCellFace.HasValue ? RestCost : 0f;
        float cost = elapsed * (RestCost + effectiveMovement * moveRate + exertion)
            + jump * JumpCost;
        return cost * multiplier;
    }

    internal HydrationFactors GetHydrationFactors(PlayerData player)
    {
        float classFactor = player.PlayerClass == PlayerClass.Female ? 0.70f : 1f;
        float levelFactor = 1f - 0.01f * MathF.Floor(Math.Clamp(player.Level, 1f, 21f) - 1f);
        GameMode gameMode = _gameInfo.WorldSettings.GameMode;
        float modeFactor = gameMode switch
        {
            GameMode.Creative => 0f,
            GameMode.Harmless => 0.66f,
            GameMode.Survival => 0.75f,
            _ => 1f
        };
        return new HydrationFactors(classFactor, levelFactor, modeFactor, gameMode);
    }

    public void Reset(PlayerData player)
    {
        Injuries.Reset(player);
        _states[PlayerKey(player)] = new PlayerHydration(InitialHydration);
        _dirty = true;
        Flush();
    }

    public void ReplyToPoll(NetNode node, Client from, ComponentPlayer player)
    {
        PlayerHydration state = State(player.PlayerData);
        if (Time.RealTime < state.NextPollReply)
            return;
        state.NextPollReply = Time.RealTime + 0.75;
        node.QueuePackage(LivingWildsMessage.Snapshot(from, state.Hydration));
        Injuries.ReplyToPoll(node, from, player);
    }

    public void ReceiveSnapshot(float hydration, DrinkResult result)
    {
        if (!float.IsFinite(hydration))
            return;
        _remoteHydration = Math.Clamp(hydration, 0f, Maximum);
        if (_players.MainPlayer is { } player)
            Report(player, result);
    }

    internal void ReceiveInjuries(Guid playerGuid, ushort entityId, InjurySnapshot snapshot)
    {
        if (_players.MainPlayer is { } player)
            Injuries.Receive(player, playerGuid, entityId, snapshot);
    }

    public void ReceiveWarning(float hydration, ThirstWarning warning)
    {
        if (!float.IsFinite(hydration))
            return;
        _remoteHydration = Math.Clamp(hydration, 0f, Maximum);
        if (_players.MainPlayer is { } player)
            ReportWarning(player, warning);
    }

    internal void RestoreHydration(ComponentPlayer player, float recovery, DrinkResult result)
    {
        PlayerHydration state = State(player.PlayerData);
        float previous = state.Hydration;
        state.Hydration = Math.Min(Maximum, previous + recovery * Maximum);
        _dirty |= state.Hydration != previous;
        Flush();
        ReportConsumption(player, result);
    }

    internal void ReportConsumption(ComponentPlayer player, DrinkResult result)
    {
        Client? receiver = _mode == WorkType.Server && player.PlayerData.Client is
            { State: ClientState.Playing, IsLocalRemote: false } remote ? remote : null;
        if (receiver is not null)
            CommonLib.Net?.QueuePackage(LivingWildsMessage.Snapshot(receiver, GetHydration(player), result));
        else
            Report(player, result);
    }

    private PlayerHydration State(PlayerData player)
    {
        string key = PlayerKey(player);
        if (!_states.TryGetValue(key, out PlayerHydration? state))
            _states.Add(key, state = new PlayerHydration(InitialHydration));
        return state;
    }

    internal static string PlayerKey(PlayerData player)
        => player.PlayerGUID != Guid.Empty ? player.PlayerGUID.ToString("D") : $"local:{player.PlayerIndex}";

    private void Load()
    {
        if (_savePath is null || !Storage.FileExists(_savePath))
            return;

        try
        {
            var snapshot = JsonSerializer.Deserialize<Dictionary<string, float>>(Storage.ReadAllText(_savePath));
            if (snapshot is null)
                return;
            foreach ((string key, float value) in snapshot)
                if (float.IsFinite(value))
                    _states[key] = new PlayerHydration(Math.Clamp(value, 0f, Maximum));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning($"[LivingWilds] Could not read water levels: {exception.Message}");
        }
    }

    public void Flush()
    {
        Injuries.Flush();
        _saveTime = 0f;
        if (_savePath is null || !_dirty)
            return;

        try
        {
            string snapshot = JsonSerializer.Serialize(_states.ToDictionary(entry => entry.Key, entry => entry.Value.Hydration));
            Storage.WriteAllTextAtomic(_savePath, snapshot);
            _dirty = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"[LivingWilds] Could not save water levels: {exception.Message}");
        }
    }

    private static void Report(ComponentPlayer player, DrinkResult result)
    {
        string? text = result switch
        {
            DrinkResult.Raw => "喝下了生水。",
            DrinkResult.Boiled => "喝下了饮用水。",
            DrinkResult.Sick => "喝下生水后，你感到不适。",
            DrinkResult.SplitStack => "请先把要喝的水桶单独放在一格。",
            _ => null
        };
        if (text is not null)
            Notice(player, text);
    }

    private static void Notice(ComponentPlayer player, string text)
    {
        if (player.PlayerData.GameWidget is not null)
            player.ComponentGui.DisplaySmallMessage(text, Color.White, false, false);
    }

    private sealed class PlayerHydration(float hydration)
    {
        public float Hydration = hydration;
        public double NextPollReply;
    }
}
