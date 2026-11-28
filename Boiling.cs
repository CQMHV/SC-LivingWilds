// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;

namespace LivingWilds;

internal static class Boiling
{
    internal const int WaterTextureSlot = 11 * 16 + 13;
    internal static readonly Color DrinkingWaterColor = new(71, 166, 234, 255);

    internal static int BoiledBucketValue => Terrain.MakeBlockValue(BoiledWaterBucketBlock.Index);

    internal static bool IsBoiled(int value) => BlocksManager.Blocks[Terrain.ExtractContents(value)]
        is BoiledWaterBucketBlock or BoiledWoodenWaterBucketBlock;

    internal static CraftingRecipe CreateRecipe(int rawContents, int boiledContents, string description)
    {
        var recipe = new CraftingRecipe
        {
            RequiredHeatLevel = 1f,
            RequiredPlayerLevel = 1f,
            ResultValue = Terrain.MakeBlockValue(boiledContents),
            ResultCount = 1,
            IsAdHocCraftingRecipe = true,
            Description = description
        };
        recipe.Ingredients[0] = BlocksManager.Blocks[rawContents].CraftingId;
        return recipe;
    }
}

public sealed class BoiledWaterBucketBlock : WaterBucketBlock
{
    // API 1.42 discovers concrete blocks by their public static Index field.
    // The value is stored in inventories and worlds, so keep it stable across releases.
    public new const int Index = 1009;

    private CraftingRecipe? _boilingRecipe;

    public BoiledWaterBucketBlock()
    {
        DefaultDisplayName = "饮用水桶";
        DefaultDescription = "装着烧开后的饮用水。拖到角色的进食栏即可喝。";
        DefaultCategory = "Food";
        CraftingId = "LivingWilds.BoiledWaterBucket";
        MaxStacking = 1;
        IsPlaceable = false;
    }

    public override void Initialize()
    {
        base.Initialize();

        Block rawBucket = BlocksManager.Blocks[WaterBucketBlock.Index];
        FirstPersonScale = rawBucket.FirstPersonScale;
        FirstPersonOffset = rawBucket.FirstPersonOffset;
        FirstPersonRotation = rawBucket.FirstPersonRotation;
        InHandScale = rawBucket.InHandScale;
        InHandOffset = rawBucket.InHandOffset;
        InHandRotation = rawBucket.InHandRotation;

        // The original model maps the water surface to its own atlas tile before appending the metal bucket.
        const int atlasSize = 16;
        const float tileSize = 1f / atlasSize;
        float minU = Boiling.WaterTextureSlot % atlasSize * tileSize;
        float minV = Boiling.WaterTextureSlot / atlasSize * tileSize;
        BlockMeshVertex[] vertices = m_standaloneBlockMesh.Vertices.Array;
        for (int i = 0; i < m_standaloneBlockMesh.Vertices.Count; i++)
        {
            ref BlockMeshVertex vertex = ref vertices[i];
            Vector2 uv = vertex.TextureCoordinates;
            if (uv.X < minU || uv.X >= minU + tileSize || uv.Y < minV || uv.Y >= minV + tileSize)
                continue;

            // The native water tint starts at blue 224 before its model lighting is baked into the vertices.
            float lighting = vertex.Color.B / 224f;
            vertex.Color = Color.MultiplyColorOnly(Boiling.DrinkingWaterColor, lighting);
        }
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        _boilingRecipe = Boiling.CreateRecipe(WaterBucketBlock.Index, Index, "用熔炉把生水烧成饮用水。");
        yield return _boilingRecipe;
    }

    public override CraftingRecipe GetAdHocCraftingRecipe(
        SubsystemTerrain terrain, string[] ingredients, float heatLevel, ComponentPlayer componentPlayer)
    {
        // The stock crafting recipe uses the same input to empty the bucket.
        // The native matcher considers ad hoc recipes first and checks their ingredients itself.
        return heatLevel > 0f ? _boilingRecipe! : null!;
    }
}
