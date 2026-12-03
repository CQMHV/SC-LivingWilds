// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using Engine;
using Engine.Input;
using Game;
using Game.NetWork;
using HarmonyLib;

namespace LivingWilds;

internal static class Sprinting
{
    private const string PatchOwner = "LivingWilds.Sprinting";
    internal const float SpeedMultiplier = 1.5f;
    private const float SidewaysSpeedMultiplier = 0.8f;
    private const float BackwardSpeedMultiplier = 0.6f;
    private const float StaminaDrainMultiplier = 1.5f;
    private const float WaterImmersionLimit = 0.2f;
    private const float MinEnableStamina = 0.30f;
    private const float ExhaustionStamina = 0.15f;
    private const float ExtraFoodCostRatio = SpeedMultiplier - 1f;
    private const float ExtraStaminaDrainRatio = StaminaDrainMultiplier - 1f;
    private static readonly ConditionalWeakTable<ComponentPlayer, SprintState> States = new();
    private static bool _installed;

    private sealed class SprintState
    {
        internal bool Enabled;
        internal bool Active;
        internal bool SentActive;
        internal bool RemoteActive;
    }

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not install sprinting: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 奔跑机制加载失败。");
        }
    }

    internal static void Uninstall()
    {
        if (_installed)
            RemovePatches();
        _installed = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPatches()
    {
        var harmony = new Harmony(PatchOwner);
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ComponentInput), nameof(ComponentInput.UpdateInputFromMouseAndKeyboard)),
            postfix: new HarmonyMethod(typeof(Sprinting), nameof(ReadToggleInput)));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ComponentPlayer), nameof(ComponentPlayer.Update)),
            postfix: new HarmonyMethod(typeof(Sprinting), nameof(OnPlayerUpdated)));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ComponentVitalStats), nameof(ComponentVitalStats.UpdateStamina)),
            prefix: new HarmonyMethod(typeof(Sprinting), nameof(ApplyStaminaDrain)),
            postfix: new HarmonyMethod(typeof(Sprinting), nameof(CheckExhaustion)));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ComponentVitalStats), nameof(ComponentVitalStats.UpdateFood)),
            prefix: new HarmonyMethod(typeof(Sprinting), nameof(ApplyFoodDrain)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    internal static float GetSpeedMultiplier(ComponentPlayer? player)
        => player is not null && IsActivelySprinting(player) ? SpeedMultiplier : 1f;

    internal static float ResolveNativeBackwardScale(ComponentPlayer? player)
        => player is not null && InActiveWorld(player) &&
            !player.ComponentLocomotion.IsCreativeFlyEnabled &&
            IsLocalPlayer(player)
            ? 1f
            : BackwardSpeedMultiplier;

    internal static float GetHydrationMovement(ComponentPlayer player, float nativeMovement)
        => TryGetActiveSprintWalk(player, out float walk)
            ? Math.Max(nativeMovement, walk) * SpeedMultiplier
            : nativeMovement;

    internal static void ReceiveRemoteState(ComponentPlayer player, bool active)
    {
        if (LivingWildsLoader.World is not { IsAuthoritative: true } world ||
            !ReferenceEquals(player.Entity.Project, world.Project))
            return;

        SprintState state = States.GetOrCreateValue(player);
        state.RemoteActive = active && CanMaintainBase(player) &&
            (!UsesStamina(player) || player.ComponentVitalStats.Stamina >= ExhaustionStamina);
    }

    internal static bool IsEnabled(ComponentPlayer player)
        => InActiveWorld(player) && States.TryGetValue(player, out SprintState? state) && state.Enabled;

    internal static bool CanToggleOn(ComponentPlayer player)
        => InActiveWorld(player) && IsLocalPlayer(player) && GetEnableBlockReason(player) is null;

    internal static void ToggleFromHud(ComponentPlayer player) => Toggle(player);

    private static void ReadToggleInput(ComponentInput __instance, WidgetInput input)
    {
        if (__instance.m_componentGui.ModalPanelWidget is not null ||
            DialogsManager.HasDialogs(__instance.m_componentPlayer.GuiWidget) ||
            !__instance.AllowHandleInput ||
            !input.IsKeyDownOnce(Key.Control))
            return;

        Toggle(__instance.m_componentPlayer);
    }

    private static void Toggle(ComponentPlayer player)
    {
        if (!InActiveWorld(player) || !IsLocalPlayer(player))
            return;

        SprintState state = States.GetOrCreateValue(player);
        if (state.Enabled)
        {
            Disable(player, state, "已关闭奔跑。");
            return;
        }

        if (GetEnableBlockReason(player) is { } reason)
        {
            if (reason.Length > 0)
                Notify(player, reason);
            return;
        }

        state.Enabled = true;
        Notify(player, "已开启奔跑。");
    }

    private static void OnPlayerUpdated(ComponentPlayer __instance)
    {
        if (!InActiveWorld(__instance))
            return;

        SprintState state = States.GetOrCreateValue(__instance);
        if (!IsLocalPlayer(__instance))
        {
            if (state.RemoteActive && (!CanMaintainBase(__instance) ||
                (UsesStamina(__instance) && __instance.ComponentVitalStats.Stamina < ExhaustionStamina)))
                state.RemoteActive = false;
            return;
        }

        if (!__instance.ComponentLocomotion.IsCreativeFlyEnabled &&
            __instance.ComponentLocomotion.WalkOrder is { } walkOrder)
        {
            float x = walkOrder.X * SidewaysSpeedMultiplier;
            float y = walkOrder.Y < 0f ? walkOrder.Y * BackwardSpeedMultiplier : walkOrder.Y;
            __instance.ComponentLocomotion.WalkOrder = new Vector2(x, y);
        }

        if (!state.Enabled)
        {
            state.Active = false;
            SyncClient(__instance, state);
            return;
        }

        if (!CanMaintainBase(__instance))
        {
            Disable(__instance, state);
            return;
        }

        if (UsesStamina(__instance) && __instance.ComponentVitalStats.Stamina < ExhaustionStamina)
        {
            Disable(__instance, state, "精力不足，已关闭奔跑。");
            return;
        }

        state.Active = IsSprintMovement(__instance.ComponentLocomotion.WalkOrder);
        SyncClient(__instance, state);
    }

    private static void ApplyStaminaDrain(ComponentVitalStats __instance)
    {
        if (__instance.m_componentPlayer is not { } player || !InActiveWorld(player) || !UsesStamina(player))
            return;

        if (!IsActivelySprinting(player) || !TryGetWalkMagnitude(player, out float walk))
            return;

        float dt = __instance.m_subsystemTime.GameTimeDelta;
        if (!float.IsFinite(dt) || dt <= 0f)
            return;

        float factor = 1f / MathUtils.Max(player.ComponentLevel.SpeedFactor, 0.75f);
        if (player.ComponentSickness.IsSick || player.ComponentFlu.HasFlu)
            factor *= 5f;

        float nativeDrain = (0.07f + 0.006f * factor) * walk;
        __instance.Stamina = Math.Max(0f, __instance.Stamina - ExtraStaminaDrainRatio * nativeDrain * dt);
    }

    private static void CheckExhaustion(ComponentVitalStats __instance)
    {
        if (__instance.m_componentPlayer is not { } player || !InActiveWorld(player) ||
            !IsLocalPlayer(player) || !UsesStamina(player))
            return;

        if (States.TryGetValue(player, out SprintState? state) && state.Enabled &&
            __instance.Stamina < ExhaustionStamina)
            Disable(player, state, "精力不足，已关闭奔跑。");
    }

    private static void Disable(ComponentPlayer player, SprintState state, string? notice = null)
    {
        state.Enabled = false;
        state.Active = false;
        SyncClient(player, state);
        if (notice is not null)
            Notify(player, notice);
    }

    private static void ApplyFoodDrain(ComponentVitalStats __instance)
    {
        if (__instance.m_componentPlayer is not { } player || !InActiveWorld(player) || !UsesFood(player))
            return;

        if (!TryGetActiveSprintWalk(player, out float walk))
            return;

        float dt = __instance.m_subsystemTime.GameTimeDelta;
        if (!float.IsFinite(dt) || dt <= 0f)
            return;

        float hungerFactor = player.ComponentLevel.HungerFactor;
        __instance.Food = Math.Max(0f, __instance.Food - ExtraFoodCostRatio * hungerFactor * dt * walk / 2880f);
    }

    private static bool IsActivelySprinting(ComponentPlayer player)
    {
        if (!InActiveWorld(player) || !States.TryGetValue(player, out SprintState? state))
            return false;

        bool active = IsLocalPlayer(player) ? state.Active : state.RemoteActive;
        return active && CanMaintainBase(player) &&
            (!UsesStamina(player) || player.ComponentVitalStats.Stamina >= ExhaustionStamina);
    }

    private static bool TryGetActiveSprintWalk(ComponentPlayer player, out float walk)
    {
        walk = 0f;
        if (!IsActivelySprinting(player))
            return false;

        if (TryGetWalkMagnitude(player, out walk))
            return true;

        if (!IsLocalPlayer(player))
        {
            walk = 1f;
            return true;
        }
        return false;
    }

    private static bool TryGetWalkMagnitude(ComponentPlayer player, out float walk)
    {
        Vector2? order = player.ComponentLocomotion.LastWalkOrder ?? player.ComponentLocomotion.WalkOrder;
        if (order is { } value && value.LengthSquared() > 0.01f)
        {
            walk = value.Length();
            return true;
        }
        walk = 0f;
        return false;
    }

    private static string? GetEnableBlockReason(ComponentPlayer player)
    {
        if (player.ComponentHealth.Health <= 0f || player.ComponentSleep.IsSleeping)
            return string.Empty;
        if (player.ComponentRider.Mount is not null || player.ComponentLocomotion.IsCreativeFlyEnabled ||
            player.ComponentLocomotion.LadderValue.HasValue)
            return "当前状态无法奔跑。";
        if (player.ComponentBody.TargetCrouchFactor > 0f || player.ComponentBody.IsSneaking)
            return "潜行时无法奔跑。";
        if (!InjuryEffects.CanSprint(player))
            return "腿部损坏，无法奔跑。";
        if (IsInWater(player.ComponentBody))
            return "水中无法奔跑。";
        if (UsesStamina(player) && player.ComponentVitalStats.Stamina <= MinEnableStamina)
            return "精力不足，无法奔跑。";
        return null;
    }

    private static bool CanMaintainBase(ComponentPlayer player) =>
        player.ComponentHealth.Health > 0f &&
        !player.ComponentSleep.IsSleeping &&
        player.ComponentRider.Mount is null &&
        !player.ComponentLocomotion.IsCreativeFlyEnabled &&
        !player.ComponentLocomotion.LadderValue.HasValue &&
        player.ComponentBody.TargetCrouchFactor <= 0f &&
        !player.ComponentBody.IsSneaking &&
        InjuryEffects.CanSprint(player) &&
        !IsInWater(player.ComponentBody);

    private static bool IsInWater(ComponentBody body) =>
        body.ImmersionFactor > WaterImmersionLimit ||
        (body.ImmersionFactor > 0f && !body.StandingOnValue.HasValue);

    private static bool IsSprintMovement(Vector2? walkOrder) =>
        walkOrder is { } move && move.LengthSquared() > 0.01f;

    private static bool InActiveWorld(ComponentPlayer player) =>
        LivingWildsLoader.World is { } world && ReferenceEquals(player.Entity?.Project, world.Project);

    private static bool IsLocalPlayer(ComponentPlayer player) =>
        CommonLib.WorkType == WorkType.Local || player.PlayerData.IsMainPlayer;

    private static bool UsesStamina(ComponentPlayer player) =>
        CommonLib.GetEffectiveGameMode(player.PlayerData) >= GameMode.Survival &&
        player.m_subsystemGameInfo.WorldSettings.AreAdventureSurvivalMechanicsEnabled;

    private static bool UsesFood(ComponentPlayer player) =>
        CommonLib.GetEffectiveGameMode(player.PlayerData) != GameMode.Creative &&
        player.m_subsystemGameInfo.WorldSettings.AreAdventureSurvivalMechanicsEnabled;

    private static void SyncClient(ComponentPlayer player, SprintState state)
    {
        if (CommonLib.WorkType != WorkType.Client || state.Active == state.SentActive)
            return;

        state.SentActive = state.Active;
        CommonLib.Net?.QueuePackage(LivingWildsMessage.SprintState(player.Entity.EntityId, state.Active));
    }

    private static void Notify(ComponentPlayer player, string text)
    {
        if (player.PlayerData.GameWidget is not null)
            player.ComponentGui.DisplaySmallMessage(text, Color.White, false, false);
    }
}
