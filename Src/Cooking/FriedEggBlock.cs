// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;

namespace LivingWilds;

public sealed class FriedEggBlock : FoodBlock
{
    public const int Index = 1013;

    private static EggBlock Eggs => (EggBlock)BlocksManager.Blocks[EggBlock.Index];

    internal static void AddRecipe(List<CraftingRecipe> recipes, CraftingRecipe original)
    {
        int eggData = Terrain.ExtractData(original.ResultValue);
        int species = Eggs.GetEggType(eggData).EggTypeIndex;
        var frying = new CraftingRecipe
        {
            ResultValue = Terrain.MakeBlockValue(Index, 0, EggBlock.SetEggType(0, species)),
            ResultCount = original.ResultCount,
            RequiredHeatLevel = original.RequiredHeatLevel,
            RequiredPlayerLevel = original.RequiredPlayerLevel,
            Description = "用熔炉煎制生蛋。"
        };
        frying.Ingredients[0] = original.Ingredients[0];
        if (!recipes.Any(recipe => recipe.ResultValue == frying.ResultValue &&
            recipe.Ingredients.SequenceEqual(frying.Ingredients)))
            recipes.Add(frying);
    }

    public FriedEggBlock() : base("Models/RottenEgg", Matrix.Identity, Color.White, RottenEggBlock.Index)
    {
        DefaultDisplayName = "煎蛋";
        DefaultDescription = "用熔炉煎制的蛋，比水煮蛋耐放。";
        DefaultCategory = "Food";
        CraftingId = "LivingWilds.FriedEgg";
        Behaviors = "RotBlockBehavior";
        IsPlaceable = false;
        MaxStacking = 12;
        DefaultRotPeriod = 150;
        DefaultSicknessProbability = 0f;
    }

    public override void Initialize()
    {
        Block modelSource = BlocksManager.Blocks[RottenEggBlock.Index];
        FirstPersonScale = modelSource.FirstPersonScale;
        FirstPersonOffset = modelSource.FirstPersonOffset;
        FirstPersonRotation = modelSource.FirstPersonRotation;
        InHandScale = modelSource.InHandScale;
        InHandOffset = modelSource.InHandOffset;
        InHandRotation = modelSource.InHandRotation;
        base.Initialize();

        // The yolk mesh uses the leftmost atlas tile. Keep its shape and reuse the egg white's pale texture.
        BlockMeshVertex[] vertices = m_standaloneBlockMesh.Vertices.Array;
        for (int i = 0; i < m_standaloneBlockMesh.Vertices.Count; i++)
        {
            ref BlockMeshVertex vertex = ref vertices[i];
            if (vertex.TextureCoordinates.X >= 1f / 16f)
                continue;
            vertex.TextureCoordinates = new Vector2(0.977f, 0.09f);
            vertex.Color *= new Color(255, 197, 74);
        }
    }

    public override string GetDisplayName(SubsystemTerrain terrain, int value)
    {
        int eggData = EggBlock.SetIsLaid(Terrain.ExtractData(value), false);
        string eggName = Eggs.GetDisplayName(terrain, Terrain.MakeBlockValue(EggBlock.Index, 0, eggData));
        return $"{DefaultDisplayName}（{eggName}）";
    }

    public override float GetNutritionalValue(int value)
    {
        int cookedData = EggBlock.SetIsCooked(Terrain.ExtractData(value), true);
        return Eggs.GetNutritionalValue(Terrain.MakeBlockValue(EggBlock.Index, 0, cookedData));
    }

    // Reuse the egg's distinct species and rot fields in the value's data.
    public override int GetDamage(int value) => Eggs.GetDamage(value);

    public override int SetDamage(int value, int damage) => Eggs.SetDamage(value, damage);

    public override IEnumerable<int> GetCreativeValues()
    {
        foreach (EggBlock.EggType type in Eggs.EggTypes)
        {
            if (type is { ShowEgg: true, NutritionalValue: > 0f })
                yield return Terrain.MakeBlockValue(Index, 0, EggBlock.SetEggType(0, type.EggTypeIndex));
        }
    }
}
