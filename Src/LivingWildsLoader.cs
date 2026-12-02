// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using GameEntitySystem;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace LivingWilds;

public sealed class LivingWildsLoader : ModLoader
{
    private static readonly ConditionalWeakTable<ComponentGui, HydrationHud> Huds = new();
    private LivingWildsMessage? _registeredPacket;
    internal static LivingWildsWorld? World { get; private set; }

    public override void __ModInitialize()
    {
        ModsManager.RegisterHook(nameof(GuiUpdate), this);
        ModsManager.RegisterHook(nameof(OnPlayerDead), this);
        ModsManager.RegisterHook(nameof(OnLoadingFinished), this);
        ModsManager.RegisterHook(nameof(DeadBeforeDrops), this);
        ModsManager.RegisterHook(nameof(AttackBody), this);
        ModsManager.RegisterHook(nameof(OnMinerHit), this);
        CraftingRecipesManager.Initialized += EggCooking.ExpandRecipes;
        CraftingRecipesManager.Initialized += ArmGuards.AddRecipes;
        GameManager.ProjectLoaded += AttachWorld;
        GameManager.ProjectDisposed += DetachWorld;
        Log.Information("[LivingWilds] Loaded for Survivalcraft Net API 1.42.");
    }

    public override void OnLoadingFinished(List<Action> actions)
    {
        actions.Add(PickableLifetime.Install);
        actions.Add(RotRules.Install);
        actions.Add(FoodStackHooks.Install);
        actions.Add(FoodStackIcons.Install);
        actions.Add(ArmArmorSlot.Install);
        actions.Add(ArmorHits.Install);
        actions.Add(FallInjuries.Install);
        actions.Add(InjuryEffects.Install);
        actions.Add(Sprinting.Install);
        var packet = new LivingWildsMessage();
        PackageManager.RegisterPackage(packet);
        _registeredPacket = packet;
    }

    public override void OnXdbLoad(XElement database)
    {
        string nativeType = typeof(ComponentClothing).FullName!;
        string modType = typeof(DrinkClothing).FullName!;
        var classes = database.DescendantsAndSelf()
            .Attributes("Value")
            .Where(attribute => attribute.Value == nativeType || attribute.Value == modType)
            .ToArray();
        if (classes.Length == 0)
            throw new InvalidOperationException("LivingWilds could not find the original clothing component in API 1.42.");

        foreach (XAttribute attribute in classes)
            attribute.Value = modType;

        WoodenBucketBehavior.Register(database);
        CorpseEntity.Register(database);
        BirdLoot.UpdateSmallBirdDrops(database);
    }

    public override void ModDispose()
    {
        Sprinting.Uninstall();
        InjuryEffects.Uninstall();
        FallInjuries.Uninstall();
        ArmorHits.Uninstall();
        ArmArmorSlot.Uninstall();
        FoodStackIcons.Uninstall();
        FoodStackHooks.Uninstall();
        RotRules.Uninstall();
        PickableLifetime.Uninstall();
        CraftingRecipesManager.Initialized = (CraftingRecipesManager.Initialized - EggCooking.ExpandRecipes)!;
        CraftingRecipesManager.Initialized = (CraftingRecipesManager.Initialized - ArmGuards.AddRecipes)!;
        ArmGuards.Uninstall();
        GameManager.ProjectLoaded -= AttachWorld;
        GameManager.ProjectDisposed -= DetachWorld;
        if (World is { } world)
            DetachWorld(world.Project);
        if (_registeredPacket is { } packet)
            PackageManager.UnRegisterPackage(packet);
        MedicalSupplyBlock.DisposeTextures();
        HydrationHud.DisposeTexture();
        SprintHud.DisposeTextures();
    }

    private void AttachWorld(Project project)
    {
        var world = new LivingWildsWorld(project, CommonLib.WorkType);
        World = world;
        project.FindSubsystem<SubsystemUpdate>().AddUpdateable(world);
    }

    private static void DetachWorld(Project project)
    {
        FoodStackAging.Forget(project);
        if (World is { } world && world.Project == project)
        {
            world.Flush();
            project.FindSubsystem<SubsystemUpdate>().RemoveUpdateable(world);
            World = null;
        }
    }

    public override void OnPlayerDead(PlayerData player)
    {
        if (World is { IsAuthoritative: true } world && world.Project == player.Project)
            world.Reset(player);
    }

    public override void DeadBeforeDrops(ComponentHealth health, out bool pass)
    {
        pass = false;
        if (health.m_componentPlayer is { } player)
            MedicalTreatment.Interrupt(player);
        CorpseHooks.CaptureDeath(health);
    }

    public override void OnMinerHit(ComponentMiner miner, ComponentBody componentBody, Vector3 hitPoint,
        Vector3 hitDirection, ref float attackPower, ref float playerProbability, ref float creatureProbability, out bool Hitted)
    {
        InjuryEffects.ModifyMelee(miner, ref attackPower, ref playerProbability);
        Hitted = false;
    }

    public override bool AttackBody(ComponentBody target, ComponentCreature attacker, Vector3 hitPoint,
        Vector3 hitDirection, ref float attackPower, bool isMeleeAttack)
        => CorpseHooks.Attack(target, attacker, hitPoint, ref attackPower, isMeleeAttack);

    public static float GetHydration(ComponentPlayer player)
        => World?.GetHydration(player) ?? LivingWildsWorld.InitialHydration;

    public override void GuiUpdate(ComponentGui gui)
    {
        if (World is not { } world || gui.m_componentPlayer is not { } player ||
            player.Entity.Project != world.Project || player.PlayerData.GameWidget is null)
            return;

        if (gui.ModalPanelWidget is ClothingWidget clothing)
            ArmArmorSlot.AddWidget(clothing);

        if (player.ComponentHealth.Health > 0f && world.Injuries.TryGet(player, out InjurySnapshot injuries))
            InjuryHud.Refresh(gui, injuries);

        SprintHud.Refresh(gui, player);

        var hud = Huds.GetValue(gui, key => new HydrationHud(key));
        bool enabled = world.UsesHydration(player) && player.ComponentHealth.Health > 0f;
        float hydration = world.GetHydration(player);
        hud.Refresh(hydration, enabled);
        if (enabled && gui.ModalPanelWidget is VitalStatsWidget stats)
            HydrationHud.RefreshStats(stats, hydration, world.GetHydrationFactors(player.PlayerData));
    }
}
