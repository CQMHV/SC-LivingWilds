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
    private static (ComponentClothing Clothing, ClothingSlot? Slot, InjuryRegion Region)? _hit;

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

        var blockCollideTranspiler = new HarmonyMethod(typeof(ArmorHits), nameof(ForwardBlockCollision));
        foreach (Type behaviorType in (Type[])[
            typeof(SubsystemBottomSuckerBlockBehavior),
            typeof(SubsystemCactusBlockBehavior),
            typeof(SubsystemSpikesBlockBehavior)
        ])
        {
            harmony.Patch(AccessTools.DeclaredMethod(behaviorType, nameof(SubsystemBlockBehavior.OnCollide)),
                transpiler: blockCollideTranspiler);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RemovePatches() => new Harmony(PatchOwner).UnpatchAll(PatchOwner);

    private static IEnumerable<CodeInstruction> ForwardHitPoint(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        LocalBuilder region = generator.DeclareLocal(typeof(InjuryRegion));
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
            new CodeInstruction(OpCodes.Ldloca, region)
        ]);

        // Scale the remaining health damage only. Armor wear and knockback use the native values.
        MethodInfo resilience = AccessTools.DeclaredPropertyGetter(typeof(ComponentHealth), nameof(ComponentHealth.AttackResilience));
        int healthCalculation = Enumerable.Range(0, code.Count - 1)
            .Single(index => code[index].Calls(resilience) && code[index + 1].opcode == OpCodes.Div);
        code.InsertRange(healthCalculation + 2,
        [
            new CodeInstruction(OpCodes.Ldloc, region),
            CodeInstruction.Call(typeof(ArmorHits), nameof(ScaleHealthDamage))
        ]);

        MethodInfo injure = AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Injure),
            [typeof(float), typeof(ComponentCreature), typeof(bool), typeof(string)]);
        int injuryCall = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(injure));
        var loadRegion = new CodeInstruction(OpCodes.Ldloc, region)
            .MoveLabelsFrom(code[injuryCall]).MoveBlocksFrom(code[injuryCall]);
        code[injuryCall] = CodeInstruction.Call(typeof(ArmorHits), nameof(InjureAt));
        code.Insert(injuryCall, loadRegion);
        return code;
    }

    private static IEnumerable<CodeInstruction> ForwardBlockCollision(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        MethodInfo injure = AccessTools.DeclaredMethod(typeof(ComponentHealth), nameof(ComponentHealth.Injure),
            [typeof(float), typeof(ComponentCreature), typeof(bool), typeof(string)]);
        int call = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(injure));
        var loadBehavior = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[call]).MoveBlocksFrom(code[call]);
        code[call] = CodeInstruction.Call(typeof(ArmorHits), nameof(InjureBlockCollision));
        code.InsertRange(call,
        [
            loadBehavior,
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldarg_3)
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
        ComponentBody target, ComponentCreature? attacker, Vector3 hitPoint, Vector3 hitDirection, out InjuryRegion region)
    {
        var previousHit = _hit;
        try
        {
            _hit = null;
            if (attacker is not null and not ComponentPlayer)
                _hit = (clothing, null, InjuryRegion.None);
            else if (GetHitSlot(target.BoundingBox, hitPoint) is { } slot)
            {
                InjuryRegion arm = clothing.m_clothes.ContainsKey(ArmArmorSlot.Arms)
                    ? ArmHitRegion.GetArmHit(target, hitPoint, hitDirection)
                    : InjuryRegion.None;
                _hit = arm == InjuryRegion.None
                    ? (clothing, slot, GetInjuryRegion(slot, target, hitPoint, hitDirection))
                    : (clothing, ArmArmorSlot.Arms, arm);
            }
            float remaining = clothing.ApplyArmorProtection(attackPower);
            region = _hit?.Region ?? InjuryRegion.None;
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
        InjuryRegion region = animalSlot switch
        {
            ArmArmorSlot.Arms => roll < 0.80f ? InjuryRegion.LeftArm : InjuryRegion.RightArm,
            ClothingSlot.Legs => roll < 0.20f ? InjuryRegion.LeftLeg : InjuryRegion.RightLeg,
            ClothingSlot.Feet => roll < 0.05f ? InjuryRegion.LeftLeg : InjuryRegion.RightLeg,
            ClothingSlot.Head => InjuryRegion.Head,
            ClothingSlot.Torso => InjuryRegion.Torso,
            _ => InjuryRegion.None
        };
        _hit = (clothing, animalSlot, region);
        return animalSlot;
    }

    private static InjuryRegion GetInjuryRegion(ClothingSlot slot, ComponentBody target, Vector3 hitPoint, Vector3 hitDirection) => slot switch
    {
        ClothingSlot.Head => InjuryRegion.Head,
        ClothingSlot.Torso => InjuryRegion.Torso,
        ClothingSlot.Legs or ClothingSlot.Feet => ArmHitRegion.GetLegHit(target, hitPoint, hitDirection),
        _ => InjuryRegion.None
    };

    private static float ScaleHealthDamage(float damage, InjuryRegion region) => damage * (region switch
    {
        InjuryRegion.Head => 1.5f,
        InjuryRegion.LeftArm or InjuryRegion.RightArm or InjuryRegion.LeftLeg or InjuryRegion.RightLeg => 0.75f,
        _ => 1f
    });

    private static void InjureAt(ComponentHealth health, float amount, ComponentCreature? attacker,
        bool ignoreInvulnerability, string cause, InjuryRegion region)
    {
        float previous = health.Health;
        health.Injure(amount, attacker!, ignoreInvulnerability, cause);
        if (region != InjuryRegion.None &&
            TryGetTrackedInjuryLoss(health, previous, out LivingWildsWorld world, out ComponentPlayer player, out float lost))
        {
            world.Injuries.RecordHit(player, region, lost);
        }
    }

    private static void InjureBlockCollision(ComponentHealth health, float amount, ComponentCreature? attacker,
        bool ignoreInvulnerability, string cause, SubsystemBlockBehavior behavior, CellFace cellFace,
        ComponentBody targetBody)
    {
        float previous = health.Health;
        health.Injure(amount, attacker!, ignoreInvulnerability, cause);
        if (!TryGetTrackedInjuryLoss(health, previous, out LivingWildsWorld world, out ComponentPlayer player, out float lost))
            return;

        InjuryRegion region = ResolveBlockCollisionRegion(behavior.SubsystemTerrain, cellFace, targetBody);
        if (region != InjuryRegion.None)
            world.Injuries.RecordHit(player, region, lost);
    }

    private static bool TryGetTrackedInjuryLoss(ComponentHealth health, float previousHealth,
        out LivingWildsWorld world, out ComponentPlayer player, out float healthLost)
    {
        float current = health.Health;
        healthLost = previousHealth - current;
        if (current > 0f && healthLost > 0f &&
            LivingWildsLoader.World is { IsAuthoritative: true } activeWorld &&
            health.Entity?.FindComponent<ComponentPlayer>() is { } targetPlayer &&
            targetPlayer.Entity.Project == activeWorld.Project)
        {
            world = activeWorld;
            player = targetPlayer;
            return true;
        }
        world = null!;
        player = null!;
        return false;
    }

    private static InjuryRegion ResolveBlockCollisionRegion(SubsystemTerrain? subsystemTerrain, CellFace cellFace,
        ComponentBody targetBody)
    {
        BoundingBox targetBox = targetBody.BoundingBox;
        BoundingBox contactBox = FindBlockContactBox(subsystemTerrain, cellFace, targetBox);
        Vector3 hitPoint = new(
            AxisContact(contactBox.Min.X, contactBox.Max.X, targetBox.Min.X, targetBox.Max.X),
            AxisContact(contactBox.Min.Y, contactBox.Max.Y, targetBox.Min.Y, targetBox.Max.Y),
            AxisContact(contactBox.Min.Z, contactBox.Max.Z, targetBox.Min.Z, targetBox.Max.Z));

        Vector3 bodyCenter = 0.5f * (targetBox.Min + targetBox.Max);
        Vector3 blockCenter = 0.5f * (contactBox.Min + contactBox.Max);
        Vector3 delta = bodyCenter - hitPoint;
        if (delta.LengthSquared() < 1e-6f)
            delta = bodyCenter - blockCenter;
        Vector3 hitDirection = delta.LengthSquared() >= 1e-6f ? Vector3.Normalize(delta) : -Vector3.UnitY;

        if (GetHitSlot(targetBox, hitPoint) is not { } slot)
            return InjuryRegion.None;
        if (slot == ClothingSlot.Torso)
        {
            InjuryRegion arm = ArmHitRegion.GetArmHit(targetBody, hitPoint, hitDirection);
            if (arm != InjuryRegion.None)
                return arm;
        }
        return GetInjuryRegion(slot, targetBody, hitPoint, hitDirection);
    }

    private static BoundingBox FindBlockContactBox(SubsystemTerrain? subsystemTerrain, CellFace cellFace,
        BoundingBox targetBox)
    {
        var origin = new Vector3(cellFace.X, cellFace.Y, cellFace.Z);
        BoundingBox[]? localBoxes = null;
        if (subsystemTerrain is not null)
        {
            int cellValue = subsystemTerrain.Terrain.GetCellValue(cellFace.X, cellFace.Y, cellFace.Z);
            Block block = BlocksManager.Blocks[Terrain.ExtractContents(cellValue)];
            localBoxes = block.GetCustomCollisionBoxes(subsystemTerrain, cellValue);
        }

        if (localBoxes is null || localBoxes.Length == 0)
            return new BoundingBox(origin, origin + Vector3.One);

        BoundingBox best = default;
        float bestDistance = float.PositiveInfinity;
        float bestOverlap = -1f;
        foreach (BoundingBox local in localBoxes)
        {
            var worldBox = new BoundingBox(origin + local.Min, origin + local.Max);
            float distance = BoxDistanceSquared(worldBox, targetBox);
            float overlap = BoxOverlapVolume(worldBox, targetBox);
            if (distance < bestDistance || (distance == bestDistance && overlap > bestOverlap))
            {
                best = worldBox;
                bestDistance = distance;
                bestOverlap = overlap;
            }
        }
        return best;
    }

    private static float AxisContact(float blockMin, float blockMax, float targetMin, float targetMax)
    {
        float overlapMin = Math.Max(blockMin, targetMin);
        float overlapMax = Math.Min(blockMax, targetMax);
        return overlapMin <= overlapMax
            ? 0.5f * (overlapMin + overlapMax)
            : Math.Clamp(0.5f * (blockMin + blockMax), targetMin, targetMax);
    }

    private static float AxisGap(float minA, float maxA, float minB, float maxB)
    {
        if (maxA < minB)
            return minB - maxA;
        return maxB < minA ? minA - maxB : 0f;
    }

    private static float BoxDistanceSquared(BoundingBox a, BoundingBox b)
    {
        float dx = AxisGap(a.Min.X, a.Max.X, b.Min.X, b.Max.X);
        float dy = AxisGap(a.Min.Y, a.Max.Y, b.Min.Y, b.Max.Y);
        float dz = AxisGap(a.Min.Z, a.Max.Z, b.Min.Z, b.Max.Z);
        return dx * dx + dy * dy + dz * dz;
    }

    private static float BoxOverlapVolume(BoundingBox a, BoundingBox b)
    {
        float ox = Math.Max(0f, Math.Min(a.Max.X, b.Max.X) - Math.Max(a.Min.X, b.Min.X));
        float oy = Math.Max(0f, Math.Min(a.Max.Y, b.Max.Y) - Math.Max(a.Min.Y, b.Min.Y));
        float oz = Math.Max(0f, Math.Min(a.Max.Z, b.Max.Z) - Math.Max(a.Min.Z, b.Min.Z));
        return ox * oy * oz;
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
