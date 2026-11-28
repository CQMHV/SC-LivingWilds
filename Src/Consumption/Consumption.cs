// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using Game.NetWork.Packages;

namespace LivingWilds;

internal static class Consumption
{
    internal static bool TryEat(LivingWildsWorld world, ComponentPlayer player, int value, Consumable item)
    {
        if (player.ComponentHealth.Health <= 0f || player.ComponentSleep.IsSleeping)
            return false;

        bool restoreHydration = item.Hydration > 0f && world.UsesHydration(player);
        if (item.Food <= 0f && !restoreHydration)
            return false;

        ComponentSickness sickness = player.ComponentSickness;
        bool wasSick = sickness.IsSick;
        if (wasSick && item.SicknessProbability > 0f && !item.WaterBucket)
        {
            Notice(player, 1, true);
            return false;
        }

        ComponentVitalStats stats = player.ComponentVitalStats;
        stats.m_subsystemAudio.PlayRandomSound("Audio/Creatures/HumanEat", 1f, stats.m_random.Float(-0.2f, 0.2f),
            player.ComponentBody.Position, 2f, false);

        float recoveryFactor = wasSick ? 0.75f : 1f;
        if (item.Food > 0f)
            stats.Food += item.Food * recoveryFactor;

        float satiation = 0f;
        if (!float.IsPositiveInfinity(item.RepeatNauseaThreshold))
        {
            // Keep native save/load and decay of recent consumption by block type.
            int contents = Terrain.ExtractContents(value);
            stats.m_satiation.TryGetValue(contents, out satiation);
            satiation += Math.Max(0.5f, Math.Max(item.Food, item.Hydration) * recoveryFactor);
            stats.m_satiation[contents] = satiation;
        }

        if (wasSick)
            sickness.NauseaEffect();
        else
        {
            if (!item.WaterBucket)
                ReportFood(player, item, satiation, stats.Food);

            if (stats.m_random.Bool(item.SicknessProbability) || satiation > item.RepeatNauseaThreshold + 1f)
                sickness.StartSickness();
        }

        if (sickness.IsSick && player.PlayerData.Client is
            { State: ClientState.Playing, IsLocalRemote: false } remote)
            CommonLib.Net?.QueuePackage(new ComponentSicknessPackage(sickness) { To = remote });

        if (restoreHydration)
        {
            DrinkResult result = !item.WaterBucket ? DrinkResult.None
                : !wasSick && sickness.IsSick ? DrinkResult.Sick
                : item.Boiled ? DrinkResult.Boiled : DrinkResult.Raw;
            world.RestoreHydration(player, item.Hydration * recoveryFactor, result);
        }

        player.PlayerStats.FoodItemsEaten++;
        return true;
    }

    private static void ReportFood(ComponentPlayer player, Consumable item, float satiation, float food)
    {
        if (item.SicknessProbability > 0f)
            Notice(player, item.SicknessProbability >= 0.5f ? 3 : 4, true);
        else if (satiation > item.RepeatNauseaThreshold)
            Notice(player, 5, true);
        else if (satiation > Math.Max(0f, item.RepeatNauseaThreshold - 0.5f))
            Notice(player, 6, true);
        else
            Notice(player, food > 0.85f ? 7 : 8, false);
    }

    private static void Notice(ComponentPlayer player, int index, bool notify)
        => player.ComponentGui.DisplaySmallMessage(LanguageControl.Get(ComponentVitalStats.fName, index),
            Color.White, true, notify);
}
