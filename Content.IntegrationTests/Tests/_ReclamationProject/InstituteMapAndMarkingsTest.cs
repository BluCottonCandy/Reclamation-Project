using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Server._Misfits.WastelandMap;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Institute races (Augmented Human, Gen 3 Synth, Courser) can pick every marking a
/// Human can (scars, tattoos, ...), and every Institute person gets the Institute map feed whatever ID is in the PDA.
/// </summary>
[TestFixture]
public sealed class InstituteMapAndMarkingsTest
{
    private static readonly string[] InstituteRaces = { "AugmentedHuman", "Gen3Synth", "Courser", "Director" };

    [Test]
    public async Task InstituteRacesGetEveryHumanMarking()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var humanMarkings = prototypes.EnumeratePrototypes<MarkingPrototype>()
                .Where(m => m.SpeciesRestrictions != null && m.SpeciesRestrictions.Contains("Human"))
                .ToList();

            Assert.That(humanMarkings, Is.Not.Empty);
            Assert.That(humanMarkings.Any(m => m.ID == "ScarEyeRight"), "scars aren't Human markings any more?");

            foreach (var marking in humanMarkings)
            {
                foreach (var race in InstituteRaces)
                {
                    Assert.That(marking.SpeciesRestrictions!, Does.Contain(race),
                        $"{race} can't pick the Human marking {marking.ID}");
                }
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AugmentedHumanHasItsOwnWhitelistAndShowsAsHuman()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var prototypes = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var species = prototypes.Index<SpeciesPrototype>("AugmentedHuman");
            Assert.That(species.WhitelistRequired, Is.True);
            Assert.That(species.JobWhitelistUnlock?.Id, Is.EqualTo("AugmentedHuman"), "isn't on its own whitelist");
            var job = prototypes.Index<Content.Shared.Roles.JobPrototype>("AugmentedHuman");
            Assert.That(job.Whitelisted, Is.True, "the whitelist job isn't whitelisted");
            Assert.That(job.SetPreference, Is.False, "the whitelist job can be picked as a job");

            Assert.That(entities.System<SharedHumanoidAppearanceSystem>().GetDisplaySpecies("AugmentedHuman"), Is.EqualTo("Human"));

            var augmented = entities.SpawnEntity("MobAugmentedHuman", map.GridCoords);
            var looker = entities.SpawnEntity("MobHuman", map.GridCoords);
            var text = entities.System<ExamineSystemShared>().GetExamineText(augmented, looker).ToString().ToLowerInvariant();
            Assert.That(text, Does.Contain("human"), $"examine doesn't say human: {text}");
            Assert.That(text, Does.Not.Contain("augmented"), $"examine gives it away: {text}");
            Assert.That(text, Does.Not.Contain("courser"), $"examine gives it away: {text}");

            // #Reclamation Project - the Director's own race (user, 2026-12-21): Augmented Human buffs, 250 / 375,
            // unlocked by the Director job whitelist, shows as human, always Institute.
            var director = prototypes.Index<SpeciesPrototype>("Director");
            Assert.That(director.WhitelistRequired, Is.True);
            Assert.That(director.JobWhitelistUnlock?.Id, Is.EqualTo("InstituteDirector"), "not unlocked by the Director whitelist");
            Assert.That(entities.System<SharedHumanoidAppearanceSystem>().GetDisplaySpecies("Director"), Is.EqualTo("Human"));
            var body = entities.SpawnEntity("MobInstituteDirector", map.GridCoords);
            Assert.That(entities.GetComponent<HumanoidAppearanceComponent>(body).Species.Id, Is.EqualTo("Director"));
            var thresholds = entities.System<Content.Shared.Mobs.Systems.MobThresholdSystem>();
            Assert.That(thresholds.TryGetThresholdForState(body, Content.Shared.Mobs.MobState.Critical, out var crit) ? crit?.Int() : null, Is.EqualTo(250));
            Assert.That(thresholds.TryGetThresholdForState(body, Content.Shared.Mobs.MobState.Dead, out var dead) ? dead?.Int() : null, Is.EqualTo(375));
            foreach (var comp in new[] { typeof(Content.Shared._ReclamationProject.Institute.Augment.AugmentedHumanComponent) })
                Assert.That(entities.HasComponent(body, comp), $"the Director race is missing {comp.Name}");
            Assert.That(entities.System<WastelandMapSystem>().IsInstituteTracked(body), "the Director race isn't Institute");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InstitutePeopleGetTheInstituteMapWithAnyId()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var cartridgeSystem = entities.System<WastelandMapCartridgeSystem>();
            var getFeed = typeof(WastelandMapCartridgeSystem).GetMethod("GetLoaderFeed",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(getFeed, Is.Not.Null, "GetLoaderFeed was renamed");

            var inventory = entities.System<InventorySystem>();

            WastelandMapTacticalFeedKind FeedFor(string mob)
            {
                var body = entities.SpawnEntity(mob, map.GridCoords);
                // A plain PDA with no Institute ID card in it.
                var pda = entities.SpawnEntity("PassengerPDA", map.GridCoords);
                Assert.That(inventory.TryEquip(body, pda, "id", silent: true, force: true), $"couldn't give {mob} a PDA");
                return (WastelandMapTacticalFeedKind) getFeed!.Invoke(cartridgeSystem,
                    new object[] { pda, new WastelandMapComponent() })!;
            }

            Assert.That(FeedFor("MobGen3Synth"), Is.EqualTo(WastelandMapTacticalFeedKind.Institute),
                "a Gen 3 Synth with a normal PDA doesn't see the Institute map");
            Assert.That(FeedFor("MobCourser"), Is.EqualTo(WastelandMapTacticalFeedKind.Institute),
                "a Courser with a normal PDA doesn't see the Institute map");
            Assert.That(FeedFor("MobHuman"), Is.Not.EqualTo(WastelandMapTacticalFeedKind.Institute),
                "a normal human sees the Institute map");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Gen 3 Synths, Coursers and Augmented Humans have a tracker built into the body: they're always on the
    /// Institute map, in any job with any ID, and they stay on it after death (marked dead).
    /// </summary>
    [Test]
    public async Task InstituteRacesHaveABuiltInTracker()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var mapSystem = entities.System<WastelandMapSystem>();
            var mobState = entities.System<Content.Shared.Mobs.Systems.MobStateSystem>();
            var append = typeof(WastelandMapSystem).GetMethod("AppendInstituteBlips",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(append, Is.Not.Null, "AppendInstituteBlips was renamed");

            var bodies = new List<EntityUid>();
            foreach (var mob in new[] { "MobGen3Synth", "MobCourser", "MobAugmentedHuman" })
            {
                var body = entities.SpawnEntity(mob, map.GridCoords);
                Assert.That(mapSystem.HasBuiltInTracker(body), $"{mob} has no built-in tracker");
                bodies.Add(body);
            }
            Assert.That(mapSystem.HasBuiltInTracker(entities.SpawnEntity("MobHuman", map.GridCoords)), Is.False,
                "a normal human has a built-in tracker");

            foreach (var body in bodies)
                mobState.ChangeMobState(body, Content.Shared.Mobs.MobState.Dead);

            var blips = new List<WastelandMapTrackedBlip>();
            var mapId = entities.GetComponent<TransformComponent>(map.Grid).MapID;
            append!.Invoke(mapSystem, new object[] { blips, mapId, new Robust.Shared.Maths.Box2(-1000, -1000, 1000, 1000) });
            foreach (var body in bodies)
            {
                var name = entities.GetComponent<MetaDataComponent>(body).EntityName;
                Assert.That(blips.Any(b => b.Label.StartsWith(name) && b.Label.EndsWith("(dead)")),
                    $"dead {name} isn't on the Institute map");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// #Reclamation Project - every Advanced augment is a tracker, whoever wears it: a plain human with one, in no
    /// Institute job, shows on the Institute map.
    /// </summary>
    [Test]
    public async Task EveryAdvancedAugmentIsATracker()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            var cyber = entities.System<Content.Server._ReclamationProject.Cyberware.CyberwareSystem>();
            var implants = entities.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            var advanced = protos.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.TryGetComponent<Content.Shared._ReclamationProject.Cyberware.CyberAugmentComponent>(out var a, factory)
                            && a.Tier == Content.Shared._ReclamationProject.Cyberware.CyberTier.Advanced)
                .Select(p => p.ID)
                .ToList();
            Assert.That(advanced, Is.Not.Empty);

            foreach (var id in advanced)
            {
                var body = entities.SpawnEntity("MobHuman", map.GridCoords);
                implants.AddImplant(body, id);
                Assert.That(cyber.HasInstituteTracker(body), $"{id} doesn't track the person wearing it");
                entities.DeleteEntity(body);
            }

            var plain = entities.SpawnEntity("MobHuman", map.GridCoords);
            entities.System<MetaDataSystem>().SetEntityName(plain, "Plain Pete");
            implants.AddImplant(plain, advanced[0]);
            var blips = new List<WastelandMapTrackedBlip>();
            var mapId = entities.GetComponent<TransformComponent>(map.Grid).MapID;
            typeof(WastelandMapSystem).GetMethod("AppendInstituteBlips", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(entities.System<WastelandMapSystem>(), new object[] { blips, mapId, new Robust.Shared.Maths.Box2(-1000, -1000, 1000, 1000) });
            Assert.That(blips.Any(b => b.Label.StartsWith("Plain Pete")),
                "a non-Institute human with an Advanced augment isn't on the Institute map");
        });

        await pair.CleanReturnAsync();
    }
}
