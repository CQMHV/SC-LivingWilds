// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using System.Numerics;
using System.Text.Json;

namespace LivingWilds;

internal enum InjuryRegion : byte
{
    None,
    Head,
    Torso,
    LeftArm,
    RightArm,
    LeftLeg,
    RightLeg
}

internal readonly record struct InjurySnapshot(
    float Head, float Torso, float LeftArm, float RightArm, float LeftLeg, float RightLeg,
    byte DamagedMask, byte WoundMask)
{
    internal const float FullIntegrity = 100f;
    private const int ValidMask = (1 << (int)InjuryRegion.RightLeg) - 1;

    internal static readonly InjurySnapshot Healthy = new(
        FullIntegrity, FullIntegrity, FullIntegrity, FullIntegrity, FullIntegrity, FullIntegrity, 0, 0);

    internal float Integrity(InjuryRegion region) => region switch
    {
        InjuryRegion.Head => Head,
        InjuryRegion.Torso => Torso,
        InjuryRegion.LeftArm => LeftArm,
        InjuryRegion.RightArm => RightArm,
        InjuryRegion.LeftLeg => LeftLeg,
        InjuryRegion.RightLeg => RightLeg,
        _ => FullIntegrity
    };

    internal bool IsDamaged(InjuryRegion region) =>
        (DamagedMask & RegionFlag(region)) != 0;

    internal bool HasWound(InjuryRegion region) =>
        (WoundMask & RegionFlag(region)) != 0;

    internal int WoundCount => BitOperations.PopCount((uint)WoundMask);

    internal InjurySnapshot OpenWound(InjuryRegion region) =>
        this with { WoundMask = (byte)(WoundMask | RegionFlag(region)) };

    internal InjurySnapshot CloseWound(InjuryRegion region) =>
        this with { WoundMask = (byte)(WoundMask & ~RegionFlag(region)) };

    internal bool IsValid =>
        ((DamagedMask | WoundMask) & ~ValidMask) == 0 &&
        IsValidRegion(InjuryRegion.Head) &&
        IsValidRegion(InjuryRegion.Torso) &&
        IsValidRegion(InjuryRegion.LeftArm) &&
        IsValidRegion(InjuryRegion.RightArm) &&
        IsValidRegion(InjuryRegion.LeftLeg) &&
        IsValidRegion(InjuryRegion.RightLeg);

    internal InjurySnapshot ChangeIntegrity(InjuryRegion region, float amount) =>
        SetIntegrity(region, Math.Clamp(Integrity(region) + amount, 0f, FullIntegrity));

    internal InjurySnapshot SetIntegrity(InjuryRegion region, float value)
    {
        int flag = RegionFlag(region);
        if (flag == 0)
            return this;

        byte damage = (byte)(value == 0f ? DamagedMask | flag : DamagedMask & ~flag);
        InjurySnapshot changed = region switch
        {
            InjuryRegion.Head => this with { Head = value },
            InjuryRegion.Torso => this with { Torso = value },
            InjuryRegion.LeftArm => this with { LeftArm = value },
            InjuryRegion.RightArm => this with { RightArm = value },
            InjuryRegion.LeftLeg => this with { LeftLeg = value },
            InjuryRegion.RightLeg => this with { RightLeg = value },
            _ => this
        };
        return changed with { DamagedMask = damage };
    }

    internal bool HasRecoverableRegions =>
        CanRecover(InjuryRegion.Head) || CanRecover(InjuryRegion.Torso) ||
        CanRecover(InjuryRegion.LeftArm) || CanRecover(InjuryRegion.RightArm) ||
        CanRecover(InjuryRegion.LeftLeg) || CanRecover(InjuryRegion.RightLeg);

    internal InjurySnapshot RecoverNaturally(float amount) =>
        RecoverRegionNaturally(InjuryRegion.Head, amount)
            .RecoverRegionNaturally(InjuryRegion.Torso, amount)
            .RecoverRegionNaturally(InjuryRegion.LeftArm, amount)
            .RecoverRegionNaturally(InjuryRegion.RightArm, amount)
            .RecoverRegionNaturally(InjuryRegion.LeftLeg, amount)
            .RecoverRegionNaturally(InjuryRegion.RightLeg, amount);

    private bool CanRecover(InjuryRegion region) => Integrity(region) < FullIntegrity && !IsDamaged(region);

    private InjurySnapshot RecoverRegionNaturally(InjuryRegion region, float amount) =>
        CanRecover(region) ? ChangeIntegrity(region, amount) : this;

    private bool IsValidRegion(InjuryRegion region)
    {
        float value = Integrity(region);
        if (!float.IsFinite(value) || value is < 0f or > FullIntegrity)
            return false;
        return IsDamaged(region) == (value == 0f);
    }

    private static int RegionFlag(InjuryRegion region) =>
        region is >= InjuryRegion.Head and <= InjuryRegion.RightLeg ? 1 << ((int)region - 1) : 0;
}

