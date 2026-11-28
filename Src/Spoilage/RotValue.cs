// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Concurrent;
using System.Globalization;
using Game;

namespace LivingWilds;

internal static class RotValue
{
    internal const int MinutesPerCheck = 10;
    internal const int UnitsPerCheck = 4;

    // Ordinary foods retain the native damage bit in data bit 4. The eleven higher
    // damage bits hold the progress code and bit 16 distinguishes it from vanilla damage.
    private const int StandardCodeShift = 5;
    private const int StandardCodeCapacity = 1 << 11;
    private const int StandardCodeMask = (StandardCodeCapacity - 1) << StandardCodeShift;
    private const int StandardMarker = 1 << 16;
    private const int StandardProgressMask = StandardMarker | StandardCodeMask;

    // Egg species occupy data bits 4 through 15 and bit 16 stores their native damage.
    // Non-placeable eggs use free data bits 2–3 and the four item light bits for the progress code.
    private const int EggDataCodeShift = 2;
    private const int EggDataCodeMask = 3 << EggDataCodeShift;
    private const int EggLightBits = 4;
    private const int EggLightMask = (1 << EggLightBits) - 1;
    private const int EggCodeCapacity = 1 << (EggLightBits + 2);

    private enum IngredientLayout { Untracked, Standard, Egg }
    private readonly record struct RotProfile(Block Block, bool Egg, int Original, int StageCheck, int ExpiryCheck);

    private static readonly ConcurrentDictionary<Type, bool> StandardLayouts = new();
    private static readonly ConcurrentDictionary<string, IngredientLayout> IngredientLayouts = new();

    internal static int Advance(int value, long progressUnits)
    {
        if (progressUnits <= 0 || !TryGetProfile(value, out RotProfile profile))
            return value;

        int current = DecodeProgress(value, profile);
        if (progressUnits >= profile.ExpiryCheck * UnitsPerCheck - current)
            return profile.Block.GetDamageDestructionValue(profile.Original);

        int progress = current + (int)progressUnits;
        int stageBoundary = profile.StageCheck * UnitsPerCheck;
        bool spoiled = progress >= stageBoundary;
        int code = spoiled ? progress - stageBoundary : progress;
        int updated = profile.Block.SetDamage(profile.Original, spoiled ? 1 : 0);
        int data = Terrain.ExtractData(updated);
        if (profile.Egg)
        {
            data |= (code >> EggLightBits) << EggDataCodeShift;
            updated = Terrain.ReplaceData(updated, data);
            return Terrain.ReplaceLight(updated, code & EggLightMask);
        }

        data |= StandardMarker | (code << StandardCodeShift);
        return Terrain.ReplaceData(updated, data);
    }

    internal static int GetCount(int value) => GetProgressUnits(value) / UnitsPerCheck;

    internal static int GetProgressUnits(int value) =>
        TryGetProfile(value, out RotProfile profile) ? DecodeProgress(value, profile) : 0;

    internal static int GetExpiryUnits(int value) =>
        TryGetProfile(value, out RotProfile profile) ? profile.ExpiryCheck * UnitsPerCheck : 0;

    internal static int GetStackKey(int value) => TryGetProfile(value, out RotProfile profile)
        ? Terrain.ReplaceLight(profile.Original, 0)
        : 0;

    // Preserve the native GetDamage contract for callers outside the rot scanner.
    internal static void KeepVisibleDamage(Block __instance, int value, ref int __result)
    {
        if (__instance.DefaultRotPeriod > 0 && (Terrain.ExtractData(value) & StandardMarker) != 0)
            __result &= 1;
    }

