// SPDX-License-Identifier: AGPL-3.0-only

using Game;
using Game.NetWork;
using GameEntitySystem;
using TemplatesDatabase;

namespace LivingWilds;

public sealed class CorpseDecay : Component, IUpdateable
{
    private SubsystemGameInfo _gameInfo = null!;
    private CorpseBody _body = null!;
    private CorpseLoot _loot = null!;

    // The native item scanner uses the default order. Finish its spoilage pass before scattering.
    public UpdateOrder UpdateOrder => UpdateOrder.CreatureModels;

    internal double DeathTime { get; private set; }
    internal double FirstRotTime { get; private set; }
    internal int RotSampleValue { get; set; }
    internal int Stage => FirstRotTime >= 0 ? 1 : 0;
    internal static int FreshMeat => Terrain.MakeBlockValue(RawMeatBlock.Index);

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        base.Load(valuesDictionary, idToEntityMap);
        _gameInfo = Project.FindSubsystem<SubsystemGameInfo>(true);
        _body = Entity.FindComponent<CorpseBody>(true)!;
        _loot = Entity.FindComponent<CorpseLoot>(true)!;
        DeathTime = valuesDictionary.GetValue<double>("DeathTime");
        if (!double.IsFinite(DeathTime) || DeathTime < 0)
            DeathTime = _gameInfo.TotalElapsedGameTime;

        FirstRotTime = valuesDictionary.GetValue<double>("FirstRotTime");
        RotSampleValue = valuesDictionary.GetValue<int>("RotSampleValue");
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        base.Save(valuesDictionary, entityToIdMap);
        valuesDictionary.SetValue("DeathTime", DeathTime);
        valuesDictionary.SetValue("FirstRotTime", FirstRotTime);
        valuesDictionary.SetValue("RotSampleValue", RotSampleValue);
    }

    public void Update(float dt)
    {
        if (CommonLib.WorkType == WorkType.Client)
            return;

        double now = _gameInfo.TotalElapsedGameTime;
        if (Stage == 0 && Terrain.ExtractContents(RotSampleValue) != RawMeatBlock.Index && now >= DeathTime)
        {
            ReceiveFirstRot(DeathTime, now);
            if (CommonLib.WorkType == WorkType.Server)
                CommonLib.Net.QueuePackage(LivingWildsMessage.CorpseRotted(Entity.EntityId, DeathTime, FirstRotTime));
        }

        if (Stage == 1 && now - FirstRotTime >= FirstRotTime - DeathTime)
            CorpseHooks.Scatter(_body, _loot);
    }

    internal void ReceiveFirstRot(double deathTime, double firstRotTime)
    {
        if (deathTime == DeathTime && double.IsFinite(firstRotTime) && firstRotTime >= deathTime)
        {
            FirstRotTime = firstRotTime;
            RotSampleValue = 0;
        }
    }
}
