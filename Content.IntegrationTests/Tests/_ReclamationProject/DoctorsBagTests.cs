using System.Collections.Generic;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server._ReclamationProject.Supplies;
using Content.Server.Spawners.Components;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._Misfits.SpecialStats;
using Content.Shared._NC.Trade;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Customization.Systems;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Roles;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class DoctorsBagTests
{
    private const string BagId = "ReclamationDoctorsBag";

    [Test]
    public async Task AllFactionSupplyVendorsSellOneBagForTenPoints()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var vendors = pair.Server.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.Components.ContainsKey("FactionSupplyVendor")).ToArray();
            Assert.That(vendors, Is.Not.Empty);
            foreach (var prototype in vendors)
            {
                var vendor = em.SpawnEntity(prototype.ID, map.GridCoords);
                var store = em.GetComponent<NcStoreComponent>(vendor);
                var listing = store.Listings.Single(l => l.Mode == StoreMode.Buy && l.ProductEntity == BagId);
                Assert.That(listing.Cost[store.CurrencyWhitelist.Single()], Is.EqualTo(10), prototype.ID);
                var access = em.GetComponent<FactionSupplyVendorComponent>(vendor);
                Assert.That(access.EquipmentRanks.ContainsKey(BagId), Is.False, prototype.ID);
                Assert.That(access.RestrictedStock.Any(rule => rule.Products.Contains(BagId)), Is.False, prototype.ID);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OneBagTreatsEveryAttachedLimbAfterEightSeconds(bool self)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid bag = default;
        var wounds = new List<(DamageableComponent Damage, FixedPoint2 Before, FixedPoint2 After)>();
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var medic = self ? patient : em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SpecialComponent>(medic);
            em.System<SharedSpecialSystem>().TrySetBase(medic, SpecialStat.Intelligence, 10);
            em.System<SharedSpecialSystem>().TrySetBase(medic, SpecialStat.Agility, 10);
            var trauma = em.GetComponent<TraumaBodyComponent>(patient);
            trauma.TickAccumulator = -60; // Measure the bag separately from per-second recovery.
            trauma.SuppressInjuryRolls = true;
            foreach (var (part, bodyPart) in em.System<SharedBodySystem>().GetBodyChildren(patient))
            {
                var isLimb = bodyPart.PartType is BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot;
                var capacity = bodyPart.IntegrityThresholds[TargetIntegrity.CriticallyWounded];
                var severity = bodyPart.Symmetry == BodyPartSymmetry.Left ? 0.04f : 0.3f;
                var injury = FixedPoint2.New(capacity * severity);
                var blunt = injury / 3;
                em.System<DamageableSystem>().TryChangeDamage(part, new DamageSpecifier
                {
                    DamageDict = new() { ["Blunt"] = blunt, ["Heat"] = injury - blunt },
                }, true, canSever: false);
                var damage = em.GetComponent<DamageableComponent>(part);
                Assert.That(damage.TotalDamage, Is.EqualTo(injury));
                var expected = isLimb ? FixedPoint2.Max(0, injury - FixedPoint2.New(capacity * 0.25f)) : injury;
                wounds.Add((damage, injury, expected));
            }
            Assert.That(wounds.Count(w => w.After < w.Before), Is.EqualTo(8));
            bag = em.SpawnEntity(BagId, map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, bag), Is.True);
            if (self)
                em.EventBus.RaiseLocalEvent(bag, new UseInHandEvent(medic));
            else
                em.EventBus.RaiseLocalEvent(bag, new AfterInteractEvent(medic, bag, patient, map.GridCoords, true));
            var timer = em.GetComponent<DoAfterComponent>(medic).DoAfters.Values.Single(d => d.Args.Used == bag);
            Assert.That(timer.Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(8)));
        });
        await pair.RunSeconds(7);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(bag), Is.True);
            foreach (var wound in wounds)
                Assert.That(wound.Damage.TotalDamage, Is.EqualTo(wound.Before));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(bag), Is.False);
            foreach (var wound in wounds)
                Assert.That(wound.Damage.TotalDamage, Is.EqualTo(wound.After));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task BagRestoresFailedLimbAndScannerReading(bool healedToScarredMaximum, bool exhaustCapacity)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid bag = default, leg = default, patient = default;
        var before = 0f;
        var oldMaximum = 0f;
        await pair.Server.WaitAssertion(() =>
        {
            patient = em.SpawnTraumaPatient(map.GridCoords);
            var medical = em.GetComponent<TraumaBodyComponent>(patient);
            medical.TickAccumulator = -60;
            medical.SuppressInjuryRolls = true;
            var body = em.System<SharedBodySystem>();
            leg = body.GetBodyChildren(patient).Single(p => body.GetTargetBodyPart(p.Component) == TargetBodyPart.LeftLeg).Id;
            var health = em.GetComponent<TraumaLimbComponent>(leg);
            var damage = em.System<DamageableSystem>();
            void FailLeg() => damage.TryChangeDamage(leg, new DamageSpecifier
            {
                DamageDict = new() { ["Blunt"] = FixedPoint2.New(health.OriginalFailureThreshold * 1.5f) },
            }, true, canSever: false);
            FailLeg();
            // Failure initially caps the limb at 15. Each subsequent failure costs at least 10.
            for (var i = 0; exhaustCapacity && health.MaximumHealth > 0f && i < 2; i++)
            {
                damage.SetAllDamage(leg, em.GetComponent<DamageableComponent>(leg), 0);
                FailLeg();
            }
            if (exhaustCapacity)
                Assert.That(health.MaximumHealth, Is.Zero);
            oldMaximum = health.MaximumHealth;
            Assert.That(oldMaximum, Is.LessThan(25f), "The hit must cause an actual limb failure.");
            if (healedToScarredMaximum)
                damage.SetAllDamage(leg, em.GetComponent<DamageableComponent>(leg), 0);
            before = em.System<TraumaSystem>().GetLimbHealth(leg, health);
            Assert.That(before, Is.EqualTo(healedToScarredMaximum ? oldMaximum : 0f));
            bag = em.SpawnEntity(BagId, map.GridCoords);
            var medic = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(medic, bag), Is.True);
            var use = new AfterInteractEvent(medic, bag, patient, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(bag, use);
            Assert.That(use.Handled, Is.True);
        });
        await pair.RunSeconds(9);
        await pair.Server.WaitAssertion(() =>
        {
            var health = em.GetComponent<TraumaLimbComponent>(leg);
            Assert.That(em.EntityExists(bag), Is.False);
            Assert.That(health.MaximumHealth, Is.EqualTo(oldMaximum + 25f));
            var critical = em.GetComponent<BodyPartComponent>(leg).IntegrityThresholds[TargetIntegrity.CriticallyWounded];
            Assert.That(critical, Is.EqualTo(health.OriginalFailureThreshold * health.MaximumHealth / 100f).Within(0.001f));
            Assert.That(em.System<TraumaSystem>().GetLimbHealth(leg, health), Is.EqualTo(before + 25f).Within(0.02f));
            var scan = em.System<BioMonitorSystem>().BuildState(patient, patient, BioMonitorSource.Scanner);
            Assert.That(scan.Parts.Single(p => p.Part == (ushort) TargetBodyPart.LeftLeg).Health,
                Is.EqualTo(before + 25f).Within(0.02f));

            var trauma = em.System<TraumaSystem>();
            for (var i = 0; i < 4; i++)
                trauma.HealInjuredLimbs(patient, 0.25f);
            Assert.That(health.MaximumHealth, Is.EqualTo(100f));
            Assert.That(trauma.GetLimbHealth(leg, health), Is.EqualTo(100f));
            Assert.That(trauma.HasInjuredLimbs(patient, 0.25f), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task KeepsBagWhenTreatmentIsInterruptedOrAnotherMedicFinishes(bool dropBag)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid bag = default;
        await pair.Server.WaitAssertion(() =>
        {
            var patient = em.SpawnTraumaPatient(map.GridCoords);
            var trauma = em.GetComponent<TraumaBodyComponent>(patient);
            trauma.TickAccumulator = -60;
            trauma.SuppressInjuryRolls = true;
            bag = em.SpawnEntity(BagId, map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(patient, bag), Is.True);
            var use = new UseInHandEvent(patient);
            em.EventBus.RaiseLocalEvent(bag, use);
            Assert.That(use.Handled, Is.False, "A healthy patient needs no treatment.");
            var arm = em.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Arm).First().Id;
            var damage = em.System<DamageableSystem>();
            damage.TryChangeDamage(arm, new DamageSpecifier { DamageDict = new() { ["Blunt"] = 5 } }, true);
            use = new UseInHandEvent(patient);
            em.EventBus.RaiseLocalEvent(bag, use);
            Assert.That(use.Handled, Is.True);
            if (dropBag)
                Assert.That(hands.TryDrop(patient, bag), Is.True);
            else
                damage.SetAllDamage(arm, em.GetComponent<DamageableComponent>(arm), 0);
        });
        await pair.RunSeconds(9);
        await pair.Server.WaitAssertion(() => Assert.That(em.EntityExists(bag), Is.True));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BagFitsFourCellsAndIsAvailableInLoadoutAndMedicalLoot()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var bag = em.SpawnEntity(BagId, map.GridCoords);
            var shape = em.GetComponent<ItemComponent>(bag).Shape!.Single();
            Assert.That((shape.Width + 1, shape.Height + 1), Is.EqualTo((2, 2)));
            var loadout = prototypes.Index<LoadoutPrototype>("ReclamationLoadoutDoctorsBag");
            Assert.That(loadout.Category.Id, Is.EqualTo("Uncategorized"));
            Assert.That(em.System<CharacterRequirementsSystem>().IsLoadoutAllowedForJob(
                prototypes.Index<JobPrototype>("Wastelander"), loadout), Is.True);
            Assert.That(loadout.Cost, Is.EqualTo(5));
            Assert.That(loadout.Items.Single().Id, Is.EqualTo(BagId));
            foreach (var (shelf, chance) in new[] {
                ("MisfitsShelfMedicalBasicLoot", 0.50f),
                ("MisfitsShelfMedicalSurgeryLoot", 0.50f),
                ("MisfitsShelfMedicalTraumaLoot", 0.65f),
                ("N14LootClosetWallMedicabinet", 0.35f),
            })
            {
                var fill = (StorageFillComponent) prototypes.Index<EntityPrototype>(shelf).Components["StorageFill"].Component;
                Assert.That(fill.Contents.Single(entry => entry.PrototypeId?.Id == BagId).SpawnProbability, Is.EqualTo(chance), shelf);
            }
            foreach (var container in new[] { "N14ClosetWallMedicabinetRefilling", "N14CrateMedicalRefilling" })
            {
                var fill = (TimedStorageFillComponent) prototypes.Index<EntityPrototype>(container).Components["TimedStorageFill"].Component;
                Assert.That(fill.Contents.Single(entry => entry.PrototypeId?.Id == BagId).SpawnProbability, Is.EqualTo(0.35f), container);
            }
        });
        await pair.CleanReturnAsync();
    }
}

