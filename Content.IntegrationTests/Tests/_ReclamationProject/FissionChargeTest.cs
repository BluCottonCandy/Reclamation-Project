// #Reclamation Project - the fission charge: drills in when armed, and its payload decides what comes out (user, 2026-12-27).
using System.Linq;
using Content.Server._ReclamationProject.Bombs;
using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
using Content.Server.Explosion.Components;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Explosion.Components.OnTrigger;
using Content.Shared.FixedPoint;
using Content.Shared.Radiation.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class FissionChargeTest
{
    private const string Charge = "ReclamationFissionChargeTraining";

    /// <summary>Armed on the floor it digs in: it can't be unanchored, and nobody can box it up and walk off.</summary>
    [Test]
    public async Task ItDrillsItselfIn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            var box = em.GetComponent<BombGiftBoxComponent>(bomb);
            Assert.That(charge.Drilled, Is.False, "not drilled in before it is armed");
            Assert.That(em.System<BombGiftBoxSystem>().TryWrap((bomb, box), user), "it can be boxed up while it is quiet");

            // Out of the box again, then armed.
            em.System<BombGiftBoxSystem>().Open((em.GetComponent<TransformComponent>(bomb).ParentUid,
                em.GetComponent<BigGiftBoxComponent>(em.GetComponent<TransformComponent>(bomb).ParentUid)));
            box.HasBox = true;
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));

            var other = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.Multiple(() =>
            {
                Assert.That(charge.Drilled, "it drills in when armed");
                Assert.That(em.GetComponent<TransformComponent>(bomb).Anchored, "and holds on to the floor");
                Assert.That(em.System<BombGiftBoxSystem>().TryWrap((bomb, box), other), Is.False,
                    "anyone else finding it cannot pull it out of the floor");
            });
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The last ten seconds: it flashes red and the beeping goes fast. A silent timer stays silent.</summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task ItFlashesAtTheEnd(bool silent)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            bomb = em.SpawnEntity(Charge, map.GridCoords);
            var timer = em.GetComponent<Content.Shared.Explosion.Components.OnUseTimerTriggerComponent>(bomb);
            timer.Delay = 600f;
            timer.Silent = silent;
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));

            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(charge.Locking, Is.Not.Null, "the legs are still grinding in");
            Assert.That(charge.Flashing, Is.False, "ten minutes out, it sits quiet");

            // Wind it down to the last few seconds.
            em.GetComponent<Content.Shared.Explosion.Components.ActiveTimerTriggerComponent>(bomb).TimeRemaining = 9f;
        });
        var lit = false;
        var dark = false;
        for (var i = 0; i < 40; i++)
        {
            await pair.RunTicksSync(1);
            await pair.Server.WaitPost(() =>
            {
                var c = em.GetComponent<FissionChargeComponent>(bomb);
                lit |= c.Flashing;
                dark |= !c.Flashing;
            });
        }
        await pair.Server.WaitAssertion(() =>
        {
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            var live = em.GetComponent<Content.Shared.Explosion.Components.ActiveTimerTriggerComponent>(bomb);
            Assert.Multiple(() =>
            {
                Assert.That(charge.Panicking, "it knows the end is close");
                Assert.That(lit && dark, "it flashes on and off");
                if (silent)
                    Assert.That(live.BeepSound, Is.Null, "a silent timer never beeps");
                else
                    Assert.That(live.BeepInterval, Is.LessThanOrEqualTo(charge.PanicBeepInterval), "the beeping goes fast");
            });
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Each canister changes what the charge does, and taking it out puts the plain blast back.</summary>
    [Test]
    public async Task PayloadsChangeWhatComesOut()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            var boom = em.GetComponent<ExplosiveComponent>(bomb);
            var plain = boom.TotalIntensity;
            Assert.That(charge.Fitted, Is.EqualTo(ChargePayload.Blast));
            Assert.That(plain, Is.GreaterThan(0));

            foreach (var (proto, kind, type) in new[]
                     {
                         ("ReclamationChargePayloadFire", ChargePayload.Fire, "ReclamationFissionFire"),
                         ("ReclamationChargePayloadRadiation", ChargePayload.Radiation, "Radioactive"),
                         ("ReclamationChargePayloadGas", ChargePayload.Gas, null),
                     })
            {
                var canister = em.SpawnEntity(proto, map.GridCoords);
                Assert.That(slots.TryInsert(bomb, charge.Slot, canister, null), $"{proto} fits");
                Assert.Multiple(() =>
                {
                    Assert.That(charge.Fitted, Is.EqualTo(kind));
                    if (type == null)
                    {
                        Assert.That(boom.TotalIntensity, Is.Zero, "gas means no blast");
                        Assert.That(em.HasComponent<ExplodeOnTriggerComponent>(bomb), Is.False, "gas means no explosion at all");
                    }
                    else
                    {
                        Assert.That(boom.ExplosionType.Id, Is.EqualTo(type));
                        Assert.That(boom.TotalIntensity, Is.EqualTo(plain), "a payload costs the blast nothing");
                        Assert.That(em.HasComponent<ExplodeOnTriggerComponent>(bomb));
                    }
                });
                slots.TryEject(bomb, charge.Slot, null, out _);
                Assert.That(charge.Fitted, Is.EqualTo(ChargePayload.Blast), "empty again means the plain blast");
                Assert.That(boom.TotalIntensity, Is.EqualTo(plain));
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The payload can't be swapped out once it is counting down.</summary>
    [Test]
    public async Task NoSwappingThePayloadWhileItIsLive()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(slots.TryInsert(bomb, charge.Slot, em.SpawnEntity("ReclamationChargePayloadFire", map.GridCoords), null));
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));

            slots.TryEject(bomb, charge.Slot, null, out var taken);
            Assert.That(taken, Is.Null, "the canister is locked in while it ticks");
            Assert.That(charge.Fitted, Is.EqualTo(ChargePayload.Fire));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A dispersal payload turns the whole charge into one big cloud of whatever you filled it with.</summary>
    [Test]
    public async Task GasPayloadMakesOneHugeCloud()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            var canister = em.SpawnEntity("ReclamationChargePayloadGasDecay", map.GridCoords);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot, canister, null));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(bomb), Is.False, "the charge is spent");
            var solutions = em.System<SharedSolutionContainerSystem>();
            var found = FixedPoint2.Zero;
            var query = em.EntityQueryEnumerator<SmokeComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                if (solutions.TryGetSolution(uid, SmokeComponent.SolutionName, out _, out var gas))
                    found += gas.GetTotalPrototypeQuantity("FEVDecayStrain");
            }
            Assert.That(found, Is.GreaterThan(FixedPoint2.Zero), "the cloud carries the strain");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A fallout payload leaves the ground hot for minutes.</summary>
    [Test]
    public async Task FalloutPayloadLeavesTheGroundHot()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot,
                em.SpawnEntity("ReclamationChargePayloadRadiation", map.GridCoords), null));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            var sources = em.EntityQuery<RadiationSourceComponent>().Count();
            Assert.That(sources, Is.GreaterThan(0), "fallout is sitting on the tile");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The yield dial: 5 to 60 tiles across, and it reports what it will actually do.</summary>
    [Test]
    public async Task TheYieldDialGoesUpTo60()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var system = em.System<FissionChargeSystem>();
            var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.Multiple(() =>
            {
                Assert.That(charge.MaxTiles, Is.EqualTo(60), "the dial goes to 60");
                Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(35f).Within(1f), "it starts where it always was");
            });

            Assert.That(system.SetTiles((bomb, charge), 60), "turned up to 60");
            Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(60f).Within(1.5f), "and that is what it will do");

            Assert.That(system.SetTiles((bomb, charge), 5), "turned down to 5");
            Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(5f).Within(1.5f));

            // Out of range is pulled back in, never past the ends.
            system.SetTiles((bomb, charge), 500);
            Assert.That(charge.Tiles, Is.EqualTo(60));

            // Live bombs are locked, and a dud has no dial at all.
            system.SetTiles((bomb, charge), 35);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));
            Assert.That(system.SetTiles((bomb, charge), 60), Is.False, "no turning it up once it ticks");

            var dud = em.SpawnEntity(Charge, map.GridCoords);
            var dudCharge = em.GetComponent<FissionChargeComponent>(dud);
            Assert.That(system.SetTiles((dud, dudCharge), 60), Is.False, "a dud stays a dud");
            Assert.That(system.TilesNow((dud, dudCharge)), Is.LessThan(5f));
        });
        await pair.CleanReturnAsync();
    }
}
