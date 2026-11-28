// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

public abstract class MeatSoupBucketItem : BucketBlock
{
    private readonly BlockMesh _mesh = new();

    protected MeatSoupBucketItem()
    {
        DefaultCategory = "Food";
        FoodType = FoodType.Meat;
        MaxStacking = 1;
        IsCollidable = false;
        IsPlaceable = false;
    }

    protected void InitializeFromSoup(Block soup, BlockMesh soupMesh, Point2 surfaceTile, Color tint)
    {
        Behaviors = soup.Behaviors;
        DefaultRotPeriod = soup.DefaultRotPeriod;
        DefaultNutritionalValue = soup.DefaultNutritionalValue;
        DefaultSicknessProbability = soup.DefaultSicknessProbability;
        DefaultTextureSlot = soup.DefaultTextureSlot;
        DisplayOrder = soup.DisplayOrder;
        Density = soup.Density;
        IsPlacementTransparent = soup.IsPlacementTransparent;
        DefaultIconBlockOffset = soup.DefaultIconBlockOffset;
        DefaultIconViewOffset = soup.DefaultIconViewOffset;
        DefaultIconViewScale = soup.DefaultIconViewScale;
        FirstPersonScale = soup.FirstPersonScale;
        FirstPersonOffset = soup.FirstPersonOffset;
        FirstPersonRotation = soup.FirstPersonRotation;
        InHandScale = soup.InHandScale;
        InHandOffset = soup.InHandOffset;
        InHandRotation = soup.InHandRotation;

        _mesh.AppendBlockMesh(soupMesh);
        const float tileSize = 1f / 16f;
        float u = surfaceTile.X * tileSize;
        float v = surfaceTile.Y * tileSize;
        for (int i = 0; i < _mesh.Vertices.Count; i++)
        {
            ref BlockMeshVertex vertex = ref _mesh.Vertices.Array[i];
            Vector2 uv = vertex.TextureCoordinates;
            if (uv.X >= u && uv.X < u + tileSize && uv.Y >= v && uv.Y < v + tileSize)
                vertex.Color *= tint;
        }

        base.Initialize();
    }

    public override void DrawBlock(PrimitivesRenderer3D renderer, int value, Color color, float size,
        ref Matrix matrix, DrawBlockEnvironmentData environmentData)
        => BlocksManager.DrawMeshBlock(renderer, _mesh, color, 2f * size, ref matrix, environmentData);
}

public sealed class MeatSoupBucketBlock : MeatSoupBucketItem
{
    public const int Index = 1016;

    public MeatSoupBucketBlock()
    {
        DefaultDisplayName = "肉汤";
        DefaultDescription = "用生肉和一桶生水熬成的汤。喝完返还空桶。";
        CraftingId = "LivingWilds.MeatSoup";
    }

    public override void Initialize()
    {
        var soup = (PumpkinSoupBucketBlock)BlocksManager.Blocks[PumpkinSoupBucketBlock.Index];
        InitializeFromSoup(soup, soup.m_standaloneBlockMesh, new Point2(1, 7), new Color(224, 151, 145));
        DefaultNutritionalValue = BlocksManager.Blocks[CookedMeatBlock.Index].DefaultNutritionalValue;
    }

    public override int GetDamageDestructionValue(int value) => Terrain.MakeBlockValue(RottenMeatSoupBucketBlock.Index);

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        var recipe = new CraftingRecipe
        {
            RequiredHeatLevel = 1f,
            RequiredPlayerLevel = 1f,
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = 1,
            Description = "用生肉和一桶生水在熔炉中熬制肉汤。"
        };
        recipe.Ingredients[0] = BlocksManager.Blocks[RawMeatBlock.Index].CraftingId;
        recipe.Ingredients[1] = BlocksManager.Blocks[WaterBucketBlock.Index].CraftingId;
        yield return recipe;
    }
}

public sealed class RottenMeatSoupBucketBlock : MeatSoupBucketItem
{
    public const int Index = 1017;

    public RottenMeatSoupBucketBlock()
    {
        DefaultDisplayName = "腐烂肉汤";
        DefaultDescription = "彻底腐坏的肉汤，食用容易致病。可在合成栏倒掉并取回空桶。";
        CraftingId = "LivingWilds.RottenMeatSoup";
    }

    public override void Initialize()
    {
        var soup = (RottenPumpkinSoupBucketBlock)BlocksManager.Blocks[RottenPumpkinSoupBucketBlock.Index];
        InitializeFromSoup(soup, soup.m_standaloneBlockMesh, new Point2(0, 10), new Color(143, 175, 133));
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        var recipe = new CraftingRecipe
        {
            RequiredHeatLevel = 0f,
            RequiredPlayerLevel = 1f,
            ResultValue = Terrain.MakeBlockValue(EmptyBucketBlock.Index),
            ResultCount = 1,
            Description = "倒掉腐烂肉汤，取回空桶。"
        };
        recipe.Ingredients[0] = CraftingId;
        yield return recipe;
    }
}
