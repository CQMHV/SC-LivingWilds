// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Engine.Media;
using Game;

namespace LivingWilds;

public abstract class MedicalSupplyBlock : FlatBlock
{
    private const string Category = "医疗";
    private static readonly HashSet<MedicalSupplyBlock> Initialized = [];

    private readonly string[] _icon;
    private Texture2D? _texture;

    protected MedicalSupplyBlock(string name, string description, string craftingId, string[] icon)
    {
        DefaultDisplayName = name;
        DefaultDescription = description;
        DefaultCategory = Category;
        CraftingId = craftingId;
        MaxStacking = 12;
        IsCollidable = false;
        IsPlaceable = false;
        _icon = icon;
    }

    public override void Initialize()
    {
        base.Initialize();
        Block reference = BlocksManager.Blocks[StringBlock.Index];
        FirstPersonScale = reference.FirstPersonScale;
        FirstPersonOffset = reference.FirstPersonOffset;
        FirstPersonRotation = reference.FirstPersonRotation;
        InHandScale = reference.InHandScale;
        InHandOffset = reference.InHandOffset;
        InHandRotation = reference.InHandRotation;
        Density = reference.Density;
        if (_texture is not null)
            return;

        _texture = Texture2D.Load(CreateIcon());
        if (Initialized.Count == 0)
            Display.DeviceReset += RestoreTextures;
        Initialized.Add(this);
    }

    // Each icon fills its own texture. The stock flat-item renderer still calculates atlas UVs.
    public override int GetTextureSlotCount(int value) => 1;

    public override void DrawBlock(PrimitivesRenderer3D renderer, int value, Color color, float size,
        ref Matrix matrix, DrawBlockEnvironmentData environmentData)
    {
        if (_texture is { } texture)
            BlocksManager.DrawFlatBlock(renderer, value, size, ref matrix, texture, color, false, environmentData);
    }

    internal static void DisposeTextures()
    {
        Display.DeviceReset -= RestoreTextures;
        foreach (MedicalSupplyBlock block in Initialized)
        {
            block._texture?.Dispose();
            block._texture = null;
        }
        Initialized.Clear();
    }

    private static void RestoreTextures()
    {
        foreach (MedicalSupplyBlock block in Initialized)
            if (block._texture is { Tag: Image image } texture)
                texture.SetData(0, image.Pixels);
    }

    private Image CreateIcon()
    {
        var image = new Image(_icon[0].Length, _icon.Length);
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                image.SetPixel(x, y, _icon[y][x] switch
                {
                    'k' => new Color(36, 33, 30),
                    'd' => new Color(68, 83, 53),
                    'g' => new Color(99, 121, 73),
                    'h' => new Color(147, 153, 106),
                    'c' => new Color(248, 241, 216),
                    'r' => new Color(163, 92, 68),
                    'm' => new Color(110, 57, 53),
                    'w' => new Color(223, 212, 183),
                    'b' => new Color(181, 159, 124),
                    _ => Color.Transparent
                });
        return image;
    }
}

public sealed class SurgeryKitBlock : MedicalSupplyBlock
{
    public const int Index = 1018;

    public SurgeryKitBlock() : base("医疗包", "装有多种手术器械的器材包。", "LivingWilds.SurgeryKit",
    [
        "................",
        ".....kkkkkk.....",
        "....kk....kk....",
        "....kh....hk....",
        "..kkkkkkkkkkkk..",
        ".kkhhhhhhhhhhkk.",
        ".khgggggggggghk.",
        ".kgggggcggggggk.",
        ".kgggggcggggggk.",
        ".kgggccccccgggk.",
        ".kgggggcggggggk.",
        ".kgggggcggggggk.",
        ".kddddddddddddk.",
        "..kkkkkkkkkkkk..",
        "................",
        "................",
    ]) { }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        string cloth = BlocksManager.Blocks[CanvasBlock.Index].CraftingId;
        string stringIngredient = BlocksManager.Blocks[StringBlock.Index].CraftingId;
        string powder = FlowerPowderBlock.CompressedMixedIngredient;
        yield return new CraftingRecipe
        {
            Ingredients =
            [
                cloth, stringIngredient, cloth,
                stringIngredient, powder, stringIngredient,
                cloth, stringIngredient, cloth
            ],
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = 2,
            RequiredPlayerLevel = 1f,
            Description = "四角放布，四边放绳子，中央放压缩混合花粉，制成两个医疗包。"
        };
    }
}

public sealed class SmallSurgeryKitBlock : MedicalSupplyBlock
{
    public const int Index = 1019;

    public SmallSurgeryKitBlock() : base("小医疗包", "装有基础手术器械的小包。", "LivingWilds.SmallSurgeryKit",
    [
        "................",
        "................",
        "................",
        "......kkkk......",
        ".....krhhmk.....",
        "....kkkkkkkk....",
        "...krrhhhhrrk...",
        "...krmmcmmrrk...",
        "...krmmcmmrrk...",
        "...krcccccmmk...",
        "...krmmcmmmmk...",
        "...kmmmcmmmmk...",
        "....kkkkkkkk....",
        "................",
        "................",
        "................",
    ]) { }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        string stringIngredient = BlocksManager.Blocks[StringBlock.Index].CraftingId;
        string powder = FlowerPowderBlock.MixedIngredient;
        yield return new CraftingRecipe
        {
            Ingredients =
            [
                stringIngredient, powder, stringIngredient,
                stringIngredient, powder, stringIngredient,
                stringIngredient, powder, stringIngredient
            ],
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = 2,
            RequiredPlayerLevel = 1f,
            Description = "左右两列放绳子，中央一列放混合花粉，制成两个小医疗包。"
        };
    }
}

public sealed class BandageBlock : MedicalSupplyBlock
{
    public const int Index = 1020;

    public BandageBlock() : base("绷带", "手持长按使用，可尝试包扎一处流血伤口。", "LivingWilds.Bandage",
    [
        "................",
        "................",
        "................",
        "................",
        "...kkkkkkkkk....",
        "..kwwwwwwwwwk...",
        ".kwhbbbhwwwbk...",
        ".kwhbcbhwwbbk...",
        ".kwhbbbhwbbbk...",
        ".kbwhhhwbbbhkk..",
        "..kbbbbbbhwwwwk.",
        "...kkkkkkwwwwkk.",
        ".........kkkkk..",
        "................",
        "................",
        "................",
    ]) { }

    public override IEnumerable<CraftingRecipe> GetProceduralCraftingRecipes()
    {
        string cord = BlocksManager.Blocks[StringBlock.Index].CraftingId;
        string cloth = BlocksManager.Blocks[CanvasBlock.Index].CraftingId;
        var recipe = new CraftingRecipe
        {
            ResultValue = Terrain.MakeBlockValue(Index),
            ResultCount = 1,
            RequiredPlayerLevel = 1f,
            Description = "将一块布夹在两根绳子之间，制成一条绷带。"
        };
        recipe.Ingredients[0] = cord;
        recipe.Ingredients[1] = cloth;
        recipe.Ingredients[2] = cord;
        yield return recipe;
    }
}
