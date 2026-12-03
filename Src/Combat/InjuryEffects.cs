// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using Game.NetWork;
using Game.NetWork.Packages;
using HarmonyLib;

namespace LivingWilds;

internal static class InjuryEffects
{
    private const string PatchOwner = "LivingWilds.InjuryEffects";
    internal const float HeadHitChancePenalty = 0.20f;
    private const float HealthPenaltyPerPart = 0.10f;
    private const float DamagedArmPenalty = 0.25f;
    internal const float DamagedWalkingPenalty = 0.25f;
    private const float TreatmentMovementPenalty = 0.25f;
    internal const float DamagedTorsoRecoveryFactor = 0.60f;
    private static bool _installed;

    internal static void ModifyMelee(ComponentMiner miner, ref float attackPower, ref float playerProbability)
    {
        InjurySnapshot injuries = GetInjuries(miner.ComponentPlayer);
        attackPower *= GetArmEfficiency(injuries);
        if (injuries.IsDamaged(InjuryRegion.Head))
            playerProbability = Math.Clamp(playerProbability - HeadHitChancePenalty, 0f, 1f);
    }

    internal static float GetMaxHealth(InjurySnapshot injuries)
        => 1f - HealthPenaltyPerPart * ((injuries.IsDamaged(InjuryRegion.Head) ? 1 : 0) +
            (injuries.IsDamaged(InjuryRegion.Torso) ? 1 : 0));

    internal static bool CanSprint(ComponentPlayer player)
    {
        InjurySnapshot injuries = GetInjuries(player);
        return !injuries.IsDamaged(InjuryRegion.LeftLeg) && !injuries.IsDamaged(InjuryRegion.RightLeg);
    }

    internal static float GetWalkingPenalty(InjurySnapshot injuries)
        => DamagedWalkingPenalty * ((injuries.IsDamaged(InjuryRegion.LeftLeg) ? 1 : 0) +
            (injuries.IsDamaged(InjuryRegion.RightLeg) ? 1 : 0));

    internal static void ClampHealth(ComponentPlayer player)
    {
        if (LivingWildsLoader.World is not { IsAuthoritative: true } world ||
            player.Entity?.Project != world.Project || player.ComponentHealth is not { } health)
            return;

        float maximum = GetMaxHealth(world.Injuries.Get(player));
        if (health.Health <= maximum)
            return;

        health.Health = maximum;
        if (CommonLib.WorkType == WorkType.Server)
            CommonLib.Net.QueuePackage(new ComponentHealthPackage(health));
    }

