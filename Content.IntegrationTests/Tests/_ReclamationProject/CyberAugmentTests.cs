using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - augments: stats, capacity, the Body Expander, the Director's kill switch,
/// saving between rounds and the Arm Laser's power dial.
/// </summary>
[TestFixture]
public sealed class CyberAugmentTests
{
    [Test]
    public async Task OnlyKeepAugmentsGetsTheAugmentWhitelistDiscount()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var keep = prototypes.Index<Content.Shared.Traits.TraitPrototype>(SharedAugmentWhitelistSystem.KeepTrait);
            var other = prototypes.Index<Content.Shared.Traits.TraitPrototype>("ReclamationCyberneticist");
            Assert.That(SharedAugmentWhitelistSystem.PointsFor(keep, false), Is.EqualTo(-10));
            Assert.That(SharedAugmentWhitelistSystem.PointsFor(keep, true), Is.Zero);
            Assert.That(SharedAugmentWhitelistSystem.PointsFor(other, true), Is.EqualTo(other.Points));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryAugmentAndImplanterLoads()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var augments = prototypes.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.ID.StartsWith("RPAug") && p.Components.ContainsKey("CyberAugment"))
                .ToList();
            Assert.That(augments.Count, Is.GreaterThanOrEqualTo(38), "augments are missing");

            foreach (var proto in augments)
            {
                Assert.That(prototypes.HasIndex<EntityPrototype>(proto.ID + "Implanter"), $"{proto.ID} has no implanter");
                var spawned = entities.SpawnEntity(proto.ID, map.GridCoords);
                entities.DeleteEntity(spawned);
            }

            // The machines, pop-out items and body expander spawn and delete cleanly too.
            var others = prototypes.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && (p.ID.StartsWith("RPAugItem") || p.ID == "RPBodyExpander"
                    || p.ID == "RPAugmentChamber" || p.ID == "RPInstituteAugmentFabricator"))
                .ToList();
            Assert.That(others.Count, Is.GreaterThanOrEqualTo(14)); // #Reclamation Project - one arm rifle now, not three
            foreach (var proto in others)
            {
                var spawned = entities.SpawnEntity(proto.ID, map.GridCoords);
                entities.DeleteEntity(spawned);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentsGiveStatsAndCapacity()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = entities.System<SharedSubdermalImplantSystem>();
            var cyber = entities.System<CyberwareSystem>();
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);

            var legs = implants.AddImplant(mob, "RPAugSpeedLegsAdv")!.Value;
            var body = entities.GetComponent<CyberBodyComponent>(mob);
            Assert.That(body.SpeedMultiplier, Is.EqualTo(1.2f).Within(0.001f));

            // They have an off button (user, 2026-12-25).
            var toggle = entities.GetComponent<CyberActionsComponent>(legs);
            Assert.That(toggle.Actions.Select(a => a.Id), Does.Contain("RPActionAugSpeedLegsToggle"));
            entities.EventBus.RaiseLocalEvent(legs, new CyberSpeedLegsToggleEvent { Performer = mob });
            Assert.That(body.SpeedMultiplier, Is.EqualTo(1f).Within(0.001f), "the button doesn't turn them off");
            entities.EventBus.RaiseLocalEvent(legs, new CyberSpeedLegsToggleEvent { Performer = mob });
            Assert.That(body.SpeedMultiplier, Is.EqualTo(1.2f).Within(0.001f), "the button doesn't turn them on again");
            Assert.That(body.Used, Is.EqualTo(2));
            Assert.That(body.Overloaded, Is.False);

            implants.AddImplant(mob, "RPAugNeuralExpansion");
            Assert.That(body.Capacity, Is.EqualTo(8), "neural expansion should give +2");

            // 2 + 0 + 3 + 2 + 1 = 8 fits; one more goes over.
            implants.AddImplant(mob, "RPAugMuscleBoosterAdv");
            implants.AddImplant(mob, "RPAugCyberHeart"); // the normal subdermal plating is gone (user, 2026-12-13)
            implants.AddImplant(mob, "RPAugToolArmSurgery");
            Assert.That(body.Used, Is.EqualTo(8));
            Assert.That(body.Overloaded, Is.False);
            Assert.That(body.MeleeMultiplier, Is.EqualTo(1.2f).Within(0.001f));

            implants.AddImplant(mob, "RPAugPistonFists");
            Assert.That(body.Used, Is.EqualTo(10));
            Assert.That(body.Overloaded, Is.True, "going over capacity should overload");

            // #Reclamation Project - over the limit you start hallucinating (user, 2026-12-13).
            Assert.That(entities.TryGetComponent<Content.Shared._Misfits.Hallucinations.HallucinationsComponent>(mob, out var hall),
                "an overloaded body should be hallucinating");
            Assert.That(hall!.Intensity, Is.GreaterThanOrEqualTo(3));
            Assert.That(hall.FlavorDataset.Id, Is.EqualTo("CyberOverloadHallucinations"));

            Assert.That(cyber.TryAddExpanderDose(mob), Is.True);
            Assert.That(body.Capacity, Is.EqualTo(16));
            Assert.That(body.Overloaded, Is.False, "the body expander should fix the overload");
            Assert.That(cyber.TryAddExpanderDose(mob), Is.True);
            Assert.That(cyber.TryAddExpanderDose(mob), Is.True);
            Assert.That(cyber.TryAddExpanderDose(mob), Is.True);
            Assert.That(body.Capacity, Is.EqualTo(8 + 4 * 8), "four doses, +8 each");
            Assert.That(cyber.TryAddExpanderDose(mob), Is.False, "only four doses");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UniqueAndSlotLimits()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var cyber = entities.System<CyberwareSystem>();
            var implants = entities.System<SharedSubdermalImplantSystem>();
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);

            implants.AddImplant(mob, "RPAugNeuralExpansion");
            var second = entities.SpawnEntity("RPAugNeuralExpansion", map.GridCoords);
            Assert.That(cyber.CanFit(mob, second, entities.GetComponent<CyberAugmentComponent>(second), out _), Is.False,
                "neural expansion is one per person");

            implants.AddImplant(mob, "RPAugCyberEyes");
            var eyes = entities.SpawnEntity("RPAugCyberEyesAdv", map.GridCoords);
            Assert.That(cyber.CanFit(mob, eyes, entities.GetComponent<CyberAugmentComponent>(eyes), out _), Is.False,
                "eyes have only one slot");

            implants.AddImplant(mob, "RPAugCyberHeart");
            var heart = entities.SpawnEntity("RPAugCyberHeartAdv", map.GridCoords);
            Assert.That(cyber.CanFit(mob, heart, entities.GetComponent<CyberAugmentComponent>(heart), out _), Is.True,
                "the heart slot can be doubled");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirectorKillSwitchAndBackdoor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = entities.System<SharedSubdermalImplantSystem>();
            var cyber = entities.System<CyberwareSystem>();
            var control = entities.System<CyberImplantControlSystem>();
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);

            var legs = implants.AddImplant(mob, "RPAugSpeedLegsAdv")!.Value;
            var aug = entities.GetComponent<CyberAugmentComponent>(legs);
            var body = entities.GetComponent<CyberBodyComponent>(mob);
            Assert.That(aug.InstituteMade, Is.True);
            Assert.That(body.SpeedMultiplier, Is.EqualTo(1.2f).Within(0.001f));

            control.Switch(legs, aug, true);
            Assert.That(aug.Active, Is.False, "shut off should stop it");
            Assert.That(body.SpeedMultiplier, Is.EqualTo(1f).Within(0.001f));

            control.Switch(legs, aug, false);
            Assert.That(aug.Active, Is.True, "turn on should start it again");

            aug.BackdoorCut = true;
            control.Switch(legs, aug, true);
            Assert.That(aug.Active, Is.True, "a cut backdoor can't be shut off");

            var normal = implants.AddImplant(mob, "RPAugCyberHeart")!.Value;
            Assert.That(entities.GetComponent<CyberAugmentComponent>(normal).InstituteMade, Is.False,
                "anyone-made augments have no backdoor");

            cyber.Break(legs, aug);
            Assert.That(aug.Active, Is.False, "a broken augment never works");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentsSaveAndComeBack()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = entities.System<SharedSubdermalImplantSystem>();
            var cyber = entities.System<CyberwareSystem>();
            var control = entities.System<CyberImplantControlSystem>();
            var persistence = entities.System<CyberPersistenceSystem>();
            var first = entities.SpawnEntity("MobHuman", map.GridCoords);

            var legs = implants.AddImplant(first, "RPAugSpeedLegsAdv")!.Value;
            implants.AddImplant(first, "RPAugCyberLungs");
            cyber.TryAddExpanderDose(first);
            var legsAug = entities.GetComponent<CyberAugmentComponent>(legs);
            control.Switch(legs, legsAug, true);
            legsAug.BackdoorCut = true;

            var saved = persistence.Snapshot(first);
            Assert.That(saved.Augments.Select(a => a.Proto), Is.EquivalentTo(new[] { "RPAugSpeedLegsAdv", "RPAugCyberLungs" }));
            Assert.That(saved.ExpanderDoses, Is.EqualTo(1));

            var next = entities.SpawnEntity("MobHuman", map.GridCoords);
            persistence.Restore(next, saved);
            var restored = cyber.GetAugments(next).ToList();
            Assert.That(restored.Count, Is.EqualTo(2));
            var restoredLegs = restored.Single(a => entities.GetComponent<MetaDataComponent>(a.Uid).EntityPrototype!.ID == "RPAugSpeedLegsAdv");
            Assert.That(restoredLegs.Comp.ShutDown, Is.True, "a shut-off augment stays off next round");
            Assert.That(restoredLegs.Comp.BackdoorCut, Is.False, "the backdoor comes back next round");
            Assert.That(entities.GetComponent<CyberBodyComponent>(next).ExpanderDoses, Is.EqualTo(1));
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The part in a body slot ("left arm", "right hand"...), or null if that limb is missing.</summary>
    private static EntityUid? PartIn(IEntityManager entities, EntityUid body, string slot)
    {
        var bodySys = entities.System<Content.Shared.Body.Systems.SharedBodySystem>();
        foreach (var (part, _) in bodySys.GetBodyChildren(body))
        {
            if (bodySys.GetParentPartAndSlotOrNull(part)?.Slot == slot)
                return part;
        }

        return null;
    }

    private static string ProtoOf(IEntityManager entities, EntityUid? uid) =>
        uid is { } u ? entities.GetComponent<MetaDataComponent>(u).EntityPrototype?.ID : null;

    // #Reclamation Project - replaced limbs save with the character; a missing limb comes back as the race's normal one.
    [Test]
    public async Task LimbsSaveAndMissingOnesComeBackNormal()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var persistence = entities.System<CyberPersistenceSystem>();
            var containers = entities.System<Robust.Shared.Containers.SharedContainerSystem>();

            // Fit a different left arm (a skeleton one stands in for any replacement arm) and a prosthetic right hand (the restore uses the same steps as surgery).
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            var fitted = new CyberPersistenceSystem.SavedBody();
            fitted.Limbs.Add(new CyberPersistenceSystem.SavedLimb { Slot = "left arm", ParentSlot = "", Proto = "LeftArmSkeleton" });
            fitted.Limbs.Add(new CyberPersistenceSystem.SavedLimb { Slot = "right hand", ParentSlot = "right arm", Proto = "MisfitsProstheticSimpleRightHand" });
            persistence.Restore(mob, fitted);

            Assert.That(ProtoOf(entities, PartIn(entities, mob, "left arm")), Is.EqualTo("LeftArmSkeleton"));
            Assert.That(PartIn(entities, mob, "left hand"), Is.Not.Null, "the new arm still has a hand");
            Assert.That(ProtoOf(entities, PartIn(entities, mob, "right hand")), Is.EqualTo("MisfitsProstheticSimpleRightHand"));
            Assert.That(ProtoOf(entities, PartIn(entities, mob, "right arm")), Is.EqualTo("RightArmHuman"), "untouched limbs stay normal");

            // Lose the right leg: a missing limb isn't saved.
            var leg = PartIn(entities, mob, "right leg")!.Value;
            Assert.That(containers.TryGetContainingContainer((leg, null, null), out var legSlot));
            containers.Remove(leg, legSlot!, force: true);
            entities.DeleteEntity(leg);
            Assert.That(PartIn(entities, mob, "right leg"), Is.Null);

            var saved = persistence.Snapshot(mob);
            var slots = saved.Limbs.Select(l => l.Slot).ToList();
            Assert.That(slots, Does.Contain("left arm"));
            Assert.That(slots, Does.Contain("right hand"));
            Assert.That(slots, Does.Not.Contain("right leg"), "missing limbs aren't kept");
            Assert.That(slots, Does.Not.Contain("right arm"), "normal limbs aren't kept");

            // Next round: the replaced limbs come back, the lost leg is a normal one again.
            var next = entities.SpawnEntity("MobHuman", map.GridCoords);
            persistence.Restore(next, saved);
            Assert.That(ProtoOf(entities, PartIn(entities, next, "left arm")), Is.EqualTo("LeftArmSkeleton"));
            Assert.That(ProtoOf(entities, PartIn(entities, next, "right hand")), Is.EqualTo("MisfitsProstheticSimpleRightHand"));
            Assert.That(ProtoOf(entities, PartIn(entities, next, "right leg")), Is.EqualTo("RightLegHuman"), "race default leg");
        });

        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - saves don't wait for round end: a Body Expander dose, being deleted, or going into a bunker.
    [Test]
    public async Task SavesOnExpanderDeleteAndBunker()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var persistence = entities.System<CyberPersistenceSystem>();
            var cyber = entities.System<CyberwareSystem>();
            var implants = entities.System<SharedSubdermalImplantSystem>();

            EntityUid Owned(string character, out Guid user)
            {
                var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
                var owner = entities.AddComponent<CyberPersistentOwnerComponent>(mob);
                owner.UserId = user = Guid.NewGuid();
                owner.Character = character;
                return mob;
            }

            // Body Expander: saved straight away.
            var a = Owned("Expander Test", out var userA);
            Assert.That(cyber.TryAddExpanderDose(a));
            Assert.That(persistence.GetSaved(userA, "Expander Test")?.ExpanderDoses, Is.EqualTo(1), "dose saved right away");

            // Deleted: saved as it was.
            var b = Owned("Delete Test", out var userB);
            implants.AddImplant(b, "RPAugCyberLungs");
            entities.DeleteEntity(b);
            Assert.That(persistence.GetSaved(userB, "Delete Test")?.Augments.Select(x => x.Proto), Is.EquivalentTo(new[] { "RPAugCyberLungs" }));

            // Bunkered: saved, and the stored body won't save over the character again later.
            var c = Owned("Bunker Test", out var userC);
            implants.AddImplant(c, "RPAugCyberHeart");
            persistence.SaveAndRelease(c);
            Assert.That(persistence.GetSaved(userC, "Bunker Test")?.Augments.Select(x => x.Proto), Is.EquivalentTo(new[] { "RPAugCyberHeart" }));
            Assert.That(entities.HasComponent<CyberPersistentOwnerComponent>(c), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ArmLaserPowerDial()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var slots = entities.System<ItemSlotsSystem>();
            var laserSystem = entities.System<CyberLaserSystem>();
            var laser = entities.SpawnEntity("RPAugItemArmLaser", map.GridCoords);
            var cell = entities.SpawnEntity("N14MicrofusionCell", map.GridCoords);
            var battery = entities.GetComponent<Content.Shared.Weapons.Ranged.Components.HitscanBatteryAmmoProviderComponent>(cell);
            var baseCost = battery.FireCost;

            Assert.That(slots.TryGetSlot(laser, CyberLaserSystem.CellSlot, out var slot), Is.True);
            Assert.That(slots.TryInsert(laser, slot!, cell, null), Is.True, "the arm laser should take a microfusion cell");

            var comp = entities.GetComponent<CyberLaserComponent>(laser);
            laserSystem.SetPower((laser, comp), CyberLaserPower.High);
            Assert.That(battery.FireCost, Is.EqualTo(baseCost * 2).Within(0.01f));
            laserSystem.SetPower((laser, comp), CyberLaserPower.Low);
            Assert.That(battery.FireCost, Is.EqualTo(baseCost * 0.5f).Within(0.01f));

            slots.TryEject(laser, slot!, null, out _);
            Assert.That(battery.FireCost, Is.EqualTo(baseCost).Within(0.01f), "taking the cell out should restore it");

            var plasma = entities.SpawnEntity("N14PlasmaCartridge", map.GridCoords);
            Assert.That(slots.TryInsert(laser, slot!, plasma, null), Is.True, "the arm laser should take a plasma cartridge");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PopOutArmItems()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var implants = entities.System<SharedSubdermalImplantSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            var arm = implants.AddImplant(mob, "RPAugToolArmAdv")!.Value;

            entities.EventBus.RaiseLocalEvent(arm, new CyberPopOutToggleEvent { Performer = mob });
            var held = hands.EnumerateHeld(mob).ToList();
            Assert.That(held.Count, Is.EqualTo(1), "the tool arm didn't pop out");
            Assert.That(entities.GetComponent<MetaDataComponent>(held[0]).EntityPrototype!.ID, Is.EqualTo("RPAugItemToolSurgeryAdv"));

            entities.EventBus.RaiseLocalEvent(arm, new CyberPopOutSwitchEvent { Performer = mob });
            held = hands.EnumerateHeld(mob).ToList();
            Assert.That(held.Count, Is.EqualTo(1));
            Assert.That(entities.GetComponent<MetaDataComponent>(held[0]).EntityPrototype!.ID, Is.EqualTo("RPAugItemToolEngineeringAdv"),
                "switching should swap to the next tool set");

            entities.EventBus.RaiseLocalEvent(arm, new CyberPopOutToggleEvent { Performer = mob });
            Assert.That(hands.EnumerateHeld(mob).Any(), Is.False, "the tool arm didn't fold back in");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>#Reclamation Project - the Director's backdoor only comes out of a LOOSE augment, by someone with
    /// Intelligence 10 who has examined it first, with a multitool. Nobody below 10 sees anything.</summary>
    [Test]
    public async Task BackdoorNeedsALooseAugmentInt10AndAnInspection()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var special = em.System<Content.Shared._Misfits.Special.SharedSpecialSystem>();
            EntityUid Person(int intelligence)
            {
                var mob = em.SpawnEntity("MobHuman", map.GridCoords);
                var stats = em.EnsureComponent<Content.Shared._Misfits.Special.Components.SpecialComponent>(mob);
                Assert.That(special.TrySetBase(mob, Content.Shared._Misfits.Special.SpecialStat.Intelligence, intelligence, stats));
                return mob;
            }

            // Only the Institute can make sense of an advanced augment at all (user, 2026-12-25).
            var outsider = Person(10);
            var dim = Person(9);
            var smart = Person(10);
            foreach (var staffer in new[] { dim, smart })
                em.System<Content.Shared.NPC.Systems.NpcFactionSystem>().AddFaction(staffer, "Institute");
            var control = em.System<CyberImplantControlSystem>();
            var examine = em.System<Content.Shared.Examine.ExamineSystemShared>();

            // Installed: no verb, no cut.
            var patient = em.SpawnEntity("MobHuman", map.GridCoords);
            var inside = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>().AddImplant(patient, "RPAugCyberHeartAdv")!.Value;
            examine.GetExamineText(inside, smart);
            Assert.That(control.StartCut(smart, inside), Is.False, "not while it's in someone");

            // Loose: Int 9 sees nothing; Int 10 spots it, but only after examining it.
            var loose = em.SpawnEntity("RPAugCyberHeartAdv", map.GridCoords);
            Assert.That(examine.GetExamineText(loose, outsider).ToMarkup(), Does.Not.Contain("transmitter"), "an outsider sees nothing");
            Assert.That(control.StartCut(outsider, loose), Is.False, "an outsider can't");
            Assert.That(examine.GetExamineText(loose, dim).ToMarkup(), Does.Not.Contain("transmitter"), "Int 9 sees nothing");
            Assert.That(control.StartCut(dim, loose), Is.False, "Int 9 can't");
            Assert.That(control.StartCut(smart, loose), Is.False, "has to inspect it first");
            Assert.That(examine.GetExamineText(loose, smart).ToMarkup(), Does.Contain("transmitter"), "Int 10 spots it");
            Assert.That(control.StartCut(smart, loose), Is.False, "still needs a multitool");

            // Normal (wasteland) augments have nothing to find.
            var normal = em.SpawnEntity("RPAugCyberHeart", map.GridCoords);
            Assert.That(examine.GetExamineText(normal, smart).ToMarkup(), Does.Not.Contain("transmitter"));

            // The cut itself: off the Director's list (and maybe broken).
            var aug = em.GetComponent<CyberAugmentComponent>(loose);
            control.FinishCut((loose, aug), smart);
            Assert.That(aug.BackdoorCut, "cut out");
            Assert.That(examine.GetExamineText(loose, smart).ToMarkup(), Does.Not.Contain("transmitter"), "nothing left to find");
        });

        await pair.CleanReturnAsync();
    }


    /// <summary>#Reclamation Project - Advanced augments are trackers on the Institute's map; Normal ones aren't.
    /// Carrying one doesn't give you the Institute map, and cutting the transmitter out stops the tracking.</summary>
    [Test]
    public async Task AdvancedAugmentsAreTrackers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var cyber = em.System<CyberwareSystem>();
            var mapSys = em.System<Content.Server._Misfits.WastelandMap.WastelandMapSystem>();
            var implants = em.System<SharedSubdermalImplantSystem>();

            var plain = em.SpawnEntity("MobHuman", map.GridCoords);
            implants.AddImplant(plain, "RPAugCyberHeart");
            Assert.That(cyber.HasInstituteTracker(plain), Is.False, "Normal augments don't track");
            Assert.That(mapSys.HasOverwatchTracker(plain), Is.False, "Overwatch can't see a normal augment");

            var tagged = em.SpawnEntity("MobHuman", map.GridCoords);
            var adv = implants.AddImplant(tagged, "RPAugCyberHeartAdv")!.Value;
            Assert.That(cyber.HasInstituteTracker(tagged), "an Advanced augment tracks");
            Assert.That(mapSys.HasOverwatchTracker(tagged), "Overwatch can watch someone with an Advanced augment");
            Assert.That(mapSys.IsInstituteTracked(tagged), Is.False, "but it doesn't make you Institute (no Institute map for them)");

            em.GetComponent<CyberAugmentComponent>(adv).BackdoorCut = true;
            Assert.That(cyber.HasInstituteTracker(tagged), Is.False, "transmitter cut out: no more tracking");
            Assert.That(mapSys.HasOverwatchTracker(tagged), Is.False, "transmitter cut out: Overwatch loses them");

            // A body that doesn't read as an Institute race (eyes, markings...) still shows if it's Institute.
            var member = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(mapSys.HasOverwatchTracker(member), Is.False, "a plain human shows on Overwatch");
            em.System<Content.Shared.NPC.Systems.NpcFactionSystem>().AddFaction(member, "Institute");
            Assert.That(mapSys.HasOverwatchTracker(member), "an Institute member with a plain body is hidden from Overwatch");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The Advanced Cyber Heart works like Undying Will: dying puts a Restart Heart button on the hotbar, nothing
    /// happens by itself, pressing it brings you back, and the button goes away. Then it's on a 10 minute cooldown.
    /// </summary>
    [Test]
    public async Task AdvancedHeartRestartIsTheDeadPlayersChoice()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        EntityUid body = default;

        void Kill(EntityUid uid)
        {
            // Several types: some (like Poison) stop at 100 on their own.
            var protos = server.ResolveDependency<IPrototypeManager>();
            var damage = new Content.Shared.Damage.DamageSpecifier();
            foreach (var type in new[] { "Poison", "Asphyxiation", "Cold", "Heat" })
                damage += new Content.Shared.Damage.DamageSpecifier(protos.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>(type), 100);
            em.System<Content.Shared.Damage.DamageableSystem>().TryChangeDamage(uid, damage, true);
        }

        await server.WaitAssertion(() =>
        {
            body = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<SharedSubdermalImplantSystem>().AddImplant(body, "RPAugCyberHeartAdv");
            Kill(body);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var mobState = em.System<Content.Shared.Mobs.Systems.MobStateSystem>();
            Assert.That(mobState.IsDead(body), "the heart brought them back by itself: it should wait for the player's choice");
            Assert.That(em.TryGetComponent<CyberHeartRestartChoiceComponent>(body, out var choice) && choice.Action != null,
                "no Restart Heart button after dying");
            Assert.That(em.System<CyberFeaturesSystem>().TryRestartHeart(body), "pressing Restart Heart didn't work");
            Assert.That(mobState.IsDead(body), Is.False, "still dead after the restart");
            // Undying Will's revive leaves 75% of the crit point; the heart's burst takes 15 more off.
            em.System<Content.Shared.Mobs.Systems.MobThresholdSystem>().TryGetThresholdForState(body, Content.Shared.Mobs.MobState.Critical, out var crit);
            var left = em.GetComponent<Content.Shared.Damage.DamageableComponent>(body).TotalDamage.Float();
            Assert.That(left, Is.LessThanOrEqualTo(crit!.Value.Float() * 0.75f - 14.9f), "the restart didn't give the extra burst of healing");
            Assert.That(mobState.IsCritical(body), Is.False, "still in crit after the restart");
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<CyberHeartRestartChoiceComponent>(body), Is.False, "the button stayed after coming back");
            Kill(body);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var mobState = em.System<Content.Shared.Mobs.Systems.MobStateSystem>();
            Assert.That(mobState.IsDead(body));
            Assert.That(em.HasComponent<CyberHeartRestartChoiceComponent>(body), "no button on the second death");
            Assert.That(em.System<CyberFeaturesSystem>().TryRestartHeart(body), Is.False, "restarted again during the cooldown");
            Assert.That(mobState.IsDead(body), "came back during the cooldown");
        });

        await pair.CleanReturnAsync();
    }

}
