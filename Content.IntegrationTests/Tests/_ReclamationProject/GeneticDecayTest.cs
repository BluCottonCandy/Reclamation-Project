// #Reclamation Project - an advanced Shapeshifter takes 5 genetic damage every 15 seconds and only Hybernating heals it (user, 2026-12-30).
#nullable enable
using System.Linq;
using Content.Client.Overlays.Switchable;
using Content.Server._ReclamationProject.Institute.Changeling;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Damage;
using Content.Shared.Implants;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class GeneticDecayTest
{
    private static float Genetic(IEntityManager em, EntityUid uid) =>
        em.GetComponent<DamageableComponent>(uid).Damage.DamageDict.TryGetValue("Cellular", out var amount) ? amount.Float() : 0f;

    private static EntityUid Shapeshifter(IEntityManager em, EntityCoordinates at, bool advanced)
    {
        var uid = em.SpawnEntity("MobHuman", at);
        var predator = em.EnsureComponent<SkinWalkerPredatorComponent>(uid);
        em.System<SkinWalkerSystem>().Issue(uid, predator);
        if (advanced)
            em.EventBus.RaiseLocalEvent(uid, new SkinWalkerBuyEvolutionEvent());
        return uid;
    }

    private static EntityUid Slug(IEntityManager em, EntityUid body) =>
        em.System<ChangelingCellsSystem>().BurstShapeshifter((body, em.GetComponent<SkinWalkerPredatorComponent>(body)))!.Value;

    private static void Hybernate(IEntityManager em, EntityUid uid) =>
        em.EventBus.RaiseLocalEvent(uid, new SkinWalkerWakeEvent { Performer = uid });

    private static void Hurt(IEntityManager em, EntityUid uid, string kind, float amount) =>
        em.System<DamageableSystem>().TryChangeDamage(uid, new DamageSpecifier { DamageDict = { [kind] = amount } }, true);

    [Test]
    public async Task OnlyAdvancedShapeshiftersBreakDown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid advanced = default, normal = default, injected = default, slug = default, normalSlug = default, injectedSlug = default;
        await pair.Server.WaitPost(() =>
        {
            var cells = em.System<ChangelingCellsSystem>();
            EntityUid Injected()
            {
                var uid = em.SpawnEntity("MobHuman", map.GridCoords);
                em.System<SharedSubdermalImplantSystem>().AddImplant(uid, ChangelingCellsSystem.Implant);
                return uid;
            }
            advanced = Shapeshifter(em, map.GridCoords, true);
            normal = Shapeshifter(em, map.GridCoords, false);
            injected = Injected();
            slug = Slug(em, Shapeshifter(em, map.GridCoords, true));
            normalSlug = Slug(em, Shapeshifter(em, map.GridCoords, false));
            var user = Injected();
            injectedSlug = cells.Burst((user, em.GetComponent<ChangelingCellsComponent>(user)));
        });

        await pair.RunSeconds(12);
        await pair.Server.WaitAssertion(() => Assert.That(Genetic(em, advanced), Is.Zero, "nothing before 15 seconds"));
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Genetic(em, advanced), Is.EqualTo(5f).Within(.01f), "the advanced one");
            Assert.That(Genetic(em, slug), Is.EqualTo(5f).Within(.01f), "the advanced one's slug");
        });
        await pair.RunSeconds(15);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Genetic(em, advanced), Is.EqualTo(10f).Within(.01f), "again 15 seconds later");
            Assert.That(Genetic(em, slug), Is.EqualTo(10f).Within(.01f), "the slug again");
            foreach (var (uid, who) in new[] { (normal, "a normal Shapeshifter"), (normalSlug, "a normal slug"), (injected, "an injector user"), (injectedSlug, "an injector user's slug") })
            {
                Assert.That(Genetic(em, uid), Is.Zero, $"{who} has to stay the way they were");
                Assert.That(em.HasComponent<GeneticDecayComponent>(uid), Is.False, who);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyHybernatingHealsIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid advanced = default, slug = default, normal = default;
        await pair.Server.WaitPost(() =>
        {
            advanced = Shapeshifter(em, map.GridCoords, true);
            slug = Slug(em, Shapeshifter(em, map.GridCoords, true));
            normal = Shapeshifter(em, map.GridCoords, false);
        });
        await pair.RunSeconds(2);

        await pair.Server.WaitAssertion(() =>
        {
            Hybernate(em, advanced);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(advanced), Is.False, "there is nothing to heal yet");
            foreach (var uid in new[] { advanced, slug, normal })
            {
                Hurt(em, uid, "Cellular", 20);
                var before = Genetic(em, uid);
                Hurt(em, uid, "Cellular", -10);
                Assert.That(Genetic(em, uid), uid == normal ? Is.EqualTo(before - 10).Within(.01f) : Is.EqualTo(before).Within(.01f), "medicine");
            }
            var has = Genetic(em, advanced);
            Hurt(em, advanced, "Blunt", 30);
            em.System<SkinWalkerSystem>().HealRegrownBody(advanced);
            Assert.That(Genetic(em, advanced), Is.EqualTo(has).Within(.01f), "growing back healed it");
            Assert.That(em.GetComponent<DamageableComponent>(advanced).TotalDamage.Float(), Is.EqualTo(has).Within(.01f), "growing back has to heal the rest");

            Hybernate(em, normal);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(normal), Is.False, "a normal one still has to be critical");
            Hybernate(em, advanced);
            Hybernate(em, slug);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(advanced), "the advanced one can Hybernate while healthy");
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(slug), "so can their slug");
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Genetic(em, advanced), Is.Zero, "Hybernating heals it");
            Assert.That(Genetic(em, slug), Is.Zero, "the slug too");
            Hybernate(em, advanced);
            Hybernate(em, slug);
            foreach (var uid in new[] { advanced, slug })
            {
                Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(uid), Is.False, "awake again");
                Assert.That(em.System<MobStateSystem>().IsAlive(uid));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ItComesAlongIntoEveryBody()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid body = default, slug = default, corpse = default, beast = default;
        await pair.Server.WaitPost(() =>
        {
            body = Shapeshifter(em, map.GridCoords, true);
            Hurt(em, body, "Cellular", 40);
            slug = Slug(em, body);
            corpse = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);

            beast = Shapeshifter(em, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(beast, new SkinWalkerBuyDeerEvent());
            em.EventBus.RaiseLocalEvent(beast, new SkinWalkerDeerEvent { Performer = beast });
        });
        await pair.RunSeconds(17);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Genetic(em, slug), Is.EqualTo(5f).Within(.01f));
            var cells = em.System<ChangelingCellsSystem>();
            cells.TakeOver((slug, em.GetComponent<ChangelingSlugComponent>(slug)), corpse);
            Assert.That(Genetic(em, corpse), Is.EqualTo(5f).Within(.01f), "the slug brings it into the new body");

            var deer = em.AllEntities<SkinWalkerDeerFormComponent>().Single();
            em.EventBus.RaiseLocalEvent(deer.Owner, new SkinWalkerDeerEvent { Performer = deer.Owner });
            Assert.That(Genetic(em, beast), Is.EqualTo(5f).Within(2f), "15 seconds as a deer costs about the same (changing back rounds to 1% of their health)");
        });
        await pair.RunSeconds(17);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Genetic(em, corpse), Is.EqualTo(10f).Within(.01f), "it goes on in a borrowed body");
            var cells = em.GetComponent<ChangelingCellsComponent>(corpse);
            Hybernate(em, corpse);
            Assert.That(em.HasComponent<SkinWalkerFeigningComponent>(corpse), "and they can Hybernate there");
            Hybernate(em, corpse);
            Assert.That(em.System<ChangelingCellsSystem>().Restore((corpse, cells)));
            Assert.That(Genetic(em, body), Is.EqualTo(40f).Within(.01f), "their own body still has what it had");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The Director's thermal glow has to load and be the one they get.</summary>
    [Test]
    public async Task TheDirectorsGlowLoads()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(pair.Client.ResolveDependency<IPrototypeManager>().HasIndex<ShaderPrototype>("ReclamationThermalGlow"));
            Assert.DoesNotThrow(() => _ = new ThermalVisionOverlay());
        });
        await pair.CleanReturnAsync();
    }
}
