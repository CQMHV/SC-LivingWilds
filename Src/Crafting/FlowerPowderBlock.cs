// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

public sealed class FlowerPowderBlock : FlatBlock
{
    private enum Powder { Red, Purple, White, Mixed, CompressedMixed }

    public const int Index = 1021;
    private const string PowderCraftingId = "LivingWilds.FlowerPowder";
    private static readonly (int FlowerIndex, Powder Color)[] Flowers =
    [
        (RedFlowerBlock.Index, Powder.Red),
        (PurpleFlowerBlock.Index, Powder.Purple),
        (WhiteFlowerBlock.Index, Powder.White)
    ];

    internal static string MixedIngredient => Ingredient(Powder.Mixed);
    internal static string CompressedMixedIngredient => Ingredient(Powder.CompressedMixed);

    public FlowerPowderBlock()
    {
        DefaultDisplayName = "花粉";
        DefaultDescription = "将红花、紫花或白花研磨成各色花粉，三色花粉可以混合。";
        DefaultCategory = "Items";
        CraftingId = PowderCraftingId;
        IsCollidable = false;
        IsPlaceable = false;
    }

    public override void Initialize()
    {
        Block flour = BlocksManager.Blocks[FlourBlock.Index];
        DefaultTextureSlot = flour.DefaultTextureSlot;
        DefaultIconBlockOffset = flour.DefaultIconBlockOffset;
        DefaultIconViewOffset = flour.DefaultIconViewOffset;
        DefaultIconViewScale = flour.DefaultIconViewScale;
        FirstPersonScale = flour.FirstPersonScale;
        FirstPersonOffset = flour.FirstPersonOffset;
        FirstPersonRotation = flour.FirstPersonRotation;
        InHandScale = flour.InHandScale;
        InHandOffset = flour.InHandOffset;
        InHandRotation = flour.InHandRotation;
        Density = flour.Density;
        MaxStacking = flour.MaxStacking;
        base.Initialize();
    }

    public override IEnumerable<int> GetCreativeValues()
    {
        foreach (Powder powder in Enum.GetValues<Powder>())
            yield return MakeValue(powder);
    }

    public override string GetDisplayName(SubsystemTerrain subsystemTerrain, int value)
        => (Powder)Terrain.ExtractData(value) switch
        {
            Powder.Red => "红花粉",
            Powder.Purple => "紫花粉",
            Powder.White => "白花粉",
            Powder.Mixed => "混合花粉",
            Powder.CompressedMixed => "压缩混合花粉",
            _ => DefaultDisplayName
        };

    public override void DrawBlock(PrimitivesRenderer3D renderer, int value, Color color, float size,
        ref Matrix matrix, DrawBlockEnvironmentData environmentData)
    {
        Color tint = (Powder)Terrain.ExtractData(value) switch
        {
            Powder.Red => new Color(232, 111, 112),
            Powder.Purple => new Color(171, 113, 218),
            Powder.White => new Color(249, 244, 235),
            Powder.Mixed => new Color(221, 153, 199),
            Powder.CompressedMixed => new Color(147, 73, 109),
            _ => Color.White
        };
        base.DrawBlock(renderer, value, color * tint, size, ref matrix, environmentData);
    }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        CraftingRecipe? milling = CraftingRecipesManager.Recipes.FirstOrDefault(recipe =>
            Terrain.ExtractContents(recipe.ResultValue) == FlourBlock.Index);
        if (milling is not null)
        {
            foreach (var (flowerIndex, powder) in Flowers)
            {
                string flower = BlocksManager.Blocks[flowerIndex].CraftingId;
                yield return new CraftingRecipe
                {
                    Ingredients = Array.ConvertAll(milling.Ingredients, ingredient =>
                        string.IsNullOrEmpty(ingredient) ? ingredient : flower),
                    ResultValue = MakeValue(powder),
                    ResultCount = milling.ResultCount,
                    RequiredHeatLevel = milling.RequiredHeatLevel,
                    RequiredPlayerLevel = milling.RequiredPlayerLevel,
                    Description = "用工作台将同一种花研磨成花粉。"
                };
            }
        }

        // The native matcher mirrors each row, so three starting orders cover all six permutations.
        for (int start = 0; start < Flowers.Length; start++)
        {
            var recipe = new CraftingRecipe
            {
                ResultValue = MakeValue(Powder.Mixed),
                ResultCount = 3,
                RequiredPlayerLevel = 1f,
                Description = "将红花粉、紫花粉和白花粉各一份摆成一行，制成三份混合花粉。"
            };
            for (int column = 0; column < Flowers.Length; column++)
                recipe.Ingredients[column] = Ingredient(Flowers[(start + column) % Flowers.Length].Color);
            yield return recipe;
        }

        var compression = new CraftingRecipe
        {
            ResultValue = MakeValue(Powder.CompressedMixed),
            ResultCount = 1,
            RequiredPlayerLevel = 1f,
            Description = "用九份混合花粉填满合成栏，制成一份压缩混合花粉。"
        };
        Array.Fill(compression.Ingredients, MixedIngredient);
        yield return compression;
    }

    private static int MakeValue(Powder powder) => Terrain.MakeBlockValue(Index, 0, (int)powder);

    private static string Ingredient(Powder powder) => $"{PowderCraftingId}:{(int)powder}";
}
