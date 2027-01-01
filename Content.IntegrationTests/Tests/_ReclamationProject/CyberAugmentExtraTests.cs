using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Emp;
using Content.Shared._Misfits.Augments;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Interaction;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - augments: the extra effects (laser built-in charge, injector hand, lungs, stomach,
/// brain link EMP, reflex dodge, weak spots) and the Loading Panel.
/// </summary>
[TestFixture]
public sealed class CyberAugmentExtraTests
{
    private static CyberAugmentComponent Augment<T>(IEntityManager em, CyberwareSystem cyber, EntityUid body) where T : IComponent
    {
        var found = cyber.GetAugments(body).First(a => em.HasComponent<T>(a.Uid));
        return found.Comp;
    }

    [Test]
    public async Task ArmLaserFiresFromItsBuiltInCharge()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var laser = em.SpawnEntity("RPAugItemArmLaser", map.GridCoords);
            Assert.That(slots.TryGetSlot(laser, CyberLaserSystem.CellSlot, out var slot));
            if (slot!.Item is { } startCell)
                em.DeleteEntity(startCell);

            var comp = em.GetComponent<CyberLaserComponent>(laser);
            var before = comp.SelfCharge;
            Assert.That(before, Is.GreaterThanOrEqualTo(1f));

            var ev = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), map.GridCoords);
            em.EventBus.RaiseLocalEvent(laser, ev);
            Assert.That(ev.Ammo, Has.Count.EqualTo(1), "no cell: it fires a weak beam");
            Assert.That(ev.Ammo[0].Shootable, Is.TypeOf<HitscanPrototype>());
            Assert.That(((HitscanPrototype) ev.Ammo[0].Shootable).ID, Is.EqualTo("RPAugLaserWeak"));
            Assert.That(comp.SelfCharge, Is.EqualTo(before - 1f).Within(0.01f));

            // With a cell in, the built-in charge isn't touched.
            var cell = em.SpawnEntity("N14MicrofusionCell", map.GridCoords);
            Assert.That(slots.TryInsert(laser, slot, cell, null));
            var ev2 = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), map.GridCoords);
            em.EventBus.RaiseLocalEvent(laser, ev2);
            Assert.That(comp.SelfCharge, Is.EqualTo(before - 1f).Within(0.01f));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InjectorHandInjectsSomeoneNextToYou()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            var containers = em.System<SharedContainerSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            var hand = em.SpawnEntity("RPAugItemInjectorHand", map.GridCoords);
            var dart = em.SpawnEntity("RPTrankDart", map.GridCoords);

            Assert.That(solutions.TryGetSolution(dart, "dart", out var dartSol, out _));
            solutions.TryAddReagent(dartSol!.Value, "Bicaridine", 10, out _);
            // the darts sit in the hand's 3-slot inventory
            var storage = em.GetComponent<Content.Shared.Storage.StorageComponent>(hand);
            Assert.That(containers.Insert(dart, storage.Container));

            var ev = new AfterInteractEvent(user, hand, target, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(hand, ev);
            Assert.That(ev.Handled);

            var blood = em.GetComponent<BloodstreamComponent>(target);
            Assert.That(solutions.TryGetSolution(target, blood.ChemicalSolutionName, out _, out var chem));
            Assert.That(chem!.GetTotalPrototypeQuantity("Bicaridine"), Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(dartSol.Value.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Zero), "the dart is empty but still loaded");

            // and the inventory feeds the gun: one dart counts as one shot, and taking it empties the slot
            var count = new Content.Shared.Weapons.Ranged.Events.GetAmmoCountEvent();
            em.EventBus.RaiseLocalEvent(hand, ref count);
            Assert.That(count.Count, Is.EqualTo(1));
            var shot = em.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().DoTakeAmmo(1, hand, user);
            Assert.That(shot, Has.Count.EqualTo(1));
            Assert.That(storage.Container.ContainedEntities, Is.Empty);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LungsStomachAndBrainLink()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = em.System<SharedSubdermalImplantSystem>();
            var cyber = em.System<CyberwareSystem>();
            var features = em.System<CyberFeaturesSystem>();
            var solutions = em.System<SharedSolutionContainerSystem>();

            // Lungs: 60 seconds of air in the Advanced version.
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var resp = em.GetComponent<RespiratorComponent>(mob);
            var maxBefore = resp.MaxSaturation;
            implants.AddImplant(mob, "RPAugCyberLungsAdv");
            Assert.That(resp.MaxSaturation, Is.EqualTo(maxBefore + 55f).Within(0.01f));

            // Stomach: raw meat turns into food, toxins and radiation are taken out.
            implants.AddImplant(mob, "RPAugCyberStomach");
            var stomachAug = cyber.GetAugments(mob).First(a => em.HasComponent<CyberStomachComponent>(a.Uid)).Uid;
            var stomach = em.System<BodySystem>().GetBodyOrganComponents<StomachComponent>(mob).First().Comp;
            Assert.That(solutions.TryGetSolution(stomach.Owner, StomachSystem.DefaultSolutionName, out var stomachSol, out _));
            solutions.TryAddReagent(stomachSol!.Value, "UncookedAnimalProteins", 4, out _);
            solutions.TryAddReagent(stomachSol.Value, "Toxin", 2, out _);
            features.FilterStomach(mob, em.GetComponent<CyberStomachComponent>(stomachAug));
            var sol = stomachSol.Value.Comp.Solution;
            Assert.That(sol.GetTotalPrototypeQuantity("UncookedAnimalProteins"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(sol.GetTotalPrototypeQuantity("Toxin"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(sol.GetTotalPrototypeQuantity("Nutriment"), Is.GreaterThanOrEqualTo(FixedPoint2.New(4)));

            // Brain Link: an EMP knocks it out.
            implants.AddImplant(mob, "RPAugBrainLink");
            var link = Augment<CyberBrainLinkComponent>(em, cyber, mob);
            Assert.That(link.Active);
            em.System<EmpSystem>().DoEmpEffects(mob, 1000, 5);
            Assert.That(link.Active, Is.False, "EMP shuts the brain link off");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReflexDodgeAndWeakSpots()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var implants = em.System<SharedSubdermalImplantSystem>();
            var cyber = em.System<CyberwareSystem>();
            var damage = em.System<DamageableSystem>();

            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var attacker = em.SpawnEntity("MobHuman", map.GridCoords);

            implants.AddImplant(mob, "RPAugReflexBoosterAdv");
            var dodgeAug = cyber.GetAugments(mob).First(a => em.HasComponent<CyberDodgeComponent>(a.Uid)).Uid;
            em.GetComponent<CyberDodgeComponent>(dodgeAug).Chance = 1f;

            var hit = new DamageSpecifier(proto.Index<DamageTypePrototype>("Blunt"), 10);
            damage.TryChangeDamage(mob, hit, origin: attacker);
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.GreaterThan(FixedPoint2.Zero), "no dodge unless boosted");

            damage.SetAllDamage(mob, em.GetComponent<DamageableComponent>(mob), 0);
            em.EnsureComponent<AugmentReflexBoosterActiveComponent>(mob);
            damage.TryChangeDamage(mob, hit, origin: attacker);
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.Zero), "boosted: the hit is dodged");

            implants.AddImplant(mob, "RPAugTargetingHudAdv");
            var hudAug = cyber.GetAugments(mob).First(a => em.HasComponent<CyberWeakSpotComponent>(a.Uid)).Uid;
            em.GetComponent<CyberWeakSpotComponent>(hudAug).Chance = 1f;
            Assert.That(em.System<CyberFeaturesSystem>().WeakSpotFactor(mob), Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(em.System<CyberFeaturesSystem>().WeakSpotFactor(attacker), Is.EqualTo(1f));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LoadingPanelLoadsAndEjects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        EntityUid mob = default;
        await server.WaitAssertion(() =>
        {
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugIatricMonitor");
            em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugArmLaser");
        });

        await server.WaitRunTicks(90); // the panel button is handed out once a second

        await server.WaitAssertion(() =>
        {
            var panel = em.System<CyberLoadingPanelSystem>();
            Assert.That(em.HasComponent<CyberLoadingPanelComponent>(mob), "body got the Loading Panel button");

            var targets = panel.GetTargets(mob);
            Assert.That(targets, Has.Count.EqualTo(2), "iatric monitor + arm laser");

            var state = panel.BuildState(mob);
            Assert.That(state.Entries, Has.Count.EqualTo(2));

            var iatric = targets.First(t => em.HasComponent<CyberIatricComponent>(t.Target)).Target;
            var beaker = em.SpawnEntity("Beaker", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(mob, beaker));
            Assert.That(panel.LoadInto(mob, iatric, beaker), "vial loads through the panel");
            var storage = em.GetComponent<Content.Shared.Storage.StorageComponent>(iatric);
            Assert.That(storage.Container.ContainedEntities, Does.Contain(beaker), "the vial is in its inventory");

            // #Reclamation Project - injectors fit too (user, 2026-12-13).
            var stimpak = em.SpawnEntity("N14Stimpak", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(mob, stimpak));
            Assert.That(panel.LoadInto(mob, iatric, stimpak), "a stimpak loads too");
            Assert.That(storage.Container.ContainedEntities, Does.Contain(stimpak));

            // Not medicine: refused.
            var apple = em.SpawnEntity("FoodApple", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(mob, apple));
            Assert.That(panel.LoadInto(mob, iatric, apple), Is.False, "an apple went in");

            state = panel.BuildState(mob);
            var entry = state.Entries.First(e => em.GetEntity(e.Target) == iatric);
            Assert.That(entry.Opens, "the panel opens the iatric monitor's inventory");
            Assert.That(entry.Ammo, Does.Contain("2"), "panel shows how many it holds");
        });

        await pair.CleanReturnAsync();
    }
}

/// <summary>#Reclamation Project - augments: Combat Stim tank and Cyber Liver alcohol filter.</summary>
[TestFixture]
public sealed class CyberStimAndLiverTests
{
    [Test]
    public async Task StimTankFillsAndInjects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            var cyber = em.System<CyberwareSystem>();
            var panel = em.System<CyberLoadingPanelSystem>();
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugCombatStim");
            var stim = cyber.GetAugments(mob).First(a => em.HasComponent<CyberStimTankComponent>(a.Uid)).Uid;

            var beaker = em.SpawnEntity("Beaker", map.GridCoords);
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var beakerSol, out _));
            solutions.TryAddReagent(beakerSol!.Value, "Bicaridine", 30, out _);
            Assert.That(panel.LoadInto(mob, stim, beaker));
            Assert.That(solutions.TryGetSolution(stim, "stim_tank", out _, out var tank));
            Assert.That(tank!.Volume, Is.EqualTo(FixedPoint2.New(20)), "tank holds 20u");

            var ev = new Content.Shared._Misfits.Augments.ActivateCombatStimEvent { Performer = mob };
            em.EventBus.RaiseLocalEvent(stim, ev);
            Assert.That(tank.Volume, Is.EqualTo(FixedPoint2.Zero), "the tank was injected");

            var blood = em.GetComponent<BloodstreamComponent>(mob);
            Assert.That(solutions.TryGetSolution(mob, blood.ChemicalSolutionName, out _, out var chem));
            Assert.That(chem!.GetTotalPrototypeQuantity("Bicaridine"), Is.EqualTo(FixedPoint2.New(20)));

            // Only the user's chems: no built-in buff, so nothing to wear off and no poison (user, 2026-12-07).
            Assert.That(ev.Handled, "using it didn't start the cooldown");
            Assert.That(em.HasComponent<Content.Shared._Misfits.Augments.AugmentCombatStimActiveComponent>(mob), Is.False, "the tank version still has the Vault-Tec buff");
            var empty = new Content.Shared._Misfits.Augments.ActivateCombatStimEvent { Performer = mob };
            em.EventBus.RaiseLocalEvent(stim, empty);
            Assert.That(empty.Handled, Is.False, "an empty tank started the cooldown");
            Assert.That(em.HasComponent<Content.Shared._Misfits.Augments.AugmentCombatStimActiveComponent>(mob), Is.False);
            Assert.That(em.System<Content.Shared.Actions.SharedActionsSystem>().GetActions(mob)
                .Count(a => em.GetComponent<MetaDataComponent>(a.Id).EntityPrototype?.ID == "RPActionCombatStimTank"), Is.EqualTo(1), "stim button");

            // The Vault-Tec one keeps its buff and its poison.
            var vault = em.SpawnEntity("MobHuman", map.GridCoords);
            var old = em.System<SharedSubdermalImplantSystem>().AddImplant(vault, "MisfitsCombatStimImplant")!.Value;
            em.EventBus.RaiseLocalEvent(old, new Content.Shared._Misfits.Augments.ActivateCombatStimEvent { Performer = vault });
            Assert.That(em.GetComponent<Content.Shared._Misfits.Augments.AugmentCombatStimActiveComponent>(vault).ToxinDamageOnExpiry, Is.EqualTo(25f));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LiverBurnsOffAlcohol()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        EntityUid mob = default;
        EntityUid noLiver = default;
        await server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            noLiver = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugCyberLiverAdv");
            foreach (var m in new[] { mob, noLiver })
            {
                var blood = em.GetComponent<BloodstreamComponent>(m);
                Assert.That(solutions.TryGetSolution(m, blood.ChemicalSolutionName, out var chem, out _));
                solutions.TryAddReagent(chem!.Value, "Ethanol", 10, out _);
            }
        });

        await server.WaitRunTicks(200);

        await server.WaitAssertion(() =>
        {
            var solutions = em.System<SharedSolutionContainerSystem>();
            FixedPoint2 Left(EntityUid m)
            {
                var blood = em.GetComponent<BloodstreamComponent>(m);
                solutions.TryGetSolution(m, blood.ChemicalSolutionName, out _, out var chem);
                return chem!.GetTotalPrototypeQuantity("Ethanol");
            }

            Assert.That(Left(mob), Is.LessThan(Left(noLiver)), "the cyber liver clears alcohol faster");
        });

        await pair.CleanReturnAsync();
    }
}