public sealed class DoctorsBagCraftingTest : InteractionTest
{
    private const string BagId = "ReclamationDoctorsBag";
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task CraftWithFullStimpakAtIntelligenceTen()
    {
        var coords = SEntMan.GetCoordinates(PlayerCoords);
        var tape = await SpawnEntity("N14JunkDuctTape", coords);
        var wood = await SpawnEntity(("WoodPlank", 3), coords);
        var empty = await SpawnEntity("N14Stimpak", coords);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ProtoMan.Index<ConstructionPrototype>(BagId).Hide, Is.False);
            SEntMan.EnsureComponent<SpecialComponent>(SPlayer).BaseIntelligence = 10;
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(empty, "pen", out var solution), Is.True);
            solutions.RemoveAllSolution(solution!.Value);
        });
        await CraftItem(BagId, shouldSucceed: false);
        var full = await SpawnEntity("N14Stimpak", coords);
        await Server.WaitPost(() => SEntMan.GetComponent<SpecialComponent>(SPlayer).BaseIntelligence = 9);
        await CraftItem(BagId, shouldSucceed: false);
        await FindEntity(BagId, shouldSucceed: false);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(full) && SEntMan.EntityExists(tape), Is.True);
            Assert.That(Stack.GetCount(wood), Is.EqualTo(3));
            SEntMan.GetComponent<SpecialComponent>(SPlayer).BaseIntelligence = 10;
        });
        await CraftItem(BagId);
        await FindEntity(BagId);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(tape), Is.False);
            Assert.That(SEntMan.EntityExists(full), Is.False);
            Assert.That(SEntMan.EntityExists(empty), Is.True);
            Assert.That(Stack.GetCount(wood), Is.EqualTo(1));
        });
    }
}
