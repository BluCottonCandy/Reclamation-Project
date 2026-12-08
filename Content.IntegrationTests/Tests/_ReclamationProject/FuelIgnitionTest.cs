using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Server._ReclamationProject.Fire;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Access.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Tools.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class FuelIgnitionTest
{
    [Test]
    public async Task ForgedRankLightersSurviveFuelIgnition()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var fire = em.System<PuddleFireSystem>();
        var ids = new[] { "ForgedWorkerID", "ForgedRaiderID", "ForgedBrandedID", "ForgedEnforcerID", "ForgedVeteranID",
            "ForgemasterID", "ForgedSmithyID", "ForgedAdminForgemasterID", "ForgedFurnaceTenderID" };
        var cards = new List<EntityUid>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var id in ids)
            {
                var card = em.SpawnEntity(id, map.GridCoords);
                cards.Add(card);
                Assert.That(em.HasComponent<ExplosionProofFuelContainerComponent>(card), Is.True, id);
                Assert.That(em.HasComponent<WelderComponent>(card) && em.HasComponent<IdCardComponent>(card), Is.True, id);
                fire.Explode(card);
            }
            var wearer = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(wearer, cards[3], "id", force: true));
            em.EventBus.RaiseLocalEvent(wearer, new IgnitedEvent());
            var puddles = em.System<Content.Server.Fluids.EntitySystems.PuddleSystem>();
            Assert.That(puddles.TrySpillAt(map.GridCoords, new Solution("WeldingFuel", 20), out var puddle, false));
            Assert.That(fire.TryIgnite(puddle));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var card in cards)
                Assert.That(em.EntityExists(card) && !em.HasComponent<CookingOffComponent>(card), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FuelBlastHurtsHealthAndSparesLimbs(bool heatedTank)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var body = em.System<SharedBodySystem>();
        var health = em.System<MobStateSystem>();
        EntityUid patient = default;
        float critical = 0;
        void Ignite()
        {
            var container = em.SpawnEntity(heatedTank ? "WeldingFuelTankFull" : "Welder", map.GridCoords);
            if (heatedTank)
                em.System<DamageableSystem>().TryChangeDamage(container,
                    new DamageSpecifier { DamageDict = { ["Heat"] = 6 } }, ignoreResistances: true);
            else
                em.System<PuddleFireSystem>().Explode(container);
        }
        await pair.Server.WaitAssertion(() =>
        {
            // Leave room for the actual explosion flood-fill around the epicentre.
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            patient = em.SpawnEntity("MobHuman", map.GridCoords);
            critical = em.System<MobThresholdSystem>().GetThresholdForState(patient, MobState.Critical).Float();
            Assert.That(critical, Is.Positive);
            Ignite();
        });
        await pair.RunTicksSync(8);
        await pair.Server.WaitAssertion(() =>
        {
            var first = em.GetComponent<DamageableComponent>(patient).TotalDamage.Float();
            TestContext.Out.WriteLine($"First fuel blast: {first} damage; critical at {critical}.");
            Assert.That(first, Is.InRange(critical * 0.5f, critical * 0.85f));
            Assert.That(health.IsAlive(patient));
            var parts = body.GetBodyChildren(patient).Select(p => p.Id).ToArray();
            Assert.That(parts, Is.Not.Empty);
            Assert.That(parts.All(p => em.GetComponent<DamageableComponent>(p).TotalDamage == 0));
            Ignite();
        });
        await pair.RunTicksSync(8);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(health.IsCritical(patient) || health.IsSoftCritical(patient));
            Assert.That(body.GetBodyChildren(patient).All(p => em.GetComponent<DamageableComponent>(p.Id).TotalDamage == 0));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OrdinaryBlastStillDamagesLimbs()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid patient = default;
        await pair.Server.WaitAssertion(() =>
        {
            patient = em.SpawnEntity("MobHuman", map.GridCoords);
            var grenade = em.SpawnEntity("ExGrenade", map.GridCoords);
            em.System<ExplosionSystem>().TriggerExplosive(grenade);
        });
        await pair.RunTicksSync(8);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(patient).TotalDamage, Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(em.System<SharedBodySystem>().GetBodyChildren(patient)
                .Any(p => em.GetComponent<DamageableComponent>(p.Id).TotalDamage > 0));
        });
        await pair.CleanReturnAsync();
    }
}
