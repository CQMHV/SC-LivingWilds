// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using System.Text.Json;

namespace LivingWilds;

internal enum InjuryRegion : byte
{
    None,
    Head,
    Torso,
    LeftArm,
    RightArm,
    LowerBody
}

internal readonly record struct InjurySnapshot(
    float Head, float Torso, float LeftArm, float RightArm, float LowerBody, byte DamagedMask)
{
    internal const float FullIntegrity = 100f;
    private const float DamagedRecoveryThreshold = 50f;
    private const int ValidMask = (1 << (int)InjuryRegion.LowerBody) - 1;

    internal static readonly InjurySnapshot Healthy = new(
        FullIntegrity, FullIntegrity, FullIntegrity, FullIntegrity, FullIntegrity, 0);

    internal float Integrity(InjuryRegion region) => region switch
    {
        InjuryRegion.Head => Head,
        InjuryRegion.Torso => Torso,
        InjuryRegion.LeftArm => LeftArm,
        InjuryRegion.RightArm => RightArm,
        InjuryRegion.LowerBody => LowerBody,
        _ => FullIntegrity
    };

    internal bool IsDamaged(InjuryRegion region) =>
        (DamagedMask & RegionFlag(region)) != 0;

    internal bool IsValid =>
        (DamagedMask & ~ValidMask) == 0 &&
        IsValidRegion(InjuryRegion.Head) &&
        IsValidRegion(InjuryRegion.Torso) &&
        IsValidRegion(InjuryRegion.LeftArm) &&
        IsValidRegion(InjuryRegion.RightArm) &&
        IsValidRegion(InjuryRegion.LowerBody);

    internal InjurySnapshot ChangeIntegrity(InjuryRegion region, float amount)
    {
        int flag = RegionFlag(region);
        if (flag == 0)
            return this;

        float value = Math.Clamp(Integrity(region) + amount, 0f, FullIntegrity);
        byte damage = (byte)(value <= 0f ? DamagedMask | flag
            : value >= DamagedRecoveryThreshold ? DamagedMask & ~flag
            : DamagedMask);
        InjurySnapshot changed = region switch
        {
            InjuryRegion.Head => this with { Head = value },
            InjuryRegion.Torso => this with { Torso = value },
            InjuryRegion.LeftArm => this with { LeftArm = value },
            InjuryRegion.RightArm => this with { RightArm = value },
            InjuryRegion.LowerBody => this with { LowerBody = value },
            _ => this
        };
        return changed with { DamagedMask = damage };
    }

    internal bool HasRecoverableRegions =>
        CanRecover(InjuryRegion.Head) || CanRecover(InjuryRegion.Torso) ||
        CanRecover(InjuryRegion.LeftArm) || CanRecover(InjuryRegion.RightArm) ||
        CanRecover(InjuryRegion.LowerBody);

    internal InjurySnapshot RecoverNaturally(float amount) =>
        RecoverRegionNaturally(InjuryRegion.Head, amount)
            .RecoverRegionNaturally(InjuryRegion.Torso, amount)
            .RecoverRegionNaturally(InjuryRegion.LeftArm, amount)
            .RecoverRegionNaturally(InjuryRegion.RightArm, amount)
            .RecoverRegionNaturally(InjuryRegion.LowerBody, amount);

    private bool CanRecover(InjuryRegion region) => Integrity(region) < FullIntegrity && !IsDamaged(region);

    private InjurySnapshot RecoverRegionNaturally(InjuryRegion region, float amount) =>
        CanRecover(region) ? ChangeIntegrity(region, amount) : this;

    private bool IsValidRegion(InjuryRegion region)
    {
        float value = Integrity(region);
        if (!float.IsFinite(value) || value is < 0f or > FullIntegrity)
            return false;
        return IsDamaged(region) ? value < DamagedRecoveryThreshold : value > 0f;
    }

    private static int RegionFlag(InjuryRegion region) =>
        region is >= InjuryRegion.Head and <= InjuryRegion.LowerBody ? 1 << ((int)region - 1) : 0;
}

internal sealed class BodyInjuries
{
    private const float IntegrityPerFullHealth = 300f;
    // Use the native regeneration rates independently of the player's actual health gain.
    private const float AwakeRecovery = InjurySnapshot.FullIntegrity / 900f;
    private const float SleepingRecovery = InjurySnapshot.FullIntegrity / 600f;
    private const float HarmlessRecovery = InjurySnapshot.FullIntegrity / 60f;

    private readonly LivingWildsWorld _world;
    private readonly WorkType _mode;
    private readonly SubsystemGameInfo _gameInfo;
    private readonly string? _savePath;
    private readonly Dictionary<string, SavedInjury> _states = new();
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
            !float.IsFinite(healthLost) || healthLost <= 0f || region is < InjuryRegion.Head or > InjuryRegion.LowerBody)
            return;

        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        InjurySnapshot previous = Get(player);
        InjurySnapshot next = previous.ChangeIntegrity(region, -healthLost * IntegrityPerFullHealth);
        if (next == previous)
            return;

        _states[key] = new SavedInjury(next);
        _dirty = true;
        if (next.DamagedMask != previous.DamagedMask)
            InjuryEffects.ClampHealth(player);
        Push(player.PlayerData, player.Entity.EntityId, next);
    }

    internal void Update(ComponentPlayer player)
    {
        string key = LivingWildsWorld.PlayerKey(player.PlayerData);
        if (!_states.TryGetValue(key, out SavedInjury state))
            return;

        // A loaded player can have a saved head or torso injury before the first hit.
        if (state.Snapshot.IsDamaged(InjuryRegion.Head) || state.Snapshot.IsDamaged(InjuryRegion.Torso))
            InjuryEffects.ClampHealth(player);
        if (!state.Snapshot.HasRecoverableRegions)
            return;

        float amount = NaturalRecoveryRate(player) * _gameInfo.TotalElapsedGameTimeDelta;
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
    }

    private float NaturalRecoveryRate(ComponentPlayer player)
    {
        ComponentSleep sleep = player.ComponentSleep;
        float food = player.ComponentVitalStats.Food;
        float rate = _gameInfo.WorldSettings.GameMode == GameMode.Harmless ? HarmlessRecovery
            : sleep.SleepFactor == 1f && food > 0f ? SleepingRecovery
            : food > 0.5f ? AwakeRecovery : 0f;
        if (_mode == WorkType.Server && sleep.IsSleeping && sleep.m_subsystemUpdate.UpdatesPerFrame == 1)
            rate *= _gameInfo.WorldSettings.RecoverFator;
        return rate;
    }

    internal void Reset(PlayerData player)
    {
        if (!_states.Remove(LivingWildsWorld.PlayerKey(player)))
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
                if (value.Snapshot.IsValid && value.Snapshot != InjurySnapshot.Healthy)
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
        if (_mode == WorkType.Server && player.Client is { State: ClientState.Playing, IsLocalRemote: false } recipient)
            CommonLib.Net?.QueuePackage(LivingWildsMessage.Injuries(recipient, player.PlayerGUID, entityId, snapshot));
    }

    private readonly record struct SavedInjury(InjurySnapshot Snapshot);
}
