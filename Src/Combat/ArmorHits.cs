// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Engine;
using Game;
using HarmonyLib;

namespace LivingWilds;

internal static class ArmorHits
{
    private const string PatchOwner = "LivingWilds.ArmorHits";
    private const float FeetTop = 0.15f;
    private const float LegsTop = 0.50f;
    private const float TorsoTop = 0.80f;
    private const float AnimalArmRollStart = 0.70f;

    [ThreadStatic]
    private static (ComponentClothing Clothing, ClothingSlot? Slot)? _hit;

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
            Log.Error($"[{PatchOwner}] Could not install position-based armor hits: {error}");
            RemovePatches();
            LoadingScreen.Warning("[LivingWilds] 护甲命中部位规则加载失败，当前使用原版规则。");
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
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentClothing), nameof(ComponentClothing.ApplyArmorProtection)),
            transpiler: new HarmonyMethod(typeof(ArmorHits), nameof(UseHitSlot)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ComponentMiner), nameof(ComponentMiner.AttackBody)),
            transpiler: new HarmonyMethod(typeof(ArmorHits), nameof(ForwardHitPoint)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static IEnumerable<CodeInstruction> ForwardHitPoint(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        LocalBuilder injuryAdjustment = generator.DeclareLocal(typeof(float));
        MethodInfo armor = AccessTools.DeclaredMethod(typeof(ComponentClothing), nameof(ComponentClothing.ApplyArmorProtection));
        int call = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(armor));
        var loadTarget = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[call]).MoveBlocksFrom(code[call]);
        code[call] = CodeInstruction.Call(typeof(ArmorHits), nameof(ApplyArmorAtHit));
        code.InsertRange(call,
        [
            loadTarget,
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldarg_2),
            new CodeInstruction(OpCodes.Ldarg_3),
            new CodeInstruction(OpCodes.Ldloca, injuryAdjustment)
        ]);

        // Scale the remaining health damage only. Armor wear and knockback use the native values.
        MethodInfo resilience = AccessTools.DeclaredPropertyGetter(typeof(ComponentHealth), nameof(ComponentHealth.AttackResilience));
        int healthCalculation = Enumerable.Range(0, code.Count - 1)
            .Single(index => code[index].Calls(resilience) && code[index + 1].opcode == OpCodes.Div);
        code.InsertRange(healthCalculation + 2,
        [
            new CodeInstruction(OpCodes.Ldc_R4, 1f),
            new CodeInstruction(OpCodes.Ldloc, injuryAdjustment),
            new CodeInstruction(OpCodes.Add),
            new CodeInstruction(OpCodes.Mul)
        ]);
        return code;
    }

    private static IEnumerable<CodeInstruction> UseHitSlot(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        IList<LocalVariableInfo> locals = __originalMethod.GetMethodBody()!.LocalVariables;
        int slotLocal = locals.Single(local => local.LocalType == typeof(ClothingSlot)).LocalIndex;
        int store = Enumerable.Range(0, code.Count)
            .Single(index => code[index].IsStloc() && code[index].LocalIndex() == slotLocal);

        MethodInfo nextRoll = AccessTools.DeclaredMethod(typeof(Game.Random), nameof(Game.Random.Float), [typeof(float), typeof(float)]);
        int rollStore = Enumerable.Range(0, store).Single(index => code[index].Calls(nextRoll)) + 1;
        if (!code[rollStore].IsStloc() || locals[code[rollStore].LocalIndex()].LocalType != typeof(float))
            throw new InvalidOperationException("Could not find the native armor hit roll.");

        var loadClothing = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[store]).MoveBlocksFrom(code[store]);
        code.InsertRange(store, [loadClothing, CodeInstruction.LoadLocal(code[rollStore].LocalIndex()),
            CodeInstruction.Call(typeof(ArmorHits), nameof(ResolveSlot))]);
        return code;
    }

    private static float ApplyArmorAtHit(ComponentClothing clothing, float attackPower,
        ComponentBody target, ComponentCreature? attacker, Vector3 hitPoint, Vector3 hitDirection, out float injuryAdjustment)
    {
        var previousHit = _hit;
        try
        {
            _hit = null;
            if (attacker is not null and not ComponentPlayer)
                _hit = (clothing, null);
            else if (GetHitSlot(target.BoundingBox, hitPoint) is { } slot)
            {
                if (clothing.m_clothes.ContainsKey(ArmArmorSlot.Arms) &&
                    ArmHitRegion.IsArmHit(target, hitPoint, hitDirection))
                    slot = ArmArmorSlot.Arms;
                _hit = (clothing, slot);
            }
            float remaining = clothing.ApplyArmorProtection(attackPower);
            injuryAdjustment = _hit?.Slot switch
            {
                ClothingSlot.Head => 0.5f,
                ArmArmorSlot.Arms or ClothingSlot.Legs or ClothingSlot.Feet => -0.25f,
                _ => 0f
            };
            return remaining;
        }
        finally
        {
            _hit = previousHit;
        }
    }

    private static ClothingSlot ResolveSlot(ClothingSlot originalSlot, ComponentClothing clothing, float roll)
    {
        if (_hit is not { } hit || !ReferenceEquals(hit.Clothing, clothing))
            return originalSlot;
        if (hit.Slot is { } slot)
            return slot;

        // The original torso interval is 30–90%. Give its upper 20 points to the arms.
        ClothingSlot animalSlot = originalSlot == ClothingSlot.Torso && roll >= AnimalArmRollStart &&
            clothing.m_clothes.ContainsKey(ArmArmorSlot.Arms) ? ArmArmorSlot.Arms : originalSlot;
        _hit = (clothing, animalSlot);
        return animalSlot;
    }

    private static ClothingSlot? GetHitSlot(BoundingBox bounds, Vector3 hitPoint)
    {
        float height = bounds.Max.Y - bounds.Min.Y;
        if (!float.IsFinite(height) || height <= 0f || !float.IsFinite(hitPoint.Y))
            return null;

        float relativeHeight = (hitPoint.Y - bounds.Min.Y) / height;
        return relativeHeight switch
        {
            < FeetTop => ClothingSlot.Feet,
            < LegsTop => ClothingSlot.Legs,
            < TorsoTop => ClothingSlot.Torso,
            _ => ClothingSlot.Head
        };
    }
}
