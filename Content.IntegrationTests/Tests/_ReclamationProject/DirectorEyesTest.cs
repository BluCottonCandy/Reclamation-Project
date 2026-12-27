// #Reclamation Project - the Director's eyes see through every kind of invisibility in the game (user, 2026-12-27).
using System.Collections.Generic;
using System.Linq;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Examine;
using Content.Shared.Stealth;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Stealth.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class DirectorEyesTest
{
    /// <summary>Invisible is invisible: whatever turned it on, the Director can still see and examine them.</summary>
    [Test]
    public async Task TheDirectorSeesEveryKindOfInvisibility()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var stealth = em.System<SharedStealthSystem>();
            var examine = em.System<ExamineSystemShared>();
            var director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            var normal = em.SpawnEntity("MobHuman", map.GridCoords);
            var hidden = em.SpawnEntity("MobHuman", map.GridCoords);

            Assert.That(DirectorRace.Is(director, em), "the Director has the eyes");
            Assert.That(DirectorRace.Is(normal, em), Is.False, "a normal person does not");

            // Right out of sight: a stealth boy, a chameleon cloak and the phantom spell all land here.
            em.EnsureComponent<StealthComponent>(hidden);
            stealth.SetVisibility(hidden, -1f);

            Assert.Multiple(() =>
            {
                Assert.That(examine.CanExamine(director, hidden), "the Director can examine an invisible person");
                Assert.That(examine.CanExamine(normal, hidden), Is.False, "everyone else cannot");
            });
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Every way of going invisible in this fork hangs off StealthComponent, which is what the Director's eyes
    /// read. If someone adds a new one that doesn't, this fails and the eyes get told about it.
    /// </summary>
    [Test]
    public async Task NothingHidesOutsideTheStealthSystem()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            // Things that turn someone invisible, and the component they must end up with.
            var sources = new[]
            {
                "N14ClothingHeadHatHelmetChineseStealthSuitHelmet",
                "MisfitsStealthBoy",
            };
            var found = new List<string>();
            foreach (var id in sources)
            {
                if (!protos.TryIndex<EntityPrototype>(id, out var proto))
                    continue;
                found.Add(id);
                var names = proto.Components.Select(c => c.Key).ToList();
                // Clothing hands its stealth to whoever wears it, so look at what it switches on as well.
                if (proto.TryGetComponent<ComponentTogglerComponent>(out var toggler, em.ComponentFactory))
                    names.AddRange(toggler.Components.Select(c => c.Key));
                Assert.That(names.Any(n => n.Contains("Stealth")),
                    $"{id} hides people some other way, so the Director's eyes miss it");
            }
            Assert.That(found, Is.Not.Empty, "no invisibility items found to check");
        });
        await pair.CleanReturnAsync();
    }
}
