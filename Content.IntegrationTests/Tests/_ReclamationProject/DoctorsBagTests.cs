using System.Collections.Generic;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._Misfits.SpecialStats;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Clothing.Loadouts.Prototypes;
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

    [TestCase(true)]
    [TestCase(false)]
    public async Task OneBagTreatsEveryAttachedLimbAfterFifteenSeconds(bool self)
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
                var expected = isLimb ? FixedPoint2.Max(0, injury - FixedPoint2.New(capacity * 0.1f)) : injury;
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
            Assert.That(timer.Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(15)));
        });
        await pair.RunSeconds(14);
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
        await pair.RunSeconds(16);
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
            foreach (var shelf in new[] { "MisfitsShelfMedicalBasicLoot", "MisfitsShelfMedicalTraumaLoot" })
            {
                var fill = (StorageFillComponent) prototypes.Index<EntityPrototype>(shelf).Components["StorageFill"].Component;
                Assert.That(fill.Contents.Single(entry => entry.PrototypeId?.Id == BagId).SpawnProbability, Is.Positive);
            }
        });
        await pair.CleanReturnAsync();
    }
}