internal sealed class BodyInjuries
{
    private const float IntegrityPerFullHealth = 300f;
    private const float WoundHealthLoss = 0.10f;
    private const float WoundChance = 0.20f;
    private const float DamagedWoundChance = 0.30f;
    private const float HealthLossTolerance = 1e-6f;
    internal const float BleedHealthLoss = 0.02f;
    internal const double BleedInterval = 10d;
    // Use the native regeneration rates independently of the player's actual health gain.
    private const float AwakeRecovery = InjurySnapshot.FullIntegrity / 900f;
    private const float SleepingRecovery = InjurySnapshot.FullIntegrity / 600f;
    private const float HarmlessRecovery = InjurySnapshot.FullIntegrity / 60f;

    private static readonly InjuryRegion[] TreatmentOrder =
    [
        InjuryRegion.Head,
        InjuryRegion.Torso,
        InjuryRegion.RightArm,
        InjuryRegion.LeftArm,
        InjuryRegion.LeftLeg,
        InjuryRegion.RightLeg
    ];

    private readonly LivingWildsWorld _world;
    private readonly WorkType _mode;
    private readonly SubsystemGameInfo _gameInfo;
    private readonly string? _savePath;
    private readonly Dictionary<string, SavedInjury> _states = new();
    private readonly Dictionary<string, InjurySnapshot> _lastPushed = new();
    private readonly Game.Random _woundRandom = new();
    private (Guid Player, ushort EntityId, InjurySnapshot Snapshot)? _remote;
    private bool _dirty;

    internal BodyInjuries(LivingWildsWorld world, WorkType mode, SubsystemGameInfo gameInfo)
    {
        _world = world;
        _mode = mode;
        _gameInfo = gameInfo;
        if (_world.IsAuthoritative)
        {
            _savePath = Storage.CombinePaths(gameInfo.DirectoryName, "LivingWildsInjuries.json");
            Load();
        }
    }

    internal InjurySnapshot Get(ComponentPlayer player)
    {
        TryGet(player, out InjurySnapshot snapshot);
        return snapshot;
    }

    internal bool TryGet(ComponentPlayer player, out InjurySnapshot snapshot)
    {
        snapshot = InjurySnapshot.Healthy;
        if (!TracksInjuries(player))
            return false;

        if (_world.IsAuthoritative)
        {
            if (_states.TryGetValue(LivingWildsWorld.PlayerKey(player.PlayerData), out SavedInjury state))
                snapshot = state.Snapshot;
            return true;
        }

        if (_remote is not { } remote || remote.Player != player.PlayerData.PlayerGUID ||
            remote.EntityId != player.Entity.EntityId)
            return false;
        snapshot = remote.Snapshot;
        return true;
    }

    internal void RecordHit(ComponentPlayer player, InjuryRegion region, float healthLost)
    {
        if (!_world.IsAuthoritative || !TracksInjuries(player) ||
            !float.IsFinite(healthLost) || healthLost <= 0f || region is < InjuryRegion.Head or > InjuryRegion.RightLeg)
            return;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            state = new SavedInjury(InjurySnapshot.Healthy, 0d);
        InjurySnapshot previous = state.Snapshot;
        InjurySnapshot next = ApplyImpact(previous, region, healthLost);
        CommitUpdate(player, key, state, previous, next);
    }

    internal void RecordFall(ComponentPlayer player, float leftHealthLost, float rightHealthLost)
    {
        if (!_world.IsAuthoritative || !TracksInjuries(player))
            return;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            state = new SavedInjury(InjurySnapshot.Healthy, 0d);
        InjurySnapshot previous = state.Snapshot;
        InjurySnapshot next = previous;
        if (float.IsFinite(leftHealthLost) && leftHealthLost > 0f)
            next = ApplyImpact(next, InjuryRegion.LeftLeg, leftHealthLost);
        if (float.IsFinite(rightHealthLost) && rightHealthLost > 0f)
            next = ApplyImpact(next, InjuryRegion.RightLeg, rightHealthLost);
        CommitUpdate(player, key, state, previous, next);
    }

    private InjurySnapshot ApplyImpact(InjurySnapshot snapshot, InjuryRegion region, float healthLost)
    {
        float woundChance = snapshot.IsDamaged(region) ? DamagedWoundChance : WoundChance;
        InjurySnapshot updated = snapshot.ChangeIntegrity(region, -healthLost * IntegrityPerFullHealth);
        if (!snapshot.HasWound(region) && RollWound(healthLost, woundChance))
            updated = updated.OpenWound(region);
        return updated;
    }

