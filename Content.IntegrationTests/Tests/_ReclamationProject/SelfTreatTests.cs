using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.Medical.BioMonitor;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Rejuvenate;
using Content.Shared.Stacks;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - bio-monitor self-treatment: wrap, set bone, pull out, pack internal bleeding.
[TestFixture]
public sealed class SelfTreatTests
{
    [Test]
    public async Task WrapStopsBleedingAndUsesOne()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var person = em.SpawnTraumaPatient(map.GridCoords);
            var blood = em.System<BloodstreamSystem>();
            blood.TryModifyBleedAmount(person, 5f);
            var gauze = em.SpawnEntity("Gauze", map.GridCoords);
            em.System<SharedStackSystem>().SetCount(gauze, 5);
            var before = em.GetComponent<StackComponent>(gauze).Count;

            em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.Wrap, TargetBodyPart.LeftArm, gauze, 0);

            Assert.That(em.GetComponent<BloodstreamComponent>(person).BleedAmount, Is.EqualTo(0f), "a clean wrap stopped the bleeding");
            Assert.That(em.GetComponent<StackComponent>(gauze).Count, Is.EqualTo(before - 1), "one gauze used");
            Assert.That(BioMonitorSystem.WrapQuality(0), Is.GreaterThan(BioMonitorSystem.WrapQuality(2)), "loose strips do less");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SetBoneSplintsTheFracture()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var person = em.SpawnTraumaPatient(map.GridCoords);
            var body = em.System<SharedBodySystem>();
            var arm = body.GetBodyChildrenOfType(person, BodyPartType.Arm, symmetry: BodyPartSymmetry.Left).First().Id;
            em.System<TraumaSystem>().Fracture(arm);
            Assert.That(em.HasComponent<FractureComponent>(arm), "arm broken first");

            var splint = em.SpawnEntity("ReclamationMedicalSplint", map.GridCoords);
            em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.SetBone, TargetBodyPart.LeftArm, splint, 0);

            Assert.That(em.HasComponent<FractureComponent>(arm), Is.False, "bone set and splinted");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FastPullBleedsMore()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            Assert.That(BioMonitorSystem.PullBleed(0f), Is.EqualTo(0f), "slow = clean");
            Assert.That(BioMonitorSystem.PullBleed(0.5f), Is.EqualTo(BioMonitorSystem.PullNormalBleed), "a bit fast = bleeding");
            Assert.That(BioMonitorSystem.PullBleed(1f), Is.EqualTo(BioMonitorSystem.PullHeavyBleed), "ripped = heavy");

            var slow = em.SpawnTraumaPatient(map.GridCoords);
            var shard = em.SpawnEntity(BioMonitorSystem.ShrapnelProto, map.GridCoords);
            Assert.That(bio.EmbedFragment(shard, slow, TargetBodyPart.Torso));
            bio.FinishTreat(slow, SelfTreatKind.Pull, TargetBodyPart.Torso, shard, 0, 0f);
            Assert.That(bio.HasStuckFragments(slow), Is.False, "slow pull: it's out");
            Assert.That(em.GetComponent<BloodstreamComponent>(slow).BleedAmount, Is.EqualTo(0f), "slow pull: no bleeding");

            var fast = em.SpawnTraumaPatient(map.GridCoords);
            var shard2 = em.SpawnEntity(BioMonitorSystem.ShrapnelProto, map.GridCoords);
            Assert.That(bio.EmbedFragment(shard2, fast, TargetBodyPart.Torso));
            bio.FinishTreat(fast, SelfTreatKind.Pull, TargetBodyPart.Torso, shard2, 0, 1f);
            Assert.That(bio.HasStuckFragments(fast), Is.False, "ripped: it's out");
            Assert.That(em.GetComponent<BloodstreamComponent>(fast).BleedAmount, Is.GreaterThanOrEqualTo(BioMonitorSystem.PullHeavyBleed), "ripped: heavy bleeding");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PackingStopsInternalBleedingAndCapsHealing()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var person = em.SpawnTraumaPatient(map.GridCoords);
            var trauma = em.System<TraumaSystem>();
            var bodySys = em.System<SharedBodySystem>();
            var torso = bodySys.GetBodyChildrenOfType(person, BodyPartType.Torso).First();

            trauma.AddInternalBleeding(person, 2f);
            Assert.That(trauma.HasInternalBleeding(person), "bleeding inside first");

            // Hurt the torso badly (60 Blunt).
            em.System<DamageableSystem>().TryChangeDamage(torso.Id, new DamageSpecifier { DamageDict = { ["Blunt"] = 60 } }, true, canSever: false);

            var gauze = em.SpawnEntity("Gauze", map.GridCoords);
            em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.Pack, TargetBodyPart.Torso, gauze, 0);
            Assert.That(trauma.HasInternalBleeding(person), Is.False, "packing stopped it");
            Assert.That(em.HasComponent<PackedWoundComponent>(person), "torso is packed");

            // Try to heal the torso completely: it stops at 70%.
            trauma.HealPart(torso.Id, new DamageSpecifier { DamageDict = { ["Blunt"] = -200 } });
            var max = torso.Component.IntegrityThresholds.GetValueOrDefault(TargetIntegrity.CriticallyWounded, 100f);
            var left = em.GetComponent<DamageableComponent>(torso.Id).TotalDamage.Float();
            Assert.That(left, Is.EqualTo(max * 0.3f).Within(0.5f), "torso only heals to 70%");

            // Admin rejuvenate clears everything.
            em.EventBus.RaiseLocalEvent(person, new RejuvenateEvent());
            Assert.That(em.HasComponent<PackedWoundComponent>(person), Is.False, "rejuvenate removes the packing limit");
        });

        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - bug report: "Repair damaged tissue" on the chest left the packed gauze in.
    [Test]
    public async Task ChestTissueSurgeryTakesThePackingOut()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var person = em.SpawnTraumaPatient(map.GridCoords);
            var trauma = em.System<TraumaSystem>();
            var torso = em.System<SharedBodySystem>().GetBodyChildrenOfType(person, BodyPartType.Torso).First();

            trauma.AddInternalBleeding(person, 2f);
            em.System<DamageableSystem>().TryChangeDamage(torso.Id, new DamageSpecifier { DamageDict = { ["Blunt"] = 60 } }, true, canSever: false);
            var gauze = em.SpawnEntity("Gauze", map.GridCoords);
            em.System<BioMonitorSystem>().FinishTreat(person, SelfTreatKind.Pack, TargetBodyPart.Torso, gauze, 0);
            Assert.That(em.HasComponent<PackedWoundComponent>(person), "torso is packed");

            trauma.Repair(person, torso.Id, TraumaKind.LimbDamage, surgical: true);
            Assert.That(em.HasComponent<PackedWoundComponent>(person), Is.False, "the tissue surgery takes the packing out");
            Assert.That(em.GetComponent<DamageableComponent>(torso.Id).TotalDamage.Float(), Is.EqualTo(0f).Within(0.01f), "chest back to 100%");
        });

        await pair.CleanReturnAsync();
    }

    // #Reclamation Project - only the Institute can tell a synth apart on a scan.
    [Test]
    public async Task SynthsScanAsHumanToOutsiders()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var synth = em.SpawnEntity("MobGen3Synth", map.GridCoords);
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);

            Assert.That(bio.BuildState(outsider, synth, BioMonitorSource.Scanner).SyntheticPatient, Is.False,
                "a wastelander's scanner shows a normal human");
            Assert.That(bio.BuildState(synth, synth, BioMonitorSource.PipBoy).SyntheticPatient, Is.True,
                "the synth (Institute) still sees its own synthetic tissue");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScannerInABagCountsAndPainkillersWork()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var bio = em.System<BioMonitorSystem>();
            var person = em.SpawnTraumaPatient(map.GridCoords);
            Assert.That(bio.CanSelfTreat(person), Is.False, "nothing on them: can't self-treat");

            var bag = em.SpawnEntity("ClothingBackpack", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(person, bag, "back", true, true));
            var scanner = em.SpawnEntity("HandheldHealthAnalyzer", map.GridCoords);
            Assert.That(em.System<SharedStorageSystem>().Insert(bag, scanner, out _, playSound: false));
            Assert.That(bio.CanSelfTreat(person), "scanner inside the backpack counts");

            Assert.That(bio.OnPainkiller(person), Is.False, "no painkiller yet");
            Assert.That(em.System<BloodstreamSystem>().TryAddToChemicals(person, new Solution("MisfitsHerbalAnodyne", 5)));
            Assert.That(bio.OnPainkiller(person), "painkiller in the blood");
        });

        await pair.CleanReturnAsync();
    }
}
