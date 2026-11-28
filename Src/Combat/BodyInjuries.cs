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
    private const float FullIntegrity = 100f;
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

    internal InjurySnapshot RecoverNaturally(float amount) =>
        RecoverRegionNaturally(InjuryRegion.Head, amount)
            .RecoverRegionNaturally(InjuryRegion.Torso, amount)
            .RecoverRegionNaturally(InjuryRegion.LeftArm, amount)
            .RecoverRegionNaturally(InjuryRegion.RightArm, amount)
            .RecoverRegionNaturally(InjuryRegion.LowerBody, amount);

    private InjurySnapshot RecoverRegionNaturally(InjuryRegion region, float amount) =>
        IsDamaged(region) ? this : ChangeIntegrity(region, amount);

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
    private const float RecoveryDelay = 30f;
    private const float IntegrityRecoveryPerSecond = 0.5f;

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
        _states[key] = new SavedInjury(next, _gameInfo.TotalElapsedGameTime + RecoveryDelay);
        _dirty = true;
        if (next.DamagedMask != previous.DamagedMask)
            InjuryEffects.ClampHealth(player);
        if (next != previous)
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

        double now = _gameInfo.TotalElapsedGameTime;
        float elapsed = _gameInfo.TotalElapsedGameTimeDelta;
        if (elapsed <= 0f || now <= state.RecoveryAfter || !CanRecover(player))
            return;

        // Only count the portion of this update after the recovery delay.
        float recoverTime = (float)Math.Min(elapsed, now - state.RecoveryAfter);
        InjurySnapshot next = state.Snapshot.RecoverNaturally(recoverTime * IntegrityRecoveryPerSecond);
        if (next == state.Snapshot)
            return;
        if (next == InjurySnapshot.Healthy)
            _states.Remove(key);
        else
            _states[key] = state with { Snapshot = next };
        _dirty = true;
    }

    private bool CanRecover(ComponentPlayer player)
    {
        if (_mode == WorkType.Server && player.ComponentSleep.IsSleeping &&
            player.ComponentSleep.m_subsystemUpdate.UpdatesPerFrame == 1 &&
            _gameInfo.WorldSettings.RecoverFator <= 0f)
            return false;
        if (_gameInfo.WorldSettings.GameMode == GameMode.Harmless)
            return true;

        float food = player.ComponentVitalStats.Food;
        return food > 0.5f || (player.ComponentSleep.SleepFactor == 1f && food > 0f);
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
                if (value.Snapshot.IsValid && value.Snapshot != InjurySnapshot.Healthy &&
                    double.IsFinite(value.RecoveryAfter) && value.RecoveryAfter >= 0d)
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

    private readonly record struct SavedInjury(InjurySnapshot Snapshot, double RecoveryAfter);
}
