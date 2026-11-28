// SPDX-License-Identifier: AGPL-3.0-only

using Game;

namespace LivingWilds;

public static class Consumables
{
    private const float DefaultRepeatNauseaThreshold = 2.5f;
    private static readonly Dictionary<int, (float Food, float Hydration, float RepeatNauseaThreshold)> Overrides = new();

    // Register per block contents. Restoration values are fractions of a full bar.
    public static void Register(int contents, float food, float hydration, float repeatNauseaThreshold)
    {
        if (!(food >= 0f && food <= 1f))
            throw new ArgumentOutOfRangeException(nameof(food));
        if (!(hydration >= 0f && hydration <= 1f))
            throw new ArgumentOutOfRangeException(nameof(hydration));
        if (!(repeatNauseaThreshold >= 0f))
            throw new ArgumentOutOfRangeException(nameof(repeatNauseaThreshold));
        Overrides[contents] = (food, hydration, repeatNauseaThreshold);
    }

    public static void Unregister(int contents) => Overrides.Remove(contents);

    internal static Consumable Resolve(int value, Block block)
    {
        int contents = Terrain.ExtractContents(value);
        bool boiled = Boiling.IsBoiled(value);
        bool wooden = block is WoodenBucketItem { ContainsWater: true };
        bool water = contents == WaterBucketBlock.Index || boiled || wooden;
        float food;
        float hydration;
        float sicknessProbability;
        float repeatNauseaThreshold;
        if (water)
        {
            int meatContents = boiled ? CookedMeatBlock.Index : RawMeatBlock.Index;
            int meatValue = Terrain.MakeBlockValue(meatContents);
            Block meat = BlocksManager.Blocks[meatContents];
            food = 0f;
            hydration = meat.GetNutritionalValue(meatValue);
            if (wooden)
                hydration *= 0.5f;
            sicknessProbability = meat.GetSicknessProbability(meatValue);
            repeatNauseaThreshold = float.PositiveInfinity;
        }
        else
        {
            food = block.GetNutritionalValue(value);
            hydration = food > 0f ? contents switch
            {
                PumpkinBlock.Index => 0.10f,
                MilkBucketBlock.Index or PumpkinSoupBucketBlock.Index or MeatSoupBucketBlock.Index => 0.40f,
                EggBlock.Index when EggBlock.GetIsCooked(Terrain.ExtractData(value)) => 0.05f,
                _ => 0f
            } : 0f;
            sicknessProbability = block.GetSicknessProbability(value);
            repeatNauseaThreshold = DefaultRepeatNauseaThreshold;
        }

        if (Overrides.TryGetValue(contents, out var profile))
            (food, hydration, repeatNauseaThreshold) = profile;

        return new Consumable(food, hydration, sicknessProbability, repeatNauseaThreshold, water, boiled);
    }
}

internal readonly record struct Consumable(float Food, float Hydration, float SicknessProbability,
    float RepeatNauseaThreshold, bool WaterBucket, bool Boiled)
{
    internal bool IsEdible => Food > 0f || Hydration > 0f;
}
