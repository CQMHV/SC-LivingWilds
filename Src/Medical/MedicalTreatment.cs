// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using Game.NetWork;
using HarmonyLib;

namespace LivingWilds;

internal static class MedicalTreatment
{
    private const double LargeKitDuration = 3d;
    private const double SmallKitDuration = 6d;
    private const double BandageDuration = 2d;
    private const float LargeKitIntegrity = 60f;
    private const float SmallKitIntegrity = 40f;
    private const float InterruptionLossChance = 0.25f;
    private const float BandageSuccessChance = 0.75f;
    private static readonly Game.Random BandageRandom = new();
    private static readonly Game.Random InterruptionRandom = new();
    private static readonly ConditionalWeakTable<ComponentPlayer, UseState> Uses = new();

    private sealed class UseState
    {
        internal bool IsHolding;
        internal bool SentStart;
        internal IInventory? Inventory;
        internal int Slot = -1;
        internal int Value;
        internal int Contents => Terrain.ExtractContents(Value);
        internal double StartedAt;
        internal Client? Client;
    }

    internal static bool IsTreating(ComponentPlayer? player) =>
        player is not null && Uses.TryGetValue(player, out UseState? use) && use.Slot >= 0;

    internal static void ReceiveHolding(ComponentPlayer player, bool isHolding)
    {
        if (LivingWildsLoader.World is not { IsAuthoritative: true } world ||
            !ReferenceEquals(player.Entity.Project, world.Project))
            return;

        UseState use = Uses.GetOrCreateValue(player);
        if (!ReferenceEquals(use.Client, player.PlayerData.Client))
        {
            StopInput(world, player, use);
            use.IsHolding = false;
        }
        if (isHolding && !use.IsHolding)
            TryStart(world, player, use);
        if (!isHolding)
        {
            Advance(world, player, use);
            StopInput(world, player, use);
        }
        use.IsHolding = isHolding;
    }

