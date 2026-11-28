// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using GameEntitySystem;

namespace LivingWilds;

internal static class CorpseHooks
{
    private const float MeleeReach = 2.25f;

    internal static void CaptureDeath(ComponentHealth health)
    {
        if (CommonLib.WorkType == WorkType.Client ||
            health.Entity.FindComponent<ComponentPlayer>() is not { } player ||
            CommonLib.GetEffectiveGameMode(player.PlayerData) == GameMode.Creative)
            return;

        Entity? corpse = null;
        try
        {
            corpse = CorpseEntity.Create(player);
            CorpseLoot loot = corpse.FindComponent<CorpseLoot>(true)!;
            // Leave the stock death branch intact. It saves the player and sees empty inventories.
            loot.TryCapture(player, () => CorpseEntity.Publish(corpse));
        }
        catch (Exception error)
        {
            Log.Warning($"[LivingWilds] Could not create a player corpse: {error.Message}");
        }
        finally
        {
            if (corpse is not null && !corpse.IsAddedToProject)
                corpse.Dispose();
        }
    }

    internal static bool Attack(ComponentBody target, ComponentCreature attacker, Vector3 hitPoint,
        ref float attackPower, bool isMeleeAttack)
    {
        Entity corpse = target.Entity;
        if (corpse.FindComponent<CorpseLoot>() is not { } loot)
            return false;

        float power = attackPower;
        attackPower = 0f;
        if (CommonLib.WorkType == WorkType.Client || !corpse.IsAddedToProject || !isMeleeAttack ||
            !float.IsFinite(power) || power <= 0f || attacker is not ComponentPlayer player ||
            player.Project != target.Project || player.ComponentHealth.Health <= 0f ||
            !(Vector3.DistanceSquared(hitPoint, player.ComponentCreatureModel.EyePosition) <= MeleeReach * MeleeReach))
            return true;

        Scatter(target, loot);
        return true;
    }

    internal static void Scatter(ComponentBody target, CorpseLoot loot)
    {
        Entity corpse = target.Entity;
        Vector3 position = target.Position + new Vector3(0f, 0.22f, 0f);
        if (!loot.TryScatter(position))
            return;

        // Remove after the current engine update or native melee hit has finished using the entity.
        SubsystemTime time = target.Project.FindSubsystem<SubsystemTime>(true);
        time.QueueGameTimeDelayedExecution(time.GameTime, () =>
        {
            if (!corpse.IsAddedToProject)
                return;
            Project project = corpse.Project;
            CorpseEntity.Remove(corpse);
            project.FindSubsystem<SubsystemParticles>(true).AddParticleSystem(
                new KillParticleSystem(project.FindSubsystem<SubsystemTerrain>(true), position, 0.45f));
        });
    }
}