    private void CommitUpdate(ComponentPlayer player, string key, SavedInjury state,
        InjurySnapshot previous, InjurySnapshot next)
    {
        if (next == previous)
            return;

        double bleedTimeRemaining = previous.WoundMask == 0 && next.WoundMask != 0
            ? BleedInterval : state.BleedTimeRemaining;
        _states[key] = new SavedInjury(next, bleedTimeRemaining);
        _dirty = true;
        if (next.DamagedMask != previous.DamagedMask)
            InjuryEffects.ClampHealth(player);
        Push(player.PlayerData, player.Entity.EntityId, next);
    }

    private bool RollWound(float healthLost, float chance) =>
        healthLost >= WoundHealthLoss - HealthLossTolerance && _woundRandom.Bool(chance);

    internal bool TryTreatWound(ComponentPlayer player, Func<bool> consumeBandage, Func<bool> succeeds)
    {
        if (!_world.IsAuthoritative || !TracksInjuries(player) || player.ComponentHealth.Health <= 0f ||
            !ReferenceEquals(player.PlayerData.ComponentPlayer, player))
            return false;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            return false;

        foreach (InjuryRegion region in TreatmentOrder)
        {
            if (!state.Snapshot.HasWound(region))
                continue;
            if (!consumeBandage() || !succeeds())
                return false;

            InjurySnapshot next = state.Snapshot.CloseWound(region);
            if (next == InjurySnapshot.Healthy)
                _states.Remove(key);
            else
                _states[key] = new SavedInjury(next, next.WoundMask == 0 ? 0d : state.BleedTimeRemaining);
            _dirty = true;
            Push(player.PlayerData, player.Entity.EntityId, next);
            return true;
        }

        return false;
    }

    internal bool TryRepairDamagedRegion(ComponentPlayer player, float integrity, Func<bool> consumeKit)
    {
        if (!(integrity is > 0f and <= InjurySnapshot.FullIntegrity) ||
            !_world.IsAuthoritative || !TracksInjuries(player) || player.ComponentHealth.Health <= 0f ||
            !ReferenceEquals(player.PlayerData.ComponentPlayer, player))
            return false;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            return false;

        foreach (InjuryRegion region in TreatmentOrder)
        {
            if (!state.Snapshot.IsDamaged(region))
                continue;
            if (!consumeKit())
                return false;

            InjurySnapshot next = state.Snapshot.SetIntegrity(region, integrity);
            _states[key] = state with { Snapshot = next };
            _dirty = true;
            Push(player.PlayerData, player.Entity.EntityId, next);
            return true;
        }

        return false;
    }

    internal void Update(ComponentPlayer player)
    {
        if (!_world.IsAuthoritative || player.ComponentHealth.Health <= 0f)
            return;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            return;

        // A loaded player can have a saved head or torso injury before the first hit.
        if (state.Snapshot.IsDamaged(InjuryRegion.Head) || state.Snapshot.IsDamaged(InjuryRegion.Torso))
            InjuryEffects.ClampHealth(player);

        float elapsed = _gameInfo.TotalElapsedGameTimeDelta;
        if (!float.IsFinite(elapsed) || elapsed <= 0f)
            return;
        if (state.Snapshot.WoundMask != 0)
        {
            double remaining = state.BleedTimeRemaining - elapsed;
            double ticks = 0d;
            if (remaining <= 0d)
            {
                ticks = Math.Floor(-remaining / BleedInterval) + 1d;
                remaining = BleedInterval - (-remaining % BleedInterval);
            }

            state = state with { BleedTimeRemaining = remaining };
            _states[key] = state;
            _dirty = true;
            if (ticks > 0d)
            {
                float damage = (float)Math.Min(ticks * state.Snapshot.WoundCount * BleedHealthLoss, 1d);
                player.ComponentHealth.Injure(damage, null!, false, "失血过多");
                if (player.ComponentHealth.Health <= 0f)
                    return;
            }
        }

        if (!state.Snapshot.HasRecoverableRegions)
            return;

        float amount = NaturalRecoveryRate(player) * elapsed;
        if (!float.IsFinite(amount) || amount <= 0f)
            return;

        InjurySnapshot next = state.Snapshot.RecoverNaturally(amount);
        if (next == state.Snapshot)
            return;
        if (next == InjurySnapshot.Healthy)
            _states.Remove(key);
        else
            _states[key] = state with { Snapshot = next };
        _dirty = true;
        if (next == InjurySnapshot.Healthy || ShouldPushRecovery(key, next))
            Push(player.PlayerData, player.Entity.EntityId, next);
    }