/// <summary>#Reclamation Project - augments: every augment, the injector hand and the bio-injector guns
/// show a real sprite state in the client (no missing-texture error sprite).</summary>
[TestFixture]
public sealed class CyberAugmentSpriteTests
{
    [Test]
    public async Task EveryAugmentSpriteExists()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        var proto = client.ResolveDependency<IPrototypeManager>();
        var entMan = client.ResolveDependency<IEntityManager>();

        var ids = new List<string>();
        foreach (var p in proto.EnumeratePrototypes<EntityPrototype>())
        {
            if (!p.Abstract && (p.ID.StartsWith("RPAug") || p.ID is "RPWeaponBioInjectorPistol" or "RPWeaponBioInjectorRifle"))
                ids.Add(p.ID);
        }

        await client.WaitAssertion(() =>
        {
            var sprites = entMan.System<Robust.Client.GameObjects.SpriteSystem>();
            var fallback = sprites.GetFallbackState();
            foreach (var id in ids)
            {
                var icon = sprites.GetPrototypeIcon(proto.Index<EntityPrototype>(id));
                Assert.That(ReferenceEquals(icon, fallback), Is.False, $"{id} shows the missing-sprite icon");
            }

            Assert.That(ids.Count, Is.GreaterThanOrEqualTo(58), "augments + popped-out items + bio guns checked");

            // #Reclamation Project - popped-out augment items show the augment's picture in your hand slot and nothing on your body.
            // The arm blades are the exception: they use the game's arm blade sprite, in your hand too.
            var factory = client.ResolveDependency<IComponentFactory>();
            foreach (var blade in new[] { "RPAugItemBlade", "RPAugItemBladeAdv" })
            {
                var spawnedBlade = entMan.Spawn(blade);
                var bladeRsi = entMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(spawnedBlade).BaseRSI?.Path.ToString() ?? "";
                Assert.That(bladeRsi, Does.Contain("armblade.rsi"), $"{blade} uses the arm blade sprite");
                entMan.DeleteEntity(spawnedBlade);
            }

            foreach (var id in ids.Where(i => i.StartsWith("RPAugItem") && !i.StartsWith("RPAugItemBlade")))
            {
                var p = proto.Index<EntityPrototype>(id);
                Assert.That(p.TryGetComponent<Content.Shared.Item.ItemComponent>(out var item, factory), id);
                var inhand = item!.InhandVisuals; // (read once: the analyzer only allows reading it)
                foreach (var hand in new[] { Content.Shared.Hands.Components.HandLocation.Left, Content.Shared.Hands.Components.HandLocation.Right })
                {
                    Assert.That(inhand.TryGetValue(hand, out var layers) && layers.Count == 0, $"{id} draws nothing in the {hand} hand");
                }
                // (the picture file is only filled in once the item exists, so spawn a client-side copy)
                var spawned = entMan.Spawn(id);
                var rsi = entMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(spawned).BaseRSI?.Path.ToString() ?? "";
                Assert.That(rsi.Contains("augments.rsi") || rsi.Contains("flesh_hand_injector.rsi"), $"{id} uses its augment's picture (has '{rsi}')");
                entMan.DeleteEntity(spawned);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>#Reclamation Project - bio-injector rifle: a 12-dart inventory and fire rate 4; pistol: 6 darts;
    /// the dart arm (injector hand): fire rate 4.</summary>
    [Test]
    public async Task BioInjectorGunsHoldTheirDarts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            var rifle = em.SpawnEntity("RPWeaponBioInjectorRifle", map.GridCoords);
            for (var i = 0; i < 12; i++)
                Assert.That(storage.Insert(rifle, em.SpawnEntity("RPTrankDart", map.GridCoords), out _, playSound: false), $"dart {i + 1} fits");
            Assert.That(storage.Insert(rifle, em.SpawnEntity("RPTrankDart", map.GridCoords), out _, playSound: false), Is.False, "13th doesn't");
            Assert.That(em.GetComponent<GunComponent>(rifle).FireRate, Is.EqualTo(4f));

            var ammo = new Content.Shared.Weapons.Ranged.Events.GetAmmoCountEvent();
            em.EventBus.RaiseLocalEvent(rifle, ref ammo);
            Assert.That(ammo.Count, Is.EqualTo(12), "fires from the inventory");

            var pistol = em.SpawnEntity("RPWeaponBioInjectorPistol", map.GridCoords);
            Assert.That(em.GetComponent<BallisticAmmoProviderComponent>(pistol).Capacity, Is.EqualTo(6));

            var hand = em.SpawnEntity("RPAugItemInjectorHand", map.GridCoords);
            Assert.That(em.GetComponent<GunComponent>(hand).FireRate, Is.EqualTo(4f));
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// #Reclamation Project - Dermal Shields block 5 hits from the front. A whole shotgun blast is one hit, armour-piercing
    /// rounds (which skip armour) are blocked too, and the 6th hit gets through.
    /// </summary>
    [Test]
    public async Task DermalShieldBlocksSixHitsAndAShotgunBlastIsOne()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid mob = default, shooter = default;
        CyberDermalShieldComponent shield = default!;
        var pellet = new DamageSpecifier();
        pellet.DamageDict["Piercing"] = FixedPoint2.New(5);

        await server.WaitAssertion(() =>
        {
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var aug = em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugDermalShieldsAdv")!.Value;
            shield = em.GetComponent<CyberDermalShieldComponent>(aug);
            Assert.That(shield.Charges, Is.EqualTo(6));
            Assert.That(shield.Recharge, Is.EqualTo(TimeSpan.FromSeconds(30)));
            shield.Recharge = TimeSpan.FromSeconds(8); // longer than the shooting below, so the test stays short

            // Stand the shooter straight in front.
            var xforms = em.System<SharedTransformSystem>();
            var facing = xforms.GetWorldRotation(mob).ToWorldVec();
            shooter = em.SpawnEntity("MobHuman", map.GridCoords.Offset(facing * 2));

            // One shotgun blast: 8 pellets at once. All blocked, one charge used.
            var damage = em.System<DamageableSystem>();
            for (var i = 0; i < 8; i++)
                damage.TryChangeDamage(mob, pellet, origin: shooter);
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.Zero), "a pellet got through");
            Assert.That(shield.Charges, Is.EqualTo(5), "a shotgun blast should cost one charge");
        });

        // Five more single shots, a moment apart. The armour-piercing one is blocked too.
        for (var shot = 0; shot < 5; shot++)
        {
            await pair.RunTicksSync(10);
            var ap = shot == 0;
            await server.WaitAssertion(() =>
                em.System<DamageableSystem>().TryChangeDamage(mob, pellet, ignoreResistances: ap, origin: shooter));
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.Zero),
                "the shield let a hit through before its 6 were used (armour-piercing?)");
            Assert.That(shield.Charges, Is.EqualTo(0));
        });

        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            em.System<DamageableSystem>().TryChangeDamage(mob, pellet, origin: shooter);
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.GreaterThan(FixedPoint2.Zero),
                "the 7th hit should get through");
        });

        // Hits come back one at a time (user, 2026-12-26), and blocking more never holds up the one on its way.
        var next = 0f;
        await server.WaitPost(() => next = (float) (shield.NextRecharge - server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime).TotalSeconds);
        Assert.That(next, Is.InRange(1f, 7.5f), "shooting more held up the next hit");
        await pair.RunSeconds(next + 0.5f);
        await server.WaitAssertion(() => Assert.That(shield.Charges, Is.EqualTo(1), "not one hit back"));
        await pair.RunSeconds(8);
        await server.WaitAssertion(() => Assert.That(shield.Charges, Is.EqualTo(2), "not a second hit back"));

        await pair.CleanReturnAsync();
    }

    /// <summary>The normal ones: 3 hits, one back every 60 seconds, and not together with the advanced ones (user, 2026-12-26).</summary>
    [Test]
    public async Task NormalDermalShieldBlocksThree()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid mob = default, shooter = default;
        CyberDermalShieldComponent shield = default!;
        var bullet = new DamageSpecifier();
        bullet.DamageDict["Piercing"] = FixedPoint2.New(5);
        await pair.Server.WaitAssertion(() =>
        {
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            shield = em.GetComponent<CyberDermalShieldComponent>(em.System<SharedSubdermalImplantSystem>().AddImplant(mob, "RPAugDermalShields")!.Value);
            Assert.That((shield.Charges, shield.MaxCharges, shield.Recharge), Is.EqualTo((3, 3, TimeSpan.FromSeconds(60))));
            var better = em.SpawnEntity("RPAugDermalShieldsAdv", map.GridCoords);
            Assert.That(em.System<CyberwareSystem>().CanFit(mob, better, em.GetComponent<CyberAugmentComponent>(better), out _), Is.False, "both at once");
            shooter = em.SpawnEntity("MobHuman", map.GridCoords.Offset(em.System<SharedTransformSystem>().GetWorldRotation(mob).ToWorldVec() * 2));
        });
        for (var shot = 1; shot <= 4; shot++)
        {
            await pair.RunTicksSync(10);
            await pair.Server.WaitAssertion(() =>
            {
                em.System<DamageableSystem>().TryChangeDamage(mob, bullet, origin: shooter);
                Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage > FixedPoint2.Zero, Is.EqualTo(shot == 4), $"hit {shot}");
            });
        }
        await pair.RunSeconds(61);
        await pair.Server.WaitAssertion(() => Assert.That(shield.Charges, Is.EqualTo(1), "one hit back after 60 seconds"));
        await pair.CleanReturnAsync();
    }

    /// <summary>The piston fists' knockdown waits between uses; the knockback does not (user, 2026-12-27).</summary>
    [Test]
    public async Task PistonFistKnockdownHasACooldown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var id in new[] { "RPAugPistonFists", "RPAugPistonFistsAdv" })
                {
                    var aug = proto.Index<EntityPrototype>(id);
                    Assert.That(aug.TryGetComponent<CyberPistonFistComponent>(out var piston, pair.Server.ResolveDependency<IComponentFactory>()),
                        Is.True, $"{id} has pistons");
                    if (piston!.Knockdown <= TimeSpan.Zero)
                        continue;

                    Assert.That(piston.KnockdownCooldown, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(5)),
                        $"{id} waits at least five seconds between knockdowns");
                }
            });
        });
        await pair.CleanReturnAsync();
    }
}
