// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;

namespace LivingWilds;

public abstract class SmallBirdMeatBlock : FoodBlock
{
    private readonly int _birdMeatIndex;

    protected SmallBirdMeatBlock(int birdMeatIndex)
        : base("Models/Bird", Matrix.Identity, Color.White, RottenBirdBlock.Index)
    {
        _birdMeatIndex = birdMeatIndex;
        DefaultCategory = "Food";
        Behaviors = "RotBlockBehavior";
        FoodType = FoodType.Meat;
        IsCollidable = false;
        IsPlaceable = false;
        MaxStacking = 12;
    }

    public override void Initialize()
    {
        var birdMeat = (FoodBlock)BlocksManager.Blocks[_birdMeatIndex];
        m_color = birdMeat.m_color;
        DefaultNutritionalValue = birdMeat.DefaultNutritionalValue * 0.5f;
        DefaultSicknessProbability = birdMeat.DefaultSicknessProbability;
        DefaultRotPeriod = birdMeat.DefaultRotPeriod;
        DefaultTextureSlot = birdMeat.DefaultTextureSlot;
        DisplayOrder = birdMeat.DisplayOrder;
        Density = birdMeat.Density;
        DefaultIconBlockOffset = birdMeat.DefaultIconBlockOffset;
        DefaultIconViewOffset = birdMeat.DefaultIconViewOffset;
        DefaultIconViewScale = birdMeat.DefaultIconViewScale;
        FirstPersonScale = birdMeat.FirstPersonScale;
        FirstPersonOffset = birdMeat.FirstPersonOffset;
        FirstPersonRotation = birdMeat.FirstPersonRotation;
        InHandScale = birdMeat.InHandScale;
        InHandOffset = birdMeat.InHandOffset;
        InHandRotation = birdMeat.InHandRotation;

        base.Initialize();
        m_standaloneBlockMesh.TransformPositions(Matrix.CreateScale(0.75f));
    }
}

public sealed class RawSmallBirdMeatBlock : SmallBirdMeatBlock
{
    public const int Index = 1014;

    public RawSmallBirdMeatBlock() : base(RawBirdBlock.Index)
    {
        DefaultDisplayName = "小鸟肉";
        DefaultDescription = "麻雀和鸽子掉落的生肉，可以用熔炉烤熟。";
        CraftingId = "LivingWilds.RawSmallBirdMeat";
    }
}

public sealed class CookedSmallBirdMeatBlock : SmallBirdMeatBlock
{
    public const int Index = 1015;

    public CookedSmallBirdMeatBlock() : base(CookedBirdBlock.Index)
    {
        DefaultDisplayName = "熟小鸟肉";
        DefaultDescription = "烤熟的小鸟肉，比生吃恢复更多饱食。";
        CraftingId = "LivingWilds.CookedSmallBirdMeat";
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        var recipe = new CraftingRecipe
        {
            RequiredHeatLevel = 1f,
            RequiredPlayerLevel = 1f,
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = 1,
            Description = "用熔炉将小鸟肉烤熟。"
        };
        recipe.Ingredients[0] = BlocksManager.Blocks[RawSmallBirdMeatBlock.Index].CraftingId;
        yield return recipe;
    }
}
