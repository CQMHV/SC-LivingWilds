// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Engine.Media;
using Game;

namespace LivingWilds;

internal static class ArmGuards
{
    private const int WoodenGuard = 38;
    private const int CopperGuard = 39;
    private const int IronGuard = 40;
    private const int DiamondGuard = 41;

    private static readonly Guard[] Guards =
    [
        new(WoodenGuard, 23, "木护臂", new Color(154, 102, 57), new Color(94, 59, 34)),
        new(CopperGuard, 34, "铜护臂", new Color(189, 117, 70), new Color(117, 66, 42)),
        new(IronGuard, 3, "铁护臂", new Color(155, 164, 174), new Color(85, 93, 106)),
        new(DiamondGuard, 19, "钻石护臂", new Color(86, 188, 215), new Color(43, 104, 145))
    ];

    private static readonly List<CraftingRecipe> Recipes = [];
    private static ClothingBlock? _clothing;
    private static ClothingData[] _registered = [];
    private static Matrix[]? _nativeTransforms;
    private static Matrix[]? _armTransforms;

    internal static void OnClothingLoaded()
    {
        var clothing = (ClothingBlock)BlocksManager.Blocks[ClothingBlock.Index];
        if (ReferenceEquals(_clothing, clothing))
            return;

        Uninstall();
        foreach (Guard guard in Guards)
        {
            if (guard.Index < clothing.m_clothingData.Count && clothing.m_clothingData[guard.Index] is not null)
                throw new InvalidOperationException($"LivingWilds arm guard clothing index {guard.Index} is already occupied.");
        }

        int displayIndex = clothing.m_clothingData.Where(data => data is not null).Max(data => data.DisplayIndex) + 1;
        var registered = new List<ClothingData>(Guards.Length);
        try
        {
            foreach (Guard guard in Guards)
            {
                ClothingData source = clothing.GetClothingData(guard.ArmorSource);
                registered.Add(new ClothingData
                {
                    Index = guard.Index,
                    DisplayIndex = displayIndex++,
                    DisplayName = guard.Name,
                    Description = $"{guard.Name}保护双臂，穿在独立的手臂装备槽。",
                    Slot = ArmArmorSlot.Arms,
                    ArmorProtection = source.ArmorProtection,
                    Sturdiness = source.Sturdiness,
                    MovementSpeedFactor = 1f,
                    SteedMovementSpeedFactor = 1f,
                    Layer = source.Layer,
                    PlayerLevelRequired = source.PlayerLevelRequired,
                    ImpactSoundsFolder = source.ImpactSoundsFolder,
                    // The animated arms are part of the inner character model.
                    IsOuter = false,
                    Texture = Texture2D.Load(CreateTexture(guard.Plate, guard.Trim))
                });
            }
        }
        catch
        {
            foreach (ClothingData data in registered)
                data.Texture.Dispose();
            throw;
        }

        clothing.m_clothingData.Count = Math.Max(clothing.m_clothingData.Count, DiamondGuard + 1);
        foreach (ClothingData data in registered)
            clothing.m_clothingData[data.Index] = data;

        var transforms = ClothingBlock.m_slotTransforms;
        int arms = (int)ArmArmorSlot.Arms;
        if (arms >= transforms.Length)
        {
            _nativeTransforms = transforms;
            _armTransforms = new Matrix[arms + 1];
            Array.Copy(transforms, _armTransforms, transforms.Length);
            _armTransforms[arms] = transforms[(int)ClothingSlot.Torso];
            ClothingBlock.m_slotTransforms = _armTransforms;
        }

        _clothing = clothing;
        _registered = registered.ToArray();
        Display.DeviceReset += RestoreTextures;
    }

    internal static void AddRecipes()
    {
        OnClothingLoaded();
        RemoveRecipes();

        string stick = BlocksManager.Blocks[StickBlock.Index].CraftingId;
        string stringItem = BlocksManager.Blocks[StringBlock.Index].CraftingId;
        string copper = BlocksManager.Blocks[CopperIngotBlock.Index].CraftingId;
        string iron = BlocksManager.Blocks[IronIngotBlock.Index].CraftingId;
        string diamond = BlocksManager.Blocks[DiamondChunkBlock.Index].CraftingId;
        string ironGuard = FormattableString.Invariant($"{_clothing!.CraftingId}:{IronGuard}");

        AddRecipe(WoodenGuard, 1, stick, stringItem, stick);
        AddRecipe(CopperGuard, 2, copper, null, null, null, copper);
        AddRecipe(IronGuard, 3, iron, null, null, null, iron);
        AddRecipe(DiamondGuard, 4, diamond, ironGuard, diamond);
    }

    internal static void Uninstall()
    {
        Display.DeviceReset -= RestoreTextures;
        RemoveRecipes();
        if (_clothing is { } clothing)
        {
            foreach (ClothingData data in _registered)
            {
                if (data.Index < clothing.m_clothingData.Count && ReferenceEquals(clothing.m_clothingData[data.Index], data))
                    clothing.m_clothingData[data.Index] = null!;
                data.Texture.Dispose();
            }

            while (clothing.m_clothingData.Count > WoodenGuard &&
                clothing.m_clothingData[clothing.m_clothingData.Count - 1] is null)
                clothing.m_clothingData.Count--;
        }

        if (_armTransforms is not null && ReferenceEquals(ClothingBlock.m_slotTransforms, _armTransforms))
            ClothingBlock.m_slotTransforms = _nativeTransforms!;

        _clothing = null;
        _registered = [];
        _nativeTransforms = null;
        _armTransforms = null;
    }

    private static void RestoreTextures()
    {
        // Texture2D allocates empty GPU storage before Display fires this event.
        foreach (ClothingData data in _registered)
        {
            if (data.Texture.Tag is Image image)
                data.Texture.SetData(0, image.Pixels);
        }
    }


    private static void AddRecipe(int index, int level, params string?[] ingredients)
    {
        var recipe = new CraftingRecipe
        {
            ResultValue = Terrain.MakeBlockValue(ClothingBlock.Index, 0, ClothingBlock.SetClothingIndex(0, index)),
            ResultCount = 1,
            RequiredPlayerLevel = level,
            Description = $"制作{_clothing!.GetClothingData(index).DisplayName}。"
        };
        Array.Copy(ingredients, recipe.Ingredients, ingredients.Length);
        CraftingRecipesManager.m_recipes.Add(recipe);
        Recipes.Add(recipe);
    }

    private static void RemoveRecipes()
    {
        foreach (CraftingRecipe recipe in Recipes)
            CraftingRecipesManager.m_recipes.Remove(recipe);
        Recipes.Clear();
    }

    private static Image CreateTexture(Color plate, Color trim)
    {
        var image = new Image(64, 64);
        // Both human models share these forearm faces. The other atlas regions remain transparent.
        foreach (int faceX in new[] { 0, 18, 23, 41 })
            PaintPlate(image, faceX, 26, 4, plate, trim);
        PaintPlate(image, 21, 52, 5, plate, trim);
        return image;
    }

    private static void PaintPlate(Image image, int left, int top, int width, Color plate, Color trim)
    {
        const int length = 10;
        for (int row = 0; row < length; row++)
        {
            for (int column = 0; column < width; column++)
            {
                bool edge = row is 0 or length - 1 || column == 0;
                Color color = edge ? trim : plate;
                image.SetPixel(left + column, top + row, color);
            }
        }
    }

    private readonly record struct Guard(int Index, int ArmorSource, string Name, Color Plate, Color Trim);
}
