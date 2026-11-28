// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Globalization;
using Engine;
using Game;
using Game.NetWork;
using Game.NetWork.Packages;
using HarmonyLib;

namespace LivingWilds;

internal static class RotRules
{
    private const double CheckIntervalSeconds = RotValue.MinutesPerCheck * 60d;
    private const string PatchOwner = "LivingWilds.RotRules";
    private static readonly ConditionalWeakTable<SubsystemItemsScanner, SubsystemRotBlockBehavior> RotSubsystems = new();
    private static bool _installed;

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not install counted spoilage: {error}");
            try
            {
                RemovePatches();
                LoadingScreen.Warning("[LivingWilds] 腐烂计次规则加载失败，当前使用原版规则。");
            }
            catch (Exception rollbackError)
            {
                Log.Error($"[{PatchOwner}] Could not remove incomplete spoilage patches: {rollbackError}");
                LoadingScreen.Warning("[LivingWilds] 腐烂计次规则未能完整加载。");
            }
        }
    }

    internal static void Uninstall()
    {
        if (_installed)
            RemovePatches();
        _installed = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPatches()
    {
        var harmony = new Harmony(PatchOwner);
        Patch(typeof(SubsystemItemsScanner), nameof(SubsystemItemsScanner.Update), typeof(RotRules), nameof(WakeScanner));
        Patch(typeof(SubsystemRotBlockBehavior), "ItemsScanned", typeof(RotRules), nameof(AdvanceScannedItems));
        Patch(typeof(SubsystemRotBlockBehavior), nameof(SubsystemRotBlockBehavior.OnPoll), typeof(TerrainRot), nameof(TerrainRot.OnPoll));
        Patch(typeof(SubsystemTerrain), nameof(SubsystemTerrain.ChangeCellNet), typeof(TerrainRot), nameof(TerrainRot.OnCellChanged), postfix: true);
        Patch(typeof(BasePumpkinBlock), nameof(BasePumpkinBlock.GetDropValues), typeof(TerrainRot), nameof(TerrainRot.KeepRotInPumpkinDrops), postfix: true);
        Patch(typeof(Block), nameof(Block.GetDamage), typeof(RotValue), nameof(RotValue.KeepVisibleDamage), postfix: true);
        Patch(typeof(CraftingRecipesManager), "CompareIngredients", typeof(RotValue), nameof(RotValue.NormalizeIngredient));
        Patch(typeof(RecipaediaDescriptionScreen), "GetBlockProperties", typeof(RotRules), nameof(ShowMaximumStorage), postfix: true);

        void Patch(Type target, string method, Type hooks, string hook, bool postfix = false)
        {
            MethodInfo original = AccessTools.Method(target, method)
                ?? throw new MissingMethodException(target.FullName, method);
            MethodInfo callback = AccessTools.DeclaredMethod(hooks, hook)
                ?? throw new MissingMethodException(hooks.FullName, hook);
            var patch = new HarmonyMethod(callback);
            harmony.Patch(original, prefix: postfix ? null : patch, postfix: postfix ? patch : null);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static void WakeScanner(SubsystemItemsScanner __instance)
    {
        if (CommonLib.WorkType == WorkType.Client)
            return;

        SubsystemRotBlockBehavior rot = RotSubsystems.GetValue(__instance,
            scanner => scanner.Project.FindSubsystem<SubsystemRotBlockBehavior>(true));
        if (rot.m_isRotEnabled && DueChecks(rot) > 0)
            __instance.m_nextAutomaticScanTime = 0;
    }

    private static bool AdvanceScannedItems(SubsystemRotBlockBehavior __instance, ReadOnlyList<ScannedItemData> items)
    {
        int due = DueChecks(__instance);
        if (due <= 0 || CommonLib.WorkType == WorkType.Client)
            return false;

        double boundary = Math.Floor(__instance.m_subsystemGameInfo.TotalElapsedGameTime / CheckIntervalSeconds);
        __instance.m_lastRotTime = boundary * CheckIntervalSeconds;
        __instance.m_rotStep = (int)(boundary * RotValue.MinutesPerCheck);
        if (!__instance.m_isRotEnabled)
            return false;

        var temperature = new RotTemperature(__instance.SubsystemTerrain.Terrain);
        foreach (ScannedItemData item in items)
        {
            if (item.Container is ComponentInventoryBase inventory &&
                FoodStackState.HasGroups(inventory, item.IndexInContainer))
            {
                FoodStackAging.Age(inventory, item.IndexInContainer, (long)temperature.ForItem(item) * due);
                continue;
            }

            if (BlocksManager.Blocks[Terrain.ExtractContents(item.Value)] is not { DefaultRotPeriod: > 0 })
                continue;

            int value = RotValue.Advance(item.Value, (long)temperature.ForItem(item) * due);
            if (value == item.Value || !__instance.m_subsystemItemsScanner.TryModifyItem(item, value))
                continue;

            if (item.Container is Pickable pickable)
            {
                if (value == 0)
                    pickable.ToRemove = true;
                else if (CommonLib.WorkType == WorkType.Server)
                    // The native create message refreshes the value of an existing pickable ID.
                    CommonLib.Net.QueuePackage(new PickablePackage(pickable, PickablePackage.PickType.Create));
            }
        }

        TerrainRot.Advance(__instance, due, temperature);
        FoodStackAging.SeparateReady(__instance.Project);
        return false;
    }

    private static void ShowMaximumStorage(int value, Dictionary<string, string> __result)
    {
        const string section = nameof(RecipaediaDescriptionScreen);
        string label = LanguageControl.Get(section, 6);
        if (!__result.ContainsKey(label))
            return;

        int expiry = RotValue.GetExpiryUnits(value);
        if (expiry <= 0)
            return;

        int checks = (expiry + RotTemperature.ColdUnits - 1) / RotTemperature.ColdUnits;
        float daySpeed = GameManager.Project?.FindSubsystem<SubsystemGameInfo>(false)?.WorldSettings.DaySpeed ?? 1f;
        float dayLength = 1200f * daySpeed;
        if (dayLength <= 0f)
            dayLength = 1200f;
        string days = (checks * CheckIntervalSeconds / dayLength).ToString("0.0", CultureInfo.CurrentCulture);
        __result[label] = string.Format(CultureInfo.CurrentCulture, LanguageControl.Get(section, 25), days);
    }

    private static int DueChecks(SubsystemRotBlockBehavior rot)
    {
        double current = Math.Floor(rot.m_subsystemGameInfo.TotalElapsedGameTime / CheckIntervalSeconds);
        double previous = Math.Floor(rot.m_lastRotTime / CheckIntervalSeconds);
        return (int)Math.Clamp(current - previous, 0, int.MaxValue);
    }
}
