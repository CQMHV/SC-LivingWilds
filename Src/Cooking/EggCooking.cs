// SPDX-License-Identifier: AGPL-3.0-only

using Game;

namespace LivingWilds;

internal static class EggCooking
{
    internal static void ExpandRecipes()
    {
        List<CraftingRecipe> recipes = CraftingRecipesManager.m_recipes;
        string rawWater = BlocksManager.Blocks[WaterBucketBlock.Index].CraftingId;
        var egg = (EggBlock)BlocksManager.Blocks[EggBlock.Index];
        foreach (EggBlock.EggType type in egg.EggTypes)
        {
            if (type is { TemplateName: "Cassowary" or "Ostrich" })
                type.NutritionalValue = 0.30f;
        }

        string eggIngredientPrefix = egg.CraftingId + ":";
        var originals = recipes.Where(recipe =>
            Terrain.ExtractContents(recipe.ResultValue) == EggBlock.Index &&
            EggBlock.GetIsCooked(Terrain.ExtractData(recipe.ResultValue)) &&
            recipe.RequiredHeatLevel > 0f && recipe.RemainsCount == 1 &&
            recipe.Ingredients[0]?.StartsWith(eggIngredientPrefix, StringComparison.Ordinal) == true &&
            recipe.Ingredients[1] == rawWater && recipe.Ingredients.Skip(2).All(string.IsNullOrEmpty))
            .ToArray();

        var waterVariants = new (int Input, int Remains)[]
        {
            (BoiledWaterBucketBlock.Index, BoiledWaterBucketBlock.Index),
            (WoodenWaterBucketBlock.Index, BoiledWoodenWaterBucketBlock.Index),
            (BoiledWoodenWaterBucketBlock.Index, BoiledWoodenWaterBucketBlock.Index)
        };

        foreach (CraftingRecipe original in originals)
        {
            FriedEggBlock.AddRecipe(recipes, original);
            original.RemainsValue = Boiling.BoiledBucketValue;
            foreach (var (input, remains) in waterVariants)
            {
                string[] ingredients = (string[])original.Ingredients.Clone();
                ingredients[1] = BlocksManager.Blocks[input].CraftingId;
                if (recipes.Any(recipe => recipe.ResultValue == original.ResultValue &&
                    recipe.Ingredients.SequenceEqual(ingredients)))
                    continue;

                recipes.Add(new CraftingRecipe
                {
                    Ingredients = ingredients,
                    ResultValue = original.ResultValue,
                    ResultCount = original.ResultCount,
                    RemainsValue = Terrain.MakeBlockValue(remains),
                    RemainsCount = original.RemainsCount,
                    RequiredHeatLevel = original.RequiredHeatLevel,
                    RequiredPlayerLevel = original.RequiredPlayerLevel,
                    Description = original.Description,
                    Message = original.Message,
                    IsAdHocCraftingRecipe = original.IsAdHocCraftingRecipe
                });
            }
        }
    }
}
