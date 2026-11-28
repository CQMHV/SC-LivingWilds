// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Engine;
using Game;
using Game.NetWork;
using HarmonyLib;

namespace LivingWilds;

internal static class PickableLifetime
{
    private const string PatchOwner = "LivingWilds.PickableLifetime";
    private const int StackLimit = 100;
    private const float NormalLifetime = 300f;
    private const float CrowdedLifetime = 150f;
    private static AssemblyLoadContext? _loadContext;

    internal static void Install()
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(PickableLifetime).Assembly)!;
        context.Resolving += ResolveHarmony;
        try
        {
            ApplyPatch();
            _loadContext = context;
        }
        catch (Exception error)
        {
            context.Resolving -= ResolveHarmony;
            Log.Error($"[{PatchOwner}] Could not patch ground-drop lifetime: {error}");
            LoadingScreen.Warning("[LivingWilds] 掉落物超时规则加载失败，当前使用原版时限。");
        }
    }

    internal static void Uninstall()
    {
        if (_loadContext is not { } context)
            return;

        RemovePatch();
        context.Resolving -= ResolveHarmony;
        _loadContext = null;
    }

    private static Assembly? ResolveHarmony(AssemblyLoadContext context, AssemblyName name)
    {
        if (name.Name != "0Harmony" || name.Version != new Version(2, 4, 2, 0))
            return null;

        using Stream stream = typeof(PickableLifetime).Assembly.GetManifestResourceStream("LivingWilds.Harmony")
            ?? throw new InvalidOperationException("The mod package is missing its Harmony assembly.");
        return context.LoadFromStream(stream);
    }

    private static MethodInfo FindUpdate() => typeof(SubsystemPickables).GetMethod(
        nameof(SubsystemPickables.Update), [typeof(float)])!;

    // Register the embedded assembly resolver before the JIT encounters a Harmony type.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyPatch()
    {
        MethodInfo transpiler = typeof(PickableLifetime).GetMethod(nameof(ReplaceLifetime),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        new Harmony(PatchOwner).Patch(FindUpdate(), transpiler: new HarmonyMethod(transpiler));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatch() => new Harmony(PatchOwner).Unpatch(
        FindUpdate(), HarmonyPatchType.Transpiler, PatchOwner);

    private static IEnumerable<CodeInstruction> ReplaceLifetime(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var pickables = AccessTools.Field(typeof(SubsystemPickables), "m_pickables");
        var removals = AccessTools.Field(typeof(SubsystemPickables), "m_pickablesToRemove");
        var count = AccessTools.PropertyGetter(typeof(List<Pickable>), nameof(List<Pickable>.Count));
        var saturate = AccessTools.Method(typeof(MathUtils), nameof(MathUtils.Saturate), [typeof(float)]);
        var lerp = AccessTools.Method(typeof(MathUtils), nameof(MathUtils.Lerp), [typeof(float), typeof(float), typeof(float)]);
        var getLifetime = AccessTools.Method(typeof(PickableLifetime), nameof(GetFrameLifetime));

        // Match the stock age-limit calculation by fields, constants, and the consumed local.
        const int calculationLength = 16;
        int start = Enumerable.Range(0, code.Count - calculationLength).Single(index =>
            code[index].opcode == OpCodes.Ldarg_0 && code[index + 1].LoadsField(pickables) &&
            code[index + 2].Calls(count) && code[index + 3].opcode == OpCodes.Ldarg_0 &&
            code[index + 4].LoadsField(removals) && code[index + 5].Calls(count) &&
            code[index + 6].opcode == OpCodes.Sub && code[index + 7].IsStloc() &&
            code[index + 8].LoadsConstant(300d) && code[index + 9].LoadsConstant(90d) &&
            code[index + 10].IsLdloc() && code[index + 11].opcode == OpCodes.Conv_R4 &&
            code[index + 12].LoadsConstant(60d) && code[index + 13].opcode == OpCodes.Div &&
            code[index + 14].Calls(saturate) && code[index + 15].Calls(lerp) &&
            code[index + calculationLength].IsStloc());

        if (code.Skip(start + 1).Take(calculationLength - 1).Any(instruction =>
            instruction.labels.Count > 0 || instruction.blocks.Count > 0))
            throw new InvalidOperationException("The stock lifetime calculation contains an unexpected control-flow boundary.");

        // Use one threshold for all drops this update, even while expired items are removed.
        LocalBuilder frameLifetime = generator.DeclareLocal(typeof(float));
        var loadLifetime = new CodeInstruction(OpCodes.Ldloc, frameLifetime);
        loadLifetime.labels.AddRange(code[start].labels);
        loadLifetime.blocks.AddRange(code[start].blocks);
        code.RemoveRange(start, calculationLength);
        code.Insert(start, loadLifetime);
        code.InsertRange(0,
        [
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call, getLifetime),
            new CodeInstruction(OpCodes.Stloc, frameLifetime)
        ]);
        return code;
    }

    private static float GetFrameLifetime(SubsystemPickables subsystem)
    {
        // Remote clients receive the native removal packet from the host.
        if (CommonLib.WorkType == WorkType.Client)
            return float.PositiveInfinity;

        int stacks = 0;
        foreach (Pickable pickable in subsystem.Pickables)
        {
            if (!pickable.ToRemove && ++stacks > StackLimit)
                return CrowdedLifetime;
        }
        return NormalLifetime;
    }
}
