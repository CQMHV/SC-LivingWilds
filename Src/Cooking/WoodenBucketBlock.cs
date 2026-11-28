// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

public abstract class WoodenBucketItem : BucketBlock
{
    private BlockMesh _mesh = null!;
    internal bool ContainsWater { get; }
    protected virtual Color WaterColor => new(32, 80, 224, 255);

    protected WoodenBucketItem(bool filled)
    {
        ContainsWater = filled;
        DefaultCategory = filled ? "Food" : "Items";
        MaxStacking = 1;
        IsPlaceable = false;
    }

    public override void Initialize()
    {
        Block reference = BlocksManager.Blocks[ContainsWater ? WaterBucketBlock.Index : EmptyBucketBlock.Index];
        FirstPersonScale = reference.FirstPersonScale * 0.85f;
        FirstPersonOffset = reference.FirstPersonOffset;
        FirstPersonRotation = reference.FirstPersonRotation;
        InHandScale = reference.InHandScale;
        InHandOffset = reference.InHandOffset;
        InHandRotation = reference.InHandRotation;

        _mesh = WoodenBucketMesh.Create(ContainsWater, WaterColor);
        base.Initialize();
    }

    public override void DrawBlock(PrimitivesRenderer3D renderer, int value, Color color, float size,
        ref Matrix matrix, DrawBlockEnvironmentData environmentData)
        => BlocksManager.DrawMeshBlock(renderer, _mesh, color, 2f * size, ref matrix, environmentData);
}

public sealed class WoodenBucketBlock : WoodenBucketItem
{
    public const int Index = 1010;

    public WoodenBucketBlock() : base(false)
    {
        DefaultDisplayName = "木桶";
        DefaultDescription = "用木板制作的空桶。对水源使用可以舀水。";
        CraftingId = "LivingWilds.WoodenBucket";
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        string copper = BlocksManager.Blocks[CopperIngotBlock.Index].CraftingId;
        string planks = BlocksManager.Blocks[PlanksBlock.Index].CraftingId;
        CraftingRecipe? original = CraftingRecipesManager.Recipes.FirstOrDefault(recipe =>
            Terrain.ExtractContents(recipe.ResultValue) == EmptyBucketBlock.Index &&
            recipe.Ingredients.Contains(copper));
        if (original is null)
            yield break;

        yield return new CraftingRecipe
        {
            Ingredients = Array.ConvertAll(original.Ingredients, ingredient => ingredient == copper ? planks : ingredient),
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = original.ResultCount,
            RequiredHeatLevel = original.RequiredHeatLevel,
            RequiredPlayerLevel = original.RequiredPlayerLevel,
            Description = "用木板制作一个木桶。"
        };
    }
}

public sealed class WoodenWaterBucketBlock : WoodenBucketItem
{
    public const int Index = 1011;

    public WoodenWaterBucketBlock() : base(true)
    {
        DefaultDisplayName = "装水木桶";
        DefaultDescription = "装着生水的木桶。可以放进熔炉烧成饮用水，或拖到进食栏直接喝。";
        CraftingId = "LivingWilds.WoodenWaterBucket";
    }
}

public sealed class BoiledWoodenWaterBucketBlock : WoodenBucketItem
{
    public const int Index = 1012;
    private CraftingRecipe? _boilingRecipe;
    protected override Color WaterColor => Boiling.DrinkingWaterColor;

    public BoiledWoodenWaterBucketBlock() : base(true)
    {
        DefaultDisplayName = "饮用水木桶";
        DefaultDescription = "装着烧开后的饮用水。拖到进食栏即可喝。";
        CraftingId = "LivingWilds.BoiledWoodenWaterBucket";
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        _boilingRecipe = Boiling.CreateRecipe(WoodenWaterBucketBlock.Index, Index, "用熔炉把木桶里的生水烧成饮用水。");
        yield return _boilingRecipe;
    }

    public override CraftingRecipe GetAdHocCraftingRecipe(
        SubsystemTerrain terrain, string[] ingredients, float heatLevel, ComponentPlayer componentPlayer)
        => heatLevel > 0f ? _boilingRecipe! : null!;
}