    // Recipe strings include the data bits but not item light. Compare the same input
    // flags and visible damage the unmodified recipe would have seen.
    internal static void NormalizeIngredient(ref string actualIngredient)
    {
        if (string.IsNullOrEmpty(actualIngredient))
            return;
        int separator = actualIngredient.LastIndexOf(':');
        if (separator <= 0 || !int.TryParse(actualIngredient.AsSpan(separator + 1),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int data) ||
            (data & (StandardMarker | EggDataCodeMask)) == 0)
            return;

        string id = actualIngredient[..separator];
        IngredientLayout layout = IngredientLayouts.GetOrAdd(id, FindIngredientLayout);
        if (layout == IngredientLayout.Untracked)
            return;

        int original = StripData(data, layout == IngredientLayout.Egg);
        if (original != data)
            actualIngredient = string.Concat(id, ":", original.ToString(CultureInfo.InvariantCulture));
    }

    private static IngredientLayout FindIngredientLayout(string craftingId)
    {
        foreach (Block block in BlocksManager.FindBlocksByCraftingId(craftingId))
            if (TryGetLayout(block, out bool egg))
                return egg ? IngredientLayout.Egg : IngredientLayout.Standard;
        return IngredientLayout.Untracked;
    }

    private static int ClearProgress(int value, bool egg)
    {
        int data = Terrain.ExtractData(value);
        value = Terrain.ReplaceData(value, StripData(data, egg));
        return egg ? Terrain.ReplaceLight(value, 0) : value;
    }

    private static int StripData(int data, bool egg)
    {
        if (egg)
            return data & ~EggDataCodeMask;
        return (data & StandardMarker) != 0 ? data & ~StandardProgressMask : data;
    }

    private static int ReadProgressCode(int value, bool egg)
    {
        int data = Terrain.ExtractData(value);
        if (egg)
            return (((data & EggDataCodeMask) >> EggDataCodeShift) << EggLightBits) | Terrain.ExtractLight(value);
        return (data & StandardMarker) != 0 ? (data & StandardCodeMask) >> StandardCodeShift : 0;
    }

    private static int DecodeProgress(int value, RotProfile profile)
    {
        int damage = profile.Block.GetDamage(profile.Original);
        if (damage > 1)
            return profile.ExpiryCheck * UnitsPerCheck;

        int stageBoundary = profile.StageCheck * UnitsPerCheck;
        int first = damage == 1 ? stageBoundary : 0;
        int end = damage == 1 ? profile.ExpiryCheck * UnitsPerCheck : stageBoundary;
        int code = ReadProgressCode(value, profile.Egg);
        return code < end - first ? first + code : first;
    }

    private static int ChecksFor(long minutes) => (int)((minutes + MinutesPerCheck - 1) / MinutesPerCheck);

    private static bool TryGetProfile(int value, out RotProfile profile)
    {
        profile = default;
        if (value == 0)
            return false;

        Block block = BlocksManager.Blocks[Terrain.ExtractContents(value)];
        if (!TryGetLayout(block, out bool egg))
            return false;

        int original = ClearProgress(value, egg);
        int period = block.GetRotPeriod(original);
        if (period <= 0)
            return false;

        int stageCheck = ChecksFor(period);
        int expiryCheck = ChecksFor(2L * period);
        int capacity = egg ? EggCodeCapacity : StandardCodeCapacity;
        if (stageCheck * UnitsPerCheck > capacity || (expiryCheck - stageCheck) * UnitsPerCheck > capacity)
            return false;

        profile = new RotProfile(block, egg, original, stageCheck, expiryCheck);
        return true;
    }

    private static bool TryGetLayout(Block block, out bool egg)
    {
        egg = block is EggBlock or FriedEggBlock;
        if (egg || block is BasePumpkinBlock)
            return true;
        return block.DefaultRotPeriod > 0 && StandardLayouts.GetOrAdd(block.GetType(), static type =>
            type.GetMethod(nameof(Block.GetDamage), [typeof(int)])?.DeclaringType == typeof(Block) &&
            type.GetMethod(nameof(Block.SetDamage), [typeof(int), typeof(int)])?.DeclaringType == typeof(Block));
    }
}
