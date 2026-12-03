// SPDX-License-Identifier: AGPL-3.0-only

using Game;
using Game.NetWork;

namespace LivingWilds;

public sealed class LivingWildsMessage : IPackage
{
    private enum Operation : byte { Poll, Snapshot, Warning, CorpseRot, MixedFoodIcon, Injuries, TreatmentRequest, SprintState }

    private Operation _operation;
    private float _hydration;
    private byte _eventCode;
    private ushort _corpseEntityId;
    private double _corpseDeathTime;
    private double _corpseRotTime;
    private FoodStackIconSlot _mixedFoodIcon;
    private Guid _injuryPlayer;
    private ushort _injuryEntityId;
    private InjurySnapshot _injuries;
    private bool _isHoldingTreatment;

    public byte ID => 201;
    public Client To { get; set; } = null!;
    public Client Except { get; set; } = null!;
    public Client From { get; set; } = null!;
    public ClientState MinNeedState => _operation is Operation.CorpseRot or Operation.MixedFoodIcon
        ? ClientState.ProjectLoaded : ClientState.Playing;

    internal static LivingWildsMessage Poll() => new() { _operation = Operation.Poll };

    internal static LivingWildsMessage Snapshot(Client recipient, float hydration, DrinkResult result = DrinkResult.None)
        => new() { _operation = Operation.Snapshot, To = recipient, _hydration = hydration, _eventCode = (byte)result };

    internal static LivingWildsMessage Warning(Client recipient, float hydration, ThirstWarning warning)
        => new() { _operation = Operation.Warning, To = recipient, _hydration = hydration, _eventCode = (byte)warning };
    internal static LivingWildsMessage CorpseRotted(ushort entityId, double deathTime, double rotTime)
        => new() { _operation = Operation.CorpseRot, _corpseEntityId = entityId, _corpseDeathTime = deathTime, _corpseRotTime = rotTime };

    internal static LivingWildsMessage MixedFoodIcon(FoodStackIconSlot icon)
        => new() { _operation = Operation.MixedFoodIcon, _mixedFoodIcon = icon };

    internal static LivingWildsMessage Injuries(Client recipient, Guid playerGuid, ushort entityId, InjurySnapshot snapshot)
        => new()
        {
            _operation = Operation.Injuries,
            To = recipient,
            _injuryPlayer = playerGuid,
            _injuryEntityId = entityId,
            _injuries = snapshot
        };

    internal static LivingWildsMessage TreatmentRequest(ushort entityId, bool isHolding)
        => new() { _operation = Operation.TreatmentRequest, _injuryEntityId = entityId,
            _isHoldingTreatment = isHolding };

    internal static LivingWildsMessage SprintState(ushort entityId, bool active)
        => new() { _operation = Operation.SprintState, _injuryEntityId = entityId,
            _isHoldingTreatment = active };

    public void WriteData(PackageStreamWriter writer)
    {
        writer.Write((byte)_operation);
        if (_operation is Operation.Snapshot or Operation.Warning)
        {
            writer.Write(_hydration);
            writer.Write(_eventCode);
        }
        if (_operation == Operation.CorpseRot)
        {
            writer.Write(_corpseEntityId);
            writer.Write(_corpseDeathTime);
            writer.Write(_corpseRotTime);
        }
        if (_operation == Operation.MixedFoodIcon)
        {
            writer.Write(_mixedFoodIcon.InventoryId);
            writer.Write(_mixedFoodIcon.EntityId);
            writer.Write(_mixedFoodIcon.Index);
            writer.Write(_mixedFoodIcon.Value);
            writer.Write(_mixedFoodIcon.Count);
        }
        if (_operation == Operation.Injuries)
        {
            writer.Write(_injuryPlayer);
            writer.Write(_injuryEntityId);
            writer.Write(_injuries.Head);
            writer.Write(_injuries.Torso);
            writer.Write(_injuries.LeftArm);
            writer.Write(_injuries.RightArm);
            writer.Write(_injuries.LeftLeg);
            writer.Write(_injuries.RightLeg);
            writer.Write(_injuries.DamagedMask);
            writer.Write(_injuries.WoundMask);
        }
        if (_operation is Operation.TreatmentRequest or Operation.SprintState)
        {
            writer.Write(_injuryEntityId);
            writer.Write(_isHoldingTreatment);
        }
    }

    public void ReadData(PackageStreamReader reader)
    {
        _operation = (Operation)reader.ReadByte();
        if (_operation is Operation.Snapshot or Operation.Warning)
        {
            _hydration = reader.ReadSingle();
            _eventCode = reader.ReadByte();
        }
        if (_operation == Operation.CorpseRot)
        {
            _corpseEntityId = reader.ReadUInt16();
            _corpseDeathTime = reader.ReadDouble();
            _corpseRotTime = reader.ReadDouble();
        }
        if (_operation == Operation.MixedFoodIcon)
            _mixedFoodIcon = new(reader.ReadInt32(), reader.ReadUInt16(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        if (_operation == Operation.Injuries)
        {
            _injuryPlayer = reader.ReadGuid();
            _injuryEntityId = reader.ReadUInt16();
            _injuries = new InjurySnapshot(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadByte(), reader.ReadByte());
        }
        if (_operation is Operation.TreatmentRequest or Operation.SprintState)
        {
            _injuryEntityId = reader.ReadUInt16();
            _isHoldingTreatment = reader.ReadBoolean();
        }
    }

    public void Handle(ProjectNet project, NetNode node, bool isServer)
    {
        if (LivingWildsLoader.World is not { } world || !ReferenceEquals(world.Project, project))
            return;
        if (!isServer && !world.IsAuthoritative)
        {
            if (_operation == Operation.Snapshot)
                world.ReceiveSnapshot(_hydration, (DrinkResult)_eventCode);
            else if (_operation == Operation.Warning)
                world.ReceiveWarning(_hydration, (ThirstWarning)_eventCode);
            else if (_operation == Operation.CorpseRot)
            {
                double deathTime = _corpseDeathTime;
                double rotTime = _corpseRotTime;
                project.FindEntityById(_corpseEntityId, entity =>
                    entity.FindComponent<CorpseDecay>()?.ReceiveFirstRot(deathTime, rotTime));
            }
            else if (_operation == Operation.MixedFoodIcon && node.Server is { } server && From is { } hostSender && hostSender == server)
                FoodStackIconSync.Receive(project, _mixedFoodIcon);
            else if (_operation == Operation.Injuries && node.Server is { } injuryServer && From == injuryServer)
                world.ReceiveInjuries(_injuryPlayer, _injuryEntityId, _injuries);
            return;
        }
        if (!isServer || !world.IsAuthoritative || From is not { State: ClientState.Playing } sender ||
            sender.PlayerData?.ComponentPlayer is not { } player)
            return;
        if (_operation == Operation.Poll)
            world.ReplyToPoll(node, sender, player);
        else if (_operation == Operation.TreatmentRequest && player.Entity.EntityId == _injuryEntityId)
            MedicalTreatment.ReceiveHolding(player, _isHoldingTreatment);
        else if (_operation == Operation.SprintState && player.Entity.EntityId == _injuryEntityId)
            Sprinting.ReceiveRemoteState(player, _isHoldingTreatment);
    }
}