    internal static IEnumerable<CodeInstruction> ReadUseInput(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo getInput = AccessTools.DeclaredPropertyGetter(typeof(ComponentInput), nameof(ComponentInput.PlayerInput));
        int read = code.FindIndex(instruction => instruction.Calls(getInput));
        if (read < 0)
            throw new InvalidOperationException("Could not locate player action input for treatment.");
        var loadPlayer = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[read]).MoveBlocksFrom(code[read]);
        code[read] = loadPlayer;
        code.Insert(read + 1, CodeInstruction.Call(typeof(MedicalTreatment), nameof(ReadInput)));
        return code;
    }

    private static PlayerInput ReadInput(ComponentInput input, ComponentPlayer player)
    {
        PlayerInput actions = input.PlayerInput;
        if (LivingWildsLoader.World is not { } world || !ReferenceEquals(player.Entity.Project, world.Project))
            return actions;

        if (CommonLib.WorkType != WorkType.Local && !player.PlayerData.IsMainPlayer)
        {
            if (world.IsAuthoritative && Uses.TryGetValue(player, out UseState? remoteUse))
                Advance(world, player, remoteUse);
            return actions;
        }

        bool hasTreatmentItem = ActiveTreatmentSlot(player) >= 0;
        if (!hasTreatmentItem && !Uses.TryGetValue(player, out _))
            return actions;

        UseState use = Uses.GetOrCreateValue(player);
        bool switchesSlot = actions.ScrollInventory != 0 || actions.SelectInventorySlot is { } selected &&
            selected != player.ComponentMiner.Inventory.ActiveSlotIndex;
        bool canUseInput = hasTreatmentItem && !switchesSlot && !actions.Drop && player.ComponentGui.ModalPanelWidget is null &&
            !DialogsManager.HasDialogs(player.GuiWidget);
        bool holding = actions.Aim.HasValue;
        if (!canUseInput)
            StopInput(world, player, use);
        else
        {
            if (holding && !use.IsHolding && TryStart(world, player, use))
            {
                if (!world.IsAuthoritative)
                {
                    CommonLib.Net?.QueuePackage(LivingWildsMessage.TreatmentRequest(player.Entity.EntityId, true));
                    use.SentStart = true;
                }
                string notice = use.Contents == BandageBlock.Index ? "正在包扎……" : "正在进行手术……";
                player.ComponentGui.DisplaySmallMessage(notice, Color.White, false, false);
            }
            Advance(world, player, use);
            if (!holding)
                StopInput(world, player, use);
        }
        use.IsHolding = holding;

        if (hasTreatmentItem)
        {
            actions.Interact = null;
            actions.Aim = null;
            if (input.IsControlledByTouch && holding)
            {
                actions.Dig = null;
                actions.Hit = null;
            }
        }
        return actions;
    }

    internal static void Interrupt(ComponentPlayer player)
    {
        if (LivingWildsLoader.World is { IsAuthoritative: true } world &&
            ReferenceEquals(player.Entity.Project, world.Project) && Uses.TryGetValue(player, out UseState? use))
            StopInput(world, player, use);
    }

    private static void StopInput(LivingWildsWorld world, ComponentPlayer player, UseState use)
    {
        int slot = use.Slot;
        use.Slot = -1;
        if (world.IsAuthoritative && slot >= 0 && use.Contents is SmallSurgeryKitBlock.Index or BandageBlock.Index &&
            use.Inventory is { } inventory && slot < inventory.SlotsCount && inventory.GetSlotCount(slot) > 0 &&
            inventory.GetSlotValue(slot) == use.Value && InterruptionRandom.Bool(InterruptionLossChance))
            inventory.RemoveSlotItems(slot, 1);

        if (!use.SentStart)
            return;
        CommonLib.Net?.QueuePackage(LivingWildsMessage.TreatmentRequest(player.Entity.EntityId, false));
        use.SentStart = false;
    }

    private static bool TryStart(LivingWildsWorld world, ComponentPlayer player, UseState use)
    {
        int slot = ActiveTreatmentSlot(player);
        use.Client = player.PlayerData.Client;
        if (slot < 0 || !CanAct(player))
            return false;

        IInventory inventory = player.ComponentMiner.Inventory;
        int value = inventory.GetSlotValue(slot);
        int contents = Terrain.ExtractContents(value);
        if (!HasTreatableInjury(world.Injuries.Get(player), contents))
            return false;

        use.Inventory = inventory;
        use.Slot = slot;
        use.Value = value;
        use.StartedAt = player.m_subsystemTime.GameTime;
        return true;
    }

    private static void Advance(LivingWildsWorld world, ComponentPlayer player, UseState use)
    {
        int slot = use.Slot;
        if (slot < 0)
            return;
        IInventory inventory = player.ComponentMiner.Inventory;
        if (!ReferenceEquals(use.Client, player.PlayerData.Client) || !ReferenceEquals(use.Inventory, inventory) ||
            ActiveTreatmentSlot(player) != slot || inventory.GetSlotValue(slot) != use.Value || !CanAct(player) ||
            !HasTreatableInjury(world.Injuries.Get(player), use.Contents))
        {
            StopInput(world, player, use);
            return;
        }
        double duration = use.Contents switch
        {
            BandageBlock.Index => BandageDuration,
            SmallSurgeryKitBlock.Index => SmallKitDuration,
            _ => LargeKitDuration
        };
        if (player.m_subsystemTime.GameTime - use.StartedAt < duration)
            return;

        use.Slot = -1;
        if (!world.IsAuthoritative)
            return;

        bool ConsumeItem() => inventory.RemoveSlotItems(slot, 1) == 1;
        if (use.Contents == BandageBlock.Index)
            world.Injuries.TryTreatWound(player, ConsumeItem, () => BandageRandom.Bool(BandageSuccessChance));
        else
            world.Injuries.TryRepairDamagedRegion(player,
                use.Contents == SmallSurgeryKitBlock.Index ? SmallKitIntegrity : LargeKitIntegrity, ConsumeItem);
    }

    private static bool CanAct(ComponentPlayer player) =>
        player.ComponentHealth.Health > 0f && !player.ComponentSleep.IsSleeping && player.ComponentRider.Mount is null &&
        (CommonLib.WorkType != WorkType.Server || player.PlayerData.IsMainPlayer ||
            player.PlayerData.Client is { State: ClientState.Playing });

    private static bool HasTreatableInjury(InjurySnapshot injuries, int contents) =>
        contents == BandageBlock.Index ? injuries.WoundMask != 0 : injuries.DamagedMask != 0;

    private static int ActiveTreatmentSlot(ComponentPlayer player)
    {
        if (player.ComponentMiner.Inventory is not { } inventory)
            return -1;
        int slot = inventory.ActiveSlotIndex;
        return slot >= 0 && slot < inventory.SlotsCount && inventory.GetSlotCount(slot) > 0 &&
            Terrain.ExtractContents(inventory.GetSlotValue(slot)) is SurgeryKitBlock.Index or SmallSurgeryKitBlock.Index or BandageBlock.Index
            ? slot : -1;
    }
}
