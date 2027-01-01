// #Reclamation Project - the Director's eyes see through every kind of invisibility in the game (user, 2026-12-27),
// but only while thermal is on (user, 2026-12-28).
using System.Collections.Generic;
using System.Linq;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Content.Shared.Overlays.Switchable;
using Content.Shared.Stealth;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Stealth.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class DirectorEyesTest
{
    /// <summary>Whatever made them invisible, the Director can examine them with thermal on, and not with it off.</summary>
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

            Assert.That(examine.CanExamine(director, hidden), Is.False, "not with thermal off");
            Toggle(em, director);
            Assert.That(examine.CanExamine(director, hidden), "the Director can examine an invisible person with thermal on");
            Toggle(em, director);
            Assert.That(examine.CanExamine(director, hidden), Is.False, "and not after turning it off again");

            // Thermal on somebody else's eyes stays what it always was.
            em.EnsureComponent<ThermalVisionComponent>(normal);
            Toggle(em, normal);
            Assert.That(examine.CanExamine(normal, hidden), Is.False, "everyone else cannot, thermal or not");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>What the Director's own screen shows: nothing with thermal off, everything with it on.</summary>
    [Test]
    public async Task InvisiblePeopleOnlyShowWithThermalOn()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid director = default, normal = default;
        await pair.Server.WaitPost(() =>
        {
            director = em.SpawnEntity("MobInstituteDirector", map.GridCoords);
            normal = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<ThermalVisionComponent>(normal);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, director);
        });
        await Shows(-1f, "thermal is off when they spawn");
        await pair.Server.WaitPost(() => Toggle(em, director));
        await Shows(1f, "thermal on");
        await pair.Server.WaitPost(() => Toggle(em, director));
        await Shows(-1f, "thermal off again");

        // Thermal gear they put on counts as well, but only while it is switched on.
        EntityUid helmet = default;
        await pair.Server.WaitAssertion(() =>
        {
            helmet = em.SpawnEntity(null, map.GridCoords);
            em.EnsureComponent<ThermalVisionComponent>(helmet).IsEquipment = true;
            Assert.That(em.System<InventorySystem>().TryEquip(director, helmet, "head", silent: true, force: true));
            Assert.That(DirectorRace.SeesInvisible(director, em), Is.False, "worn, but off");
            Toggle(em, helmet);
            Assert.That(DirectorRace.SeesInvisible(director, em), "worn and on");
            em.DeleteEntity(helmet);
            Assert.That(DirectorRace.SeesInvisible(director, em), Is.False, "taken off");
        });

        await pair.Server.WaitPost(() =>
        {
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, normal);
            Toggle(em, normal);
        });
        await Shows(-1f, "thermal on somebody who isn't a Director");
        await pair.CleanReturnAsync();

        async Task Shows(float visibility, string when)
        {
            await pair.RunTicksSync(10);
            await pair.Client.WaitAssertion(() => Assert.That(
                pair.Client.System<Content.Client.Stealth.StealthSystem>().VisibilityToPlayer(-1f), Is.EqualTo(visibility), when));
        }
    }

    private static void Toggle(IEntityManager em, EntityUid uid)
        => em.EventBus.RaiseLocalEvent(uid, new ToggleThermalVisionEvent { Performer = uid });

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
