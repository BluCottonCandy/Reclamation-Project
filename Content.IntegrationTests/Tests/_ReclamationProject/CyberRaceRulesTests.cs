using System.Linq;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server.Humanoid;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - augment points by race: Augmented Human, Gen 3 synth and Courser start with 12,
/// everyone else 6. Robots, super mutants and nightkin can't take augments.</summary>
[TestFixture]
public sealed class CyberRaceRulesTests
{
    [TestCase("Human", true, 6)]
    [TestCase("Ghoul", true, 6)]
    [TestCase("AugmentedHuman", true, 12)]
    [TestCase("Gen3Synth", true, 12)]
    [TestCase("Courser", true, 12)]
    [TestCase("EscapedSynth", true, 8)]
    [TestCase("InstituteHuman", true, 12)]
    [TestCase("SuperMutant", false, 6)]
    [TestCase("Nightkin", false, 6)]
    [TestCase("RobotProtectron", false, 6)]
    [TestCase("RobotMrHandy", false, 6)]
    public async Task PointsByRace(string species, bool allowed, int points)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var cyber = em.System<CyberwareSystem>();

        await server.WaitAssertion(() =>
        {
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<HumanoidAppearanceSystem>().SetSpecies(mob, species);
            Assert.That(cyber.CanHaveAugments(mob), Is.EqualTo(allowed), "can have augments");
            if (allowed)
                Assert.That(cyber.StartingCapacity(mob), Is.EqualTo(points), "starting points");
            Assert.That(cyber.TryAddExpanderDose(mob), Is.EqualTo(allowed), "body expander");
        });

        await pair.CleanReturnAsync();
    }
}


/// <summary>#Reclamation Project - augments come out by surgery only: a plain implanter can't draw them,
/// the surgery step takes one out per step and hands back the loaded implanter.</summary>
[TestFixture]
public sealed class CyberSurgeryRemovalTests
{
    [Test]
    public async Task SurgeryTakesAugmentsOut()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<Robust.Shared.Prototypes.IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var implants = em.System<Content.Shared.Implants.SharedSubdermalImplantSystem>();
            implants.AddImplant(mob, "RPAugCyberHeart");
            implants.AddImplant(mob, "RPAugSpeedLegsAdv");
            var cyber = em.System<CyberwareSystem>();
            Assert.That(cyber.GetAugments(mob).Count(), Is.EqualTo(2));

            foreach (var (aug, _) in cyber.GetAugments(mob))
                Assert.That(em.GetComponent<Content.Shared.Implants.Components.SubdermalImplantComponent>(aug).Permanent, "implanter can't draw it");

            var shared = em.System<Content.Shared._ReclamationProject.Cyberware.SharedCyberSurgerySystem>();
            var surgery = em.System<CyberSurgerySystem>();
            Assert.That(shared.HasAugments(mob));
            var first = surgery.RemoveOne(mob, null);
            Assert.That(first, Is.Not.Null, "the augment is handed back");
            Assert.That(em.HasComponent<Content.Shared._ReclamationProject.Cyberware.CyberAugmentComponent>(first!.Value), "it's the loose augment");
            Assert.That(em.GetComponent<Content.Shared.Implants.Components.SubdermalImplantComponent>(first.Value).Permanent, "still permanent for its next install");
            Assert.That(cyber.GetAugments(mob).Count(), Is.EqualTo(1));
            surgery.RemoveOne(mob, null);
            Assert.That(shared.HasAugments(mob), Is.False, "all out");
            Assert.That(protos.HasIndex<Robust.Shared.Prototypes.EntityPrototype>("RPSurgeryRemoveAugments"));
        });

        await pair.CleanReturnAsync();
    }
}

/// <summary>#Reclamation Project - saved augments can be removed from a character (character editor).</summary>
[TestFixture]
public sealed class CyberSavedAugmentsTests
{
    [Test]
    public async Task RemoveSavedAugment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();

        await server.WaitAssertion(() =>
        {
            var persist = em.System<CyberPersistenceSystem>();
            var user = System.Guid.NewGuid();
            Assert.That(persist.RemoveSaved(user, "Nobody", 0), Is.False, "nothing saved");
        });

        await pair.CleanReturnAsync();
    }
}
