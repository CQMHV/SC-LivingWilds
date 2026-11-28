// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using GameEntitySystem;
using System.Xml.Linq;
using TemplatesDatabase;

namespace LivingWilds;

internal static class CorpseEntity
{
    private const string TemplateName = "LivingWildsPlayerCorpse";

    internal static void Register(XElement database)
    {
        XElement boat = FindTemplate(database, "EntityTemplate", "Boat");
        var template = new XElement("EntityTemplate",
            new XAttribute("Name", TemplateName),
            new XAttribute("Guid", "247974b7-5b35-417d-84ad-7e69e6cee362"),
            Member(database, "Body", "4f49d5bd-f6d4-4863-a4d7-dd2da44bf411", "Body",
                typeof(CorpseBody), "f29e3e20-d982-4810-ac18-54cefd329aba",
                Parameter("StandingBoxSize", "bee0ec82-590c-4e14-acbb-866ba68d9b13", "0.5,1.77,0.5", "Vector3")),
            Member(database, "CorpseModel", "9ca4c7d7-e32e-4a70-a30b-527d56aae2b9", "Model",
                typeof(CorpseModel), "9927e77e-cff9-400c-b35f-5029498e3cb6",
                Parameter("SkinName", "b09d31ed-05ab-4e9b-b3ae-ace55e29470d", "", "string"),
                Parameter("PlayerClass", "6e25fe41-9dac-438a-861e-2394f5044ce5", "0", "int"),
                Parameter("OriginalPlayerGuid", "0013324f-15c8-48d8-86d0-329362198e58", "", "string"),
                Parameter("OriginalEntityId", "6562c94e-4eea-401e-a681-4916a3433a81", "0", "int")),
            Member(database, "CorpseLoot", "05bee8e1-e540-4c89-acd7-5e18214a63ab", "Component",
                typeof(CorpseLoot), "9ec73ee1-f8a5-40cf-9293-eace3c0d4fc2"),
            Member(database, "CorpseDecay", "302be1c4-4d28-4d75-9f55-ccd90071c19f", "Component",
                typeof(CorpseDecay), "76010ae0-c8a6-4ff4-ad07-80d0717dfeab",
                Parameter("DeathTime", "087f91ba-bf01-4a08-bc7b-1d38013b60a8", "-1", "double"),
                Parameter("FirstRotTime", "5f1ae895-09eb-48fa-9095-23da1c123561", "-1", "double"),
                Parameter("RotSampleValue", "effdf03b-69a2-4b3d-b38b-a256e4234e24", "0", "int")));

        XElement? existing = database.Descendants("EntityTemplate")
            .SingleOrDefault(node => (string?)node.Attribute("Name") == TemplateName);
        if (existing?.Parent == boat.Parent && XNode.DeepEquals(existing, template))
            return;

        var guids = template.DescendantsAndSelf().Select(node => (string?)node.Attribute("Guid")).ToHashSet();
        if (existing is not null || database.Descendants().Any(node =>
            node.Attribute("Guid") is { } guid && guids.Contains(guid.Value)))
            throw new InvalidOperationException("LivingWilds player corpse template conflicts with the loaded database.");

        boat.AddAfterSelf(template);
    }

    internal static Entity Create(ComponentPlayer player)
    {
        var values = new ValuesDictionary();
        // The API's CreateEntity overload with overrides modifies the cached template values.
        values.PopulateFromDatabaseObject(DatabaseManager.FindEntityValuesDictionary(TemplateName, true).DatabaseObject);
        ComponentBody source = player.ComponentBody;
        Vector3 forward = source.Matrix.Forward;
        ValuesDictionary body = values.GetValue<ValuesDictionary>("Body");
        body.SetValue("Position", source.Position);
        body.SetValue("Rotation", Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-forward.X, -forward.Z)));
        body.SetValue("StandingBoxSize", source.BoxSize);

        ValuesDictionary model = values.GetValue<ValuesDictionary>("CorpseModel");
        model.SetValue("PlayerClass", (int)player.PlayerData.PlayerClass);
        model.SetValue("SkinName", player.PlayerData.CharacterSkinName ?? "");
        model.SetValue("OriginalPlayerGuid", player.PlayerData.PlayerGUID.ToString());
        model.SetValue("OriginalEntityId", (int)player.Entity.EntityId);
        double deathTime = player.Project.FindSubsystem<SubsystemGameInfo>(true).TotalElapsedGameTime;
        var decay = values.GetValue<ValuesDictionary>("CorpseDecay");
        decay.SetValue("DeathTime", deathTime);
        decay.SetValue("RotSampleValue", CorpseDecay.FreshMeat);
        return player.Project.CreateEntity(values);
    }

    internal static void Publish(Entity corpse) => corpse.Project.AddEntity(corpse);

    internal static void Remove(Entity corpse) => corpse.Project.RemoveEntity(corpse, true);

    private static XElement FindTemplate(XElement database, string kind, string name) =>
        database.Descendants(kind).SingleOrDefault(node => (string?)node.Attribute("Name") == name) ??
        throw new InvalidOperationException($"LivingWilds could not find the API 1.42 {name} entity template.");

    private static XElement Member(XElement database, string name, string guid, string parent,
        Type component, string classGuid, params XElement[] parameters) =>
        new("MemberComponentTemplate",
            new XAttribute("Name", name),
            new XAttribute("Guid", guid),
            new XAttribute("InheritanceParent", FindTemplate(database, "ComponentTemplate", parent).Attribute("Guid")!.Value),
            Parameter("Class", classGuid, component.FullName!, "string"),
            parameters);

    private static XElement Parameter(string name, string guid, string value, string type) =>
        new("Parameter", new XAttribute("Name", name), new XAttribute("Guid", guid),
            new XAttribute("Value", value), new XAttribute("Type", type));
}