    internal enum RecoveryState { None, Harmless, Sleeping, Awake, Hungry }

    internal static RecoveryState GetRecoveryState(ComponentPlayer player)
    {
        GameMode mode = player.Project.FindSubsystem<SubsystemGameInfo>(true).WorldSettings.GameMode;
        if (mode == GameMode.Harmless)
            return RecoveryState.Harmless;
        if (player.ComponentSleep.SleepFactor == 1f && player.ComponentVitalStats.Food > 0f)
            return RecoveryState.Sleeping;
        return player.ComponentVitalStats.Food > 0.5f ? RecoveryState.Awake : RecoveryState.Hungry;
    }

    private bool ShouldPushRecovery(string key, InjurySnapshot next)
    {
        if (!_lastPushed.TryGetValue(key, out InjurySnapshot previous))
            return true;
        foreach (var (region, _) in InjuryHud.Regions)
        {
            if (InjuryHud.GetCondition(previous, region) != InjuryHud.GetCondition(next, region) ||
                (int)MathF.Floor(previous.Integrity(region)) != (int)MathF.Floor(next.Integrity(region)))
                return true;
        }
        return false;
    }

    private float NaturalRecoveryRate(ComponentPlayer player)
    {
        ComponentSleep sleep = player.ComponentSleep;
        float rate = GetRecoveryState(player) switch
        {
            RecoveryState.Harmless => HarmlessRecovery,
            RecoveryState.Sleeping => SleepingRecovery,
            RecoveryState.Awake => AwakeRecovery,
            _ => 0f
        };
        if (_mode == WorkType.Server && sleep.IsSleeping && sleep.m_subsystemUpdate.UpdatesPerFrame == 1)
            rate *= _gameInfo.WorldSettings.RecoverFator;
        return rate;
    }

    internal void Reset(PlayerData player)
    {
        string key = LivingWildsWorld.PlayerKey(player);
        _lastPushed.Remove(key);
        if (!_states.Remove(key))
            return;
        _dirty = true;
        if (player.ComponentPlayer is { } component)
            Push(player, component.Entity.EntityId, InjurySnapshot.Healthy);
    }

    internal void ReplyToPoll(NetNode node, Client recipient, ComponentPlayer player) =>
        node.QueuePackage(LivingWildsMessage.Injuries(recipient, player.PlayerData.PlayerGUID,
            player.Entity.EntityId, Get(player)));

    internal void Receive(ComponentPlayer player, Guid playerGuid, ushort entityId, InjurySnapshot snapshot)
    {
        if (player.PlayerData.PlayerGUID == playerGuid && player.Entity.EntityId == entityId && snapshot.IsValid)
            _remote = (playerGuid, entityId, snapshot);
    }

    internal void Flush()
    {
        if (_savePath is null || !_dirty)
            return;
        try
        {
            Storage.WriteAllTextAtomic(_savePath, JsonSerializer.Serialize(_states));
            _dirty = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"[LivingWilds] Could not save body injuries: {exception.Message}");
        }
    }

    private void Load()
    {
        if (_savePath is null || !Storage.FileExists(_savePath))
            return;
        try
        {
            var states = JsonSerializer.Deserialize<Dictionary<string, SavedInjury>>(Storage.ReadAllText(_savePath));
            if (states is null)
                return;
            foreach ((string key, SavedInjury value) in states)
                if (value.IsValid && value.Snapshot != InjurySnapshot.Healthy)
                    _states[key] = value;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning($"[LivingWilds] Could not load body injuries: {exception.Message}");
        }
    }

    private bool TracksInjuries(ComponentPlayer player) =>
        ReferenceEquals(player.Entity?.Project, _world.Project) && player.PlayerData is not null &&
        _world.UsesHydration(player);

    private void Push(PlayerData player, ushort entityId, InjurySnapshot snapshot)
    {
        _lastPushed[LivingWildsWorld.PlayerKey(player)] = snapshot;
        if (_mode == WorkType.Server && player.Client is { State: ClientState.Playing, IsLocalRemote: false } recipient)
            CommonLib.Net?.QueuePackage(LivingWildsMessage.Injuries(recipient, player.PlayerGUID, entityId, snapshot));
    }

    private readonly record struct SavedInjury(InjurySnapshot Snapshot, double BleedTimeRemaining)
    {
        internal bool IsValid => Snapshot.IsValid && double.IsFinite(BleedTimeRemaining) &&
            (Snapshot.WoundMask == 0 ? BleedTimeRemaining == 0d : BleedTimeRemaining is > 0d and <= BleedInterval);
    }
}