    internal static void Install()
    {
        try
        {
            ApplyPatches();
            _installed = true;
        }
        catch (Exception error)
        {
            Log.Error($"[{PatchOwner}] Could not install body injury effects: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 部位损坏效果加载失败。");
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
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentMiner), nameof(ComponentMiner.CalculateDigTime)),
            postfix: new HarmonyMethod(typeof(InjuryEffects), nameof(ScaleDigTime)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentPlayer), nameof(ComponentPlayer.Update)),
            transpiler: new HarmonyMethod(typeof(MedicalTreatment), nameof(MedicalTreatment.ReadUseInput)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentLocomotion), "NormalMovement"),
            transpiler: new HarmonyMethod(typeof(InjuryEffects), nameof(AdjustNormalMovementSpeed)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentLocomotion), "LadderMovement"),
            transpiler: new HarmonyMethod(typeof(InjuryEffects), nameof(AdjustLadderSpeed)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Update)),
            transpiler: new HarmonyMethod(typeof(InjuryEffects), nameof(AdjustNaturalHealing)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Heal)),
            transpiler: new HarmonyMethod(typeof(InjuryEffects), nameof(AdjustHealCap)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static InjurySnapshot GetInjuries(ComponentPlayer? player)
        => player is not null && LivingWildsLoader.World is { } world && player.Entity?.Project == world.Project
            ? world.Injuries.Get(player)
            : InjurySnapshot.Healthy;

    internal static float GetArmEfficiency(InjurySnapshot injuries)
        => 1f - DamagedArmPenalty * ((injuries.IsDamaged(InjuryRegion.LeftArm) ? 1 : 0) +
            (injuries.IsDamaged(InjuryRegion.RightArm) ? 1 : 0));

    private static void ScaleDigTime(ComponentMiner __instance, ref float __result)
    {
        __result /= GetArmEfficiency(GetInjuries(__instance.ComponentPlayer));
    }

    private static IEnumerable<CodeInstruction> AdjustNormalMovementSpeed(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        ReplaceBackwardScale(code);
        InsertMovementScale(code, nameof(ComponentLocomotion.WalkSpeed), nameof(ScaleWalkingSpeed));
        InsertMovementScale(code, nameof(ComponentLocomotion.SwimSpeed), nameof(ScaleTreatmentSpeed));
        return code;
    }

    private static void ReplaceBackwardScale(List<CodeInstruction> code)
    {
        int backward = Enumerable.Range(0, code.Count)
            .Single(index => code[index].opcode == OpCodes.Ldc_R4 &&
                code[index].operand is float factor && factor == 0.6f);
        FieldInfo player = AccessTools.DeclaredField(typeof(ComponentLocomotion), "m_componentPlayer");
        var loadPlayer = new CodeInstruction(OpCodes.Ldarg_0)
            .MoveLabelsFrom(code[backward])
            .MoveBlocksFrom(code[backward]);
        code[backward] = loadPlayer;
        code.InsertRange(backward + 1,
        [
            new CodeInstruction(OpCodes.Ldfld, player),
            CodeInstruction.Call(typeof(Sprinting), nameof(Sprinting.ResolveNativeBackwardScale))
        ]);
    }

    private static IEnumerable<CodeInstruction> AdjustLadderSpeed(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        InsertMovementScale(code, nameof(ComponentLocomotion.LadderSpeed), nameof(ScaleTreatmentSpeed));
        return code;
    }

    private static void InsertMovementScale(List<CodeInstruction> code, string property, string scale)
    {
        MethodInfo getSpeed = AccessTools.DeclaredPropertyGetter(typeof(ComponentLocomotion), property);
        // In the native methods the final speed read feeds the requested velocity.
        int speed = code.FindLastIndex(instruction => instruction.Calls(getSpeed));
        if (speed < 0)
            throw new InvalidOperationException($"Could not locate locomotion speed {property}.");
        FieldInfo player = AccessTools.DeclaredField(typeof(ComponentLocomotion), "m_componentPlayer");
        code.InsertRange(speed + 1,
        [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, player),
            CodeInstruction.Call(typeof(InjuryEffects), scale)
        ]);
    }

    private static float ScaleWalkingSpeed(float speed, ComponentPlayer? player)
    {
        float legPenalty = GetWalkingPenalty(GetInjuries(player));
        return speed * Math.Max(0f, 1f - legPenalty - GetTreatmentMovementPenalty(player)) * Sprinting.GetSpeedMultiplier(player);
    }

    private static float ScaleTreatmentSpeed(float speed, ComponentPlayer? player)
        => speed * (1f - GetTreatmentMovementPenalty(player));

    private static float GetTreatmentMovementPenalty(ComponentPlayer? player)
        => MedicalTreatment.IsTreating(player) ? TreatmentMovementPenalty : 0f;

    private static IEnumerable<CodeInstruction> AdjustNaturalHealing(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo heal = AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Heal), [typeof(float)]);
        int call = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(heal));
        var naturalHealing = CodeInstruction.Call(typeof(InjuryEffects), nameof(HealNaturally));
        code[call] = naturalHealing.MoveLabelsFrom(code[call]).MoveBlocksFrom(code[call]);
        return code;
    }

    private static void HealNaturally(ComponentHealth health, float amount)
    {
        if (GetInjuries(health.m_componentPlayer).IsDamaged(InjuryRegion.Torso))
            amount *= DamagedTorsoRecoveryFactor;
        health.Heal(amount);
    }

    private static IEnumerable<CodeInstruction> AdjustHealCap(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo min = AccessTools.DeclaredMethod(typeof(MathUtils), nameof(MathUtils.Min), [typeof(float), typeof(float)]);
        int limit = Enumerable.Range(0, code.Count - 1)
            .Single(index => code[index].opcode == OpCodes.Ldc_R4 &&
                code[index].operand is float maximum && maximum == 1f && code[index + 1].Calls(min));
        var loadHealth = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[limit]).MoveBlocksFrom(code[limit]);
        code[limit] = loadHealth;
        code.Insert(limit + 1, CodeInstruction.Call(typeof(InjuryEffects), nameof(ResolveHealCap)));
        return code;
    }

    private static float ResolveHealCap(ComponentHealth health)
        => GetMaxHealth(GetInjuries(health.m_componentPlayer));
}