public sealed class CorpseBody : ComponentBody, IUpdateable
{
    private Vector3 _standingBoxSize;

    internal float Length => _standingBoxSize.Y;

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        base.Load(valuesDictionary, idToEntityMap);
        _standingBoxSize = valuesDictionary.GetValue<Vector3>("StandingBoxSize");
        Vector3 forward = Matrix.Forward;
        Vector3 right = Matrix.Right;
        BoxSize = new Vector3(
            MathF.Abs(forward.X) * Length + MathF.Abs(right.X) * _standingBoxSize.X,
            _standingBoxSize.Z,
            MathF.Abs(forward.Z) * Length + MathF.Abs(right.Z) * _standingBoxSize.X);
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        base.Save(valuesDictionary, entityToIdMap);
        valuesDictionary.SetValue("StandingBoxSize", _standingBoxSize);
    }

    void IUpdateable.Update(float dt)
    {
        // Stay at the death position. The native body registry still supplies the attack hitbox.
    }
}

public sealed class CorpseModel : ComponentModel
{
    private static readonly Vector3 RottenColor = new(0.72f, 0.78f, 0.62f);
    private CorpseBody _body = null!;
    private CorpseDecay _decay = null!;
    private SubsystemPlayers _players = null!;
    private string _skinName = "";
    private int _playerClass;
    private Guid _originalPlayerGuid;
    private int _originalEntityId;
    private int _bodyBoneIndex;

    public override void Load(ValuesDictionary valuesDictionary, IdToEntityMap idToEntityMap)
    {
        _body = Entity.FindComponent<CorpseBody>(true)!;
        _decay = Entity.FindComponent<CorpseDecay>(true)!;
        _players = Project.FindSubsystem<SubsystemPlayers>(true);
        _skinName = valuesDictionary.GetValue<string>("SkinName");
        _playerClass = valuesDictionary.GetValue<int>("PlayerClass");
        Guid.TryParse(valuesDictionary.GetValue<string>("OriginalPlayerGuid"), out _originalPlayerGuid);
        _originalEntityId = valuesDictionary.GetValue<int>("OriginalEntityId");

        string playerTemplate = _playerClass == (int)PlayerClass.Female ? "FemalePlayer" : "MalePlayer";
        ValuesDictionary stockModel = DatabaseManager.FindEntityValuesDictionary(playerTemplate, true)
            .GetValue<ValuesDictionary>("HumanModel");
        var modelValues = new ValuesDictionary();
        modelValues.ApplyOverrides(valuesDictionary);
        modelValues.SetValue("ModelName", stockModel.GetValue<string>("ModelName"));
        modelValues.SetValue("TextureOverride", stockModel.GetValue<string>("TextureOverride"));
        base.Load(modelValues, idToEntityMap);
        _bodyBoneIndex = Model.FindBone("Body", true).Index;

        if (_skinName.Length > 0 && CharacterSkinsManager.GetChatacterSkinImage(_skinName, out var skin))
            TextureOverride = skin;
    }

    public override void Save(ValuesDictionary valuesDictionary, EntityToIdMap entityToIdMap)
    {
        base.Save(valuesDictionary, entityToIdMap);
        valuesDictionary.SetValue("SkinName", _skinName);
        valuesDictionary.SetValue("PlayerClass", _playerClass);
        valuesDictionary.SetValue("OriginalPlayerGuid", _originalPlayerGuid.ToString());
        valuesDictionary.SetValue("OriginalEntityId", _originalEntityId);
    }

    public override void Animate()
    {
        DiffuseColor = _decay.Stage == 1 ? RottenColor : null;
        Matrix pose = Matrix.CreateRotationX(MathF.PI / 2f) *
            Matrix.CreateTranslation(0f, _body.BoxSize.Y / 2f, -_body.Length / 2f);
        SetBoneTransform(_bodyBoneIndex, pose * _body.Matrix);
    }

    public override void CalculateIsVisible(Camera camera)
    {
        base.CalculateIsVisible(camera);
        if (!IsVisibleForCamera || _originalPlayerGuid == Guid.Empty)
            return;

        // Use the original animation until the dead player entity leaves the scene.
        foreach (ComponentPlayer player in _players.ComponentPlayers)
        {
            if (player.Entity.EntityId == _originalEntityId && player.PlayerData.PlayerGUID == _originalPlayerGuid &&
                player.ComponentHealth.Health <= 0f && Vector3.DistanceSquared(player.ComponentBody.Position, _body.Position) < 1f)
            {
                IsVisibleForCamera = false;
                return;
            }
        }
    }

    public override void Dispose()
    {
        if (TextureOverride is { } texture && !ContentManager.IsContent(texture))
            texture.Dispose();
        base.Dispose();
    }
}
