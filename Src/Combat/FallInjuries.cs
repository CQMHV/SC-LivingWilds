// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using Game.NetWork.Packages;
using HarmonyLib;

namespace LivingWilds;

internal static class FallInjuries
{
    private const string PatchOwner = "LivingWilds.FallInjuries";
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
            Log.Error($"[{PatchOwner}] Could not install fall injury tracking: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 摔落伤势规则加载失败。");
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
        MethodInfo handle = AccessTools.DeclaredMethod(typeof(ComponentHealthPackage), nameof(ComponentHealthPackage.Handle));
        MethodInfo cause = AccessTools.DeclaredMethod(typeof(ComponentHealthPackage), "NormalizeCause");
        // Keep the original network handler and replace the damage call inside its request callback.
        MethodInfo applyRequest = PatchProcessor.GetOriginalInstructions(handle)
            .Where(code => code.opcode == OpCodes.Ldftn)
            .Select(code => (MethodInfo)code.operand)
            .Distinct()
            .Single(callback => PatchProcessor.GetOriginalInstructions(callback).Any(code => code.Calls(cause)));

        var harmony = new Harmony(PatchOwner);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Update)),
            transpiler: new HarmonyMethod(typeof(FallInjuries), nameof(TrackLocalFall)));
        harmony.Patch(applyRequest, transpiler: new HarmonyMethod(typeof(FallInjuries), nameof(TrackRequestedFall)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static IEnumerable<CodeInstruction> TrackLocalFall(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo resilience = AccessTools.DeclaredPropertyGetter(typeof(ComponentHealth), nameof(ComponentHealth.FallResilience));
        FieldInfo wasStanding = AccessTools.DeclaredField(typeof(ComponentHealth), "m_wasStanding");
        MethodInfo injure = AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Injure));
        int fallCalculation = code.FindLastIndex(instruction => instruction.Calls(resilience));
        int fallEnd = fallCalculation >= 0
            ? code.FindIndex(fallCalculation + 1, instruction => instruction.StoresField(wasStanding))
            : -1;
        if (fallCalculation < 0 || fallEnd < 0)
            throw new InvalidOperationException("Could not locate the native fall damage block.");

        // ComponentHealth.Update has separate fall Injure calls for WorkType.Local and WorkType.Server.
        int replaced = 0;
        for (int i = fallCalculation + 1; i < fallEnd; i++)
        {
            if (!code[i].Calls(injure))
                continue;
            code[i] = CodeInstruction.Call(typeof(FallInjuries), nameof(InjureFall))
                .MoveLabelsFrom(code[i]).MoveBlocksFrom(code[i]);
            replaced++;
        }
        if (replaced == 0)
            throw new InvalidOperationException("Could not locate any native fall damage call.");
        return code;
    }

    private static IEnumerable<CodeInstruction> TrackRequestedFall(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        MethodInfo cause = AccessTools.DeclaredMethod(typeof(ComponentHealthPackage), "NormalizeCause");
        MethodInfo injure = AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Injure));
        int resolveCause = code.FindIndex(instruction => instruction.Calls(cause));
        int call = code.FindIndex(resolveCause + 1, instruction => instruction.Calls(injure));
        if (resolveCause < 0 || call < 0)
            throw new InvalidOperationException("Could not locate the native injury request call.");

        LocalBuilder request = generator.DeclareLocal(typeof(ComponentHealthPackage.RequestInjureType));
        var loadType = new CodeInstruction(OpCodes.Ldloc, request).MoveLabelsFrom(code[call]).MoveBlocksFrom(code[call]);
        code[call] = CodeInstruction.Call(typeof(FallInjuries), nameof(InjureRequested));
        code.Insert(call, loadType);

        var copyType = new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(code[resolveCause]).MoveBlocksFrom(code[resolveCause]);
        code.InsertRange(resolveCause, [copyType, new CodeInstruction(OpCodes.Stloc, request)]);
        return code;
    }

    private static void InjureRequested(ComponentHealth health, float amount, ComponentCreature? attacker,
        bool ignoreInvulnerability, string cause, ComponentHealthPackage.RequestInjureType request)
    {
        if (request == ComponentHealthPackage.RequestInjureType.Fall)
            InjureFall(health, amount, attacker, ignoreInvulnerability, cause);
        else
            health.Injure(amount, attacker!, ignoreInvulnerability, cause);
    }

    private static void InjureFall(ComponentHealth health, float amount, ComponentCreature? attacker,
        bool ignoreInvulnerability, string cause)
    {
        float before = health.Health;
        if (!float.IsFinite(amount) || amount <= 0f || before <= 0f ||
            LivingWildsLoader.World is not { IsAuthoritative: true } world ||
            health.Entity?.FindComponent<ComponentPlayer>() is not { } player || player.Entity.Project != world.Project)
        {
            health.Injure(amount, attacker!, ignoreInvulnerability, cause);
            return;
        }

        float leftImpact = amount * 0.5f;
        health.Injure(leftImpact, attacker!, ignoreInvulnerability, cause);
        float afterLeft = health.Health;
        if (afterLeft <= 0f)
            return;

        health.Injure(amount - leftImpact, attacker!, ignoreInvulnerability, cause);
        float afterRight = health.Health;
        if (afterRight > 0f)
            world.Injuries.RecordFall(player, Math.Max(0f, before - afterLeft), Math.Max(0f, afterLeft - afterRight));
    }
}
