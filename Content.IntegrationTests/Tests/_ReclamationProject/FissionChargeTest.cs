// #Reclamation Project - the fission charge: drills in when armed, and its payload decides what comes out (user, 2026-12-27).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Content.Server._ReclamationProject.Bombs;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
using Content.Server.Explosion.Components;
using Content.Server.Parallax;
using Content.IntegrationTests.Pair;
using Content.Shared._ReclamationProject.Bombs;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Explosion.Components.OnTrigger;
using Content.Shared.FixedPoint;
using Content.Shared.Parallax.Biomes;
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
            var user = em.SpawnEntity("MobGen3Synth", map.GridCoords); // only the Institute can pack one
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

            var other = em.SpawnEntity("MobGen3Synth", map.GridCoords);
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
                         ("ReclamationChargePayloadRadiation", ChargePayload.Radiation, "ReclamationFalloutBlast"),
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

    private sealed record Aftermath(int Scorched, int Missed, int Fallout, int Flames, int Burning, bool Gas, int Watchers);

    /// <summary>A floor for the blast to land on, and a real charge on it, dialled to 15 tiles.</summary>
    private static EntityUid Plant(IEntityManager em, TestMapData map, string payload)
    {
        var maps = em.System<SharedMapSystem>();
        for (var x = -12; x <= 12; x++)
        {
            for (var y = -12; y <= 12; y++)
                maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
        }

        em.System<SharedPhysicsSystem>().SetBodyType(map.Grid.Owner, BodyType.Static);

        // Something solid that no blast can shift: the ground under it has to change all the same (user, 2026-12-28).
        var rock = em.SpawnEntity("WallReinforced", map.GridCoords.Offset(new Vector2(4, 0)));
        em.RemoveComponent<Content.Shared.Damage.DamageableComponent>(rock);

        var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
        var charge = em.GetComponent<FissionChargeComponent>(bomb);
        Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, charge), 15), "a yield that fits the test map");
        if (payload != null)
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot, em.SpawnEntity(payload, map.GridCoords), null));
        return bomb;
    }

    /// <summary>What is left on the map once the blast is over.</summary>
    private static Aftermath Look(IEntityManager em, ITileDefinitionManager tiles, TestMapData map)
    {
        var maps = em.System<SharedMapSystem>();
        var scorched = 0;
        var missed = 0;
        for (var x = -12; x <= 12; x++)
        {
            for (var y = -12; y <= 12; y++)
            {
                if (maps.TryGetTileRef(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, y)), out var tile)
                    && tiles[tile.Tile.TypeId].ID == "FloorReclamationBlasted")
                    scorched++;
                else if (new Vector2(x, y).Length() < 7f)
                    missed++;
            }
        }

        int Count(string id)
        {
            var found = 0;
            var query = em.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var meta, out var xform))
            {
                // Only this map: the server is shared, and an earlier test's bomb leaves things for a while too.
                if (meta.EntityPrototype?.ID == id && xform.MapID == map.MapId)
                    found++;
            }

            return found;
        }

        var gas = false;
        var clouds = em.AllEntityQueryEnumerator<SmokeComponent>();
        while (clouds.MoveNext(out var uid, out _))
        {
            gas |= em.System<SharedSolutionContainerSystem>().TryGetSolution(uid, SmokeComponent.SolutionName, out _, out var solution)
                   && solution.GetTotalPrototypeQuantity("FEVDecayStrain") > FixedPoint2.Zero;
        }

        return new Aftermath(scorched, missed, Count("ReclamationFissionFallout"), Count("ReclamationFissionFlames"),
            em.EntityQuery<BurningGroundComponent>().Count(), gas, Count("ReclamationFissionAftermath"));
    }

    /// <summary>
    /// A botched defusal goes off exactly like the timer running out, and so does pulling the payload out while it
    /// ticks (user, 2026-12-28): the same ground scorched, the same fallout, fire or gas.
    /// </summary>
    [Test]
    [TestCase(null)]
    [TestCase("ReclamationChargePayloadFire")]
    [TestCase("ReclamationChargePayloadRadiation")]
    [TestCase("ReclamationChargePayloadGasDecay")]
    public async Task EveryWayItGoesOffLeavesTheSame(string payload)
    {
        var left = new Dictionary<string, Aftermath>();
        foreach (var way in new[] { "timer", "mistake", "pull" })
        {
            if (way == "pull" && payload == null)
                continue;

            await using var pair = await PoolManager.GetServerClient();
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
            var map = await pair.CreateTestMap();
            EntityUid bomb = default;
            EntityUid canister = default;
            await pair.Server.WaitAssertion(() =>
            {
                bomb = Plant(em, map, payload);
                var charge = em.GetComponent<FissionChargeComponent>(bomb);
                canister = em.System<ItemSlotsSystem>().GetItemOrNull(bomb, charge.Slot) ?? default;
                var user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
                em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));
                switch (way)
                {
                    case "timer":
                        em.GetComponent<ActiveTimerTriggerComponent>(bomb).TimeRemaining = 0.01f;
                        break;
                    case "mistake":
                        var defuse = em.GetComponent<BombDefuseComponent>(bomb);
                        em.System<Content.Server.Wires.WiresSystem>().TogglePanel(bomb, em.GetComponent<Content.Shared.Wires.WiresPanelComponent>(bomb), true);
                        em.System<BombDefuseSystem>().StartStep((bomb, defuse), 3);
                        defuse.Mistakes = defuse.MaxMistakes - 1;
                        em.System<BombDefuseSystem>().TryLift((bomb, defuse), Enumerable.Range(1, defuse.Parts.Count - 1)
                            .First(i => defuse.Parts[i].Wire != null && !BombGeometry.Covered(defuse.Parts, i)), user);
                        break;
                    case "pull":
                        Assert.That(em.System<ItemSlotsSystem>().TryEjectToHands(bomb,
                            em.GetComponent<ItemSlotsComponent>(bomb).Slots[charge.Slot], user), "it can be pulled out while it ticks");
                        break;
                }
            });
            await pair.RunSeconds(5); // its last words, then the blast
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(em.Deleted(bomb), $"{way}: it goes off");
                Assert.That(payload == null || em.Deleted(canister), $"{way}: the canister is used up");
                left[way] = Look(em, tiles, map);
            });
            await pair.CleanReturnAsync();
        }

        foreach (var (way, seen) in left)
            TestContext.Out.WriteLine($"{payload ?? "no payload"}, {way}: {seen}");
        foreach (var (way, seen) in left)
            Assert.That(seen, Is.EqualTo(left["timer"]), $"{payload ?? "no payload"}: {way} is not the same as the timer");

        var timer = left["timer"];
        Assert.Multiple(() =>
        {
            Assert.That(timer.Watchers, Is.EqualTo(1), "it goes off once, and Overwatch keeps one eye on it");
            if (payload != "ReclamationChargePayloadGasDecay")
                Assert.That(timer.Missed, Is.Zero, "every tile inside the yield is blasted ground, under walls too");
            Assert.That(timer.Gas, Is.EqualTo(payload == "ReclamationChargePayloadGasDecay"));
            Assert.That(timer.Fallout > 0, Is.EqualTo(payload == "ReclamationChargePayloadRadiation"));
            Assert.That(timer.Flames > 0, Is.EqualTo(payload == "ReclamationChargePayloadFire"));
            Assert.That(timer.Scorched > 50, Is.EqualTo(payload != "ReclamationChargePayloadGasDecay"), "scorched ground");
        });
    }

    /// <summary>
    /// A defused charge stays bolted down, and moving it sets off a smaller blast without its payload (user, 2026-12-28).
    /// </summary>
    [Test]
    public async Task MovingADefusedChargeSetsOffASmallerBlast()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await pair.CreateTestMap();
        EntityUid bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            bomb = Plant(em, map, "ReclamationChargePayloadRadiation");
            var user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(1, 0)));
            var state = em.GetComponent<DefusableComponent>(bomb);
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, state);
            em.System<DefusableSystem>().TryDefuseBomb(bomb, state);
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(bomb), "left alone, nothing happens");
            var xform = em.GetComponent<TransformComponent>(bomb);
            Assert.That(xform.Anchored, "its legs stay in the floor");
            Assert.That(Look(em, tiles, map).Scorched, Is.Zero);
            em.System<SharedTransformSystem>().Unanchor(bomb, xform);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(charge.Tampered && charge.Said);
            Assert.That(em.System<FissionChargeSystem>().TilesNow((bomb, charge)), Is.EqualTo(5f).Within(1f), "a lot smaller than the 15 on the dial");
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(bomb), "moving it sets it off");
            var left = Look(em, tiles, map);
            Assert.That(left.Scorched, Is.InRange(9, 60), "a smaller blast");
            Assert.That(left.Fallout, Is.Zero, "and not the payload");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Nothing new goes into the slot while it counts down, and a quiet charge gives its payload back.</summary>
    [Test]
    public async Task ThePayloadOnlyComesOutSafelyWhileItIsQuiet()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            bomb = em.SpawnEntity(Charge, map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            var canister = em.SpawnEntity("ReclamationChargePayloadFire", map.GridCoords);
            Assert.That(slots.TryInsert(bomb, charge.Slot, canister, null));
            Assert.That(slots.TryEject(bomb, charge.Slot, null, out _), "a quiet charge gives it back");
            Assert.That(charge.Pulled, Is.Null);

            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));
            Assert.That(slots.TryInsert(bomb, charge.Slot, canister, null), Is.False, "nothing goes in while it ticks");

            // Looking at the menu must never set it off, only really taking it out.
            slots.CanEject(bomb, user, em.GetComponent<ItemSlotsComponent>(bomb).Slots[charge.Slot]);
            Assert.That(charge.Pulled, Is.Null);
        });
        await pair.RunTicksSync(5);
        Assert.That(em.EntityExists(bomb), "it is still ticking");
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

    /// <summary>
    /// Gas has no blast to grow, so turning the dial up grows the cloud instead (user, 2026-12-27).
    /// </summary>
    [Test]
    public async Task TurningTheDialUpGrowsTheGasCloud()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var spread = new List<int>();
        foreach (var tiles in new[] { 5, 80 })
        {
            await pair.Server.WaitAssertion(() =>
            {
                var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
                var charge = em.GetComponent<FissionChargeComponent>(bomb);
                Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, charge), tiles), $"dialled to {tiles}");
                Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot,
                    em.SpawnEntity("ReclamationChargePayloadGasDecay", map.GridCoords), null));
                em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
            });
            await pair.RunTicksSync(5);
            await pair.Server.WaitAssertion(() =>
            {
                var biggest = 0;
                var clouds = new List<EntityUid>();
                var query = em.EntityQueryEnumerator<SmokeComponent>();
                while (query.MoveNext(out var uid, out var smoke))
                {
                    biggest = Math.Max(biggest, smoke.SpreadAmount);
                    clouds.Add(uid);
                }

                spread.Add(biggest);

                // Clear the cloud so the next charge is measured on its own.
                foreach (var cloud in clouds)
                    em.QueueDeleteEntity(cloud);
            });
            await pair.RunTicksSync(5);
        }

        Assert.Multiple(() =>
        {
            Assert.That(spread[0], Is.GreaterThan(0), "a small charge still makes a cloud");
            Assert.That(spread[1], Is.GreaterThan(spread[0]), "turned up, the cloud is bigger");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A fallout payload leaves the ground hot for minutes.</summary>
    [Test]
    public async Task FalloutPayloadLeavesTheGroundHotOld()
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

    /// <summary>The yield dial: 5 to 80 tiles across, and it reports what it will actually do.</summary>
    [Test]
    public async Task TheYieldDialGoesUpTo80()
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
                Assert.That(charge.MaxTiles, Is.EqualTo(80), "the dial goes to 80");
                Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(35f).Within(1f), "it starts where it always was");
            });

            Assert.That(system.SetTiles((bomb, charge), 80), "turned up to 80");
            Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(80f).Within(1.5f), "and that is what it will do");

            Assert.That(system.SetTiles((bomb, charge), 5), "turned down to 5");
            Assert.That(system.TilesNow((bomb, charge)), Is.EqualTo(5f).Within(1.5f));

            // Out of range is pulled back in, never past the ends.
            system.SetTiles((bomb, charge), 500);
            Assert.That(charge.Tiles, Is.EqualTo(80));

            // Live bombs are locked, and a dud has no dial at all.
            system.SetTiles((bomb, charge), 35);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));
            Assert.That(system.SetTiles((bomb, charge), 80), Is.False, "no turning it up once it ticks");

            var dud = em.SpawnEntity(Charge, map.GridCoords);
            var dudCharge = em.GetComponent<FissionChargeComponent>(dud);
            Assert.That(system.SetTiles((dud, dudCharge), 80), Is.False, "a dud stays a dud");
            Assert.That(system.TilesNow((dud, dudCharge)), Is.LessThan(5f));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// However big it is, all the ground in the blast changes (user, 2026-12-28). On a planet only the ground near players
    /// is loaded, so this one has nobody on it: every tile here is ground that a big blast used to skip.
    /// </summary>
    [Test]
    [TestCase(5)]
    [TestCase(35)]
    [TestCase(60)]
    [TestCase(80)]
    public async Task EverySizeChangesAllTheGround(int size)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        EntityUid planet = default;
        EntityUid bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            planet = em.System<SharedMapSystem>().CreateMap(out var mapId);
            em.System<BiomeSystem>().EnsurePlanet(planet, protos.Index<BiomeTemplatePrototype>("WastelandTest"), 1437412251);
            bomb = em.SpawnEntity("ReclamationFissionCharge", new MapCoordinates(new Vector2(0.5f, 0.5f), mapId));
            Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, em.GetComponent<FissionChargeComponent>(bomb)), size));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(bomb), "it went off");
            var maps = em.System<SharedMapSystem>();
            var grid = em.GetComponent<MapGridComponent>(planet);
            var biome = em.GetComponent<BiomeComponent>(planet);
            var reach = size / 2f - 1f;
            var changed = 0;
            var missed = new List<Vector2i>();
            for (var x = -45; x <= 45; x++)
            {
                for (var y = -45; y <= 45; y++)
                {
                    var at = new Vector2i(x, y);
                    var blasted = maps.TryGetTileRef(planet, grid, at, out var tile) && tiles[tile.Tile.TypeId].ID == "FloorReclamationBlasted";
                    if (blasted)
                        changed++;
                    if (new Vector2(x, y).Length() > reach)
                        continue;
                    if (!blasted || !biome.ModifiedTiles.Values.Any(chunk => chunk.Contains(at)))
                        missed.Add(at);
                }
            }

            TestContext.Out.WriteLine($"size {size}: {changed} tiles changed");
            Assert.That(missed, Is.Empty, "every tile in the blast is blasted ground, and stays that way when it loads");
            Assert.That(changed, Is.EqualTo(MathF.PI * size * size / 4f).Within(25).Percent, "and it is as big as the dial says");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Watching the blast on Overwatch loads the ground there, and unloads it again when the picture is gone. The ground
    /// stays blasted all the same (user, 2026-12-28).
    /// </summary>
    [Test]
    public async Task WatchingItOnOverwatchDoesNotSaveTheGround()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        var overwatch = em.System<InstituteOverwatchSystem>();
        EntityUid planet = default, bomb = default, member = default;
        InstituteOverwatchComponent watch = default;
        BiomeComponent biome = default;
        MapId planetMap = default;
        await pair.Server.WaitAssertion(() =>
        {
            planet = em.System<SharedMapSystem>().CreateMap(out planetMap);
            em.System<BiomeSystem>().EnsurePlanet(planet, protos.Index<BiomeTemplatePrototype>("WastelandTest"), 1437412251);
            biome = em.GetComponent<BiomeComponent>(planet);
            bomb = em.SpawnEntity("ReclamationFissionCharge", new MapCoordinates(new Vector2(0.5f, 0.5f), planetMap));
            member = em.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, member);
            var implant = em.System<InstituteUplinkSystem>().GiveUplink(member, 0)!.Value;
            watch = em.GetComponent<InstituteOverwatchComponent>(implant);
            Assert.That(overwatch.SetWatching((implant, watch), bomb));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(biome.LoadedChunks, Is.Not.Empty, "watching it loads the ground there");
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunSeconds(4);
        await Check("while it is watched", true);

        // The picture goes, and the ground unloads.
        await pair.Server.WaitPost(() => em.DeleteEntity(watch.Watching!.Value));
        await pair.RunSeconds(2);
        await Check("after it unloads", false);

        // Somebody walks up to have a look, and leaves again.
        await pair.Server.WaitPost(() => em.System<SharedTransformSystem>().SetMapCoordinates(member, new MapCoordinates(new Vector2(0.5f, 0.5f), planetMap)));
        await pair.RunSeconds(2);
        await Check("when somebody walks up", true);
        await pair.Server.WaitPost(() => em.System<SharedTransformSystem>().SetCoordinates(member, map.GridCoords));
        await pair.RunSeconds(2);
        await Check("when they have left", false);
        await pair.CleanReturnAsync();

        async Task Check(string when, bool loaded)
        {
            await pair.Server.WaitAssertion(() =>
            {
                Assert.That(biome.LoadedChunks.Count > 0, Is.EqualTo(loaded), $"{when}: the ground is loaded");
                var maps = em.System<SharedMapSystem>();
                var grid = em.GetComponent<MapGridComponent>(planet);
                var missed = new List<string>();
                for (var x = -16; x <= 16; x++)
                {
                    for (var y = -16; y <= 16; y++)
                    {
                        if (new Vector2(x, y).Length() > 16f)
                            continue;
                        var name = maps.TryGetTileRef(planet, grid, new Vector2i(x, y), out var tile) ? tiles[tile.Tile.TypeId].ID : "nothing";
                        if (name != "FloorReclamationBlasted")
                            missed.Add($"{x},{y} {name}");
                    }
                }

                Assert.That(missed, Is.Empty, $"{when}: all of it is blasted ground");
            });
        }
    }

    /// <summary>
    /// The three things that were wrong with a live charge (user, 2026-12-27): walls stayed up, the dial was not the
    /// real size because every wall ate the blast, and the floor was left untouched.
    /// </summary>
    [Test]
    public async Task ItLevelsWallsAndScorchesTheFloor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await pair.CreateTestMap();
        EntityUid wall = default;
        EntityCoordinates wallAt = default;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            // A small patch of floor with a reinforced wall on it: the toughest airtight thing a charge meets.
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                    maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            }

            var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, charge), 5), "a small yield for the test");

            wallAt = map.GridCoords.Offset(new Vector2(1, 0));
            wall = em.SpawnEntity("WallReinforced", wallAt);
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(wall) || em.IsQueuedForDeletion(wall), Is.True,
                "a reinforced wall does not survive a fission charge");

            var maps = em.System<SharedMapSystem>();
            Assert.That(maps.TryGetTileRef(map.Grid.Owner, map.Grid.Comp, wallAt, out var tile), "the tile is still there");
            Assert.That(tiles[tile.Tile.TypeId].ID, Is.EqualTo("FloorReclamationBlasted"),
                "the blast leaves scorched ground behind");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A reinforced wall used to cost the blast five tiles of reach, which is why a 60 tile dial never came out at
    /// 60 tiles. Now it costs one, so the number on the dial is the number you get (user, 2026-12-27).
    /// </summary>
    [Test]
    public async Task WallsBarelySlowTheBlast()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var charge = protos.Index<EntityPrototype>("ReclamationFissionCharge");
            Assert.That(charge.TryGetComponent<ExplosiveComponent>(out var boom), "the charge explodes");

            // A reinforced wall is destroyed at 600 Structural. Tolerance is that over the blast's Structural
            // damage per intensity, and the blast loses ceil(tolerance / slope) tiles of reach for each one.
            foreach (var id in new[] { "ReclamationFissionBlast", "ReclamationFissionFire", "ReclamationFalloutBlast" })
            {
                var type = protos.Index<ExplosionPrototype>(id);
                var structural = type.DamagePerIntensity.DamageDict.TryGetValue("Structural", out var s) ? (float) s : 0f;
                Assert.That(structural, Is.GreaterThan(0f), $"{id} damages structures at all");

                var tolerance = 600f / structural;
                Assert.That(MathF.Ceiling(tolerance / boom!.IntensitySlope), Is.LessThanOrEqualTo(1f),
                    $"{id} loses at most one tile of reach to a reinforced wall");
                Assert.That(boom.MaxIntensity, Is.GreaterThan(tolerance),
                    $"{id} is never stopped dead by a wall it cannot break");
                Assert.That(type.ScorchTile, Is.EqualTo("FloorReclamationBlasted"), $"{id} leaves scorched ground");
            }

            Assert.That(boom!.CanCreateVacuum, Is.False, "it craters the floor, it does not open it to space");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Fallout: rads laid across the whole footprint for half an hour, and ground that burns for a minute.</summary>
    [Test]
    public async Task FalloutCoversTheWholeAreaForHalfAnHour()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = -16; x <= 16; x++)
            {
                for (var y = -16; y <= 16; y++)
                    maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            }

            // A real map does not get shoved out from under the bomb; a one-grid test map would.
            em.System<SharedPhysicsSystem>().SetBodyType(map.Grid.Owner, BodyType.Static);

            var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, charge), 25), "a yield that fits the test map");
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot,
                em.SpawnEntity("ReclamationChargePayloadRadiation", map.GridCoords), null));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            var spots = new List<Vector2>();
            var query = em.AllEntityQueryEnumerator<RadiationSourceComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                spots.Add(em.System<SharedTransformSystem>().GetWorldPosition(xform));
                Assert.That(em.TryGetComponent<TimedDespawnComponent>(uid, out var despawn), "the rads clear on their own");
                Assert.That(despawn!.Lifetime, Is.GreaterThan(1700f), "half an hour of rads (user, 2026-12-27)");
            }

            Assert.Multiple(() =>
            {
                Assert.That(spots, Has.Count.GreaterThan(1), "fallout is laid across the area, not on one tile");
                var furthest = spots.Max(a => spots.Max(b => (a - b).Length()));
                Assert.That(furthest, Is.GreaterThan(FissionChargeSystem.FalloutStep - 1f),
                    "the patches are spread out, not stacked in the middle");
            });

            var ground = em.EntityQuery<BurningGroundComponent>().FirstOrDefault();
            Assert.That(ground, Is.Not.Null, "the ground itself burns for a short while");
            Assert.That(ground!.Radius, Is.GreaterThan(1f), "the hot ground covers the blast");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The fire payload sets the place alight, not just the people standing in it (user, 2026-12-27): burning
    /// ground across the blast, flames you can see, and real spreading fire wherever the room has air to carry it.
    /// </summary>
    [Test]
    public async Task FirePayloadSetsTheGroundAlight()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid victim = default;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var x = -16; x <= 16; x++)
            {
                for (var y = -16; y <= 16; y++)
                    maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            }

            em.System<SharedPhysicsSystem>().SetBodyType(map.Grid.Owner, BodyType.Static);

            victim = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4, 0)));
            var bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(em.System<FissionChargeSystem>().SetTiles((bomb, charge), 25), "a yield that fits the test map");
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(bomb, charge.Slot,
                em.SpawnEntity("ReclamationChargePayloadFire", map.GridCoords), null));
            em.System<Content.Server.Explosion.EntitySystems.TriggerSystem>().Trigger(bomb);
        });
        await pair.RunTicksSync(80);
        await pair.Server.WaitAssertion(() =>
        {
            var spots = new List<Vector2>();
            var transform = em.System<SharedTransformSystem>();
            var flames = em.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (flames.MoveNext(out _, out var meta, out var xform))
            {
                if (meta.EntityPrototype?.ID == "ReclamationFissionFlames")
                    spots.Add(transform.GetWorldPosition(xform));
            }

            Assert.Multiple(() =>
            {
                Assert.That(spots, Has.Count.GreaterThan(1), "there are flames burning across the area");
                var furthest = spots.Max(a => spots.Max(b => (a - b).Length()));
                Assert.That(furthest, Is.GreaterThan(2f), "the flames are spread out, not all on one tile");

                var ground = em.EntityQuery<BurningGroundComponent>().FirstOrDefault();
                Assert.That(ground, Is.Not.Null, "the ground is left burning");
                Assert.That(ground!.Radius, Is.GreaterThan(1f), "the burning covers the blast");
            });

            // The burning ground reaches whoever was standing out there, if the blast left them in one piece.
            var field = em.EntityQueryEnumerator<BurningGroundComponent, TransformComponent>();
            Assert.That(field.MoveNext(out _, out var hot, out var hotXform), "the burning ground is really there");
            if (!em.Deleted(victim))
            {
                var away = (transform.GetWorldPosition(hotXform!) - transform.GetWorldPosition(victim)).Length();
                Assert.That(away, Is.LessThan(hot!.Radius), "the burning ground reaches four tiles out");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Standing in burning ground sets you alight (user, 2026-12-27). Tested on the field by itself: in a real blast
    /// whoever is that close is usually dead already. Fire still needs air to burn, same as everywhere else.
    /// </summary>
    [Test]
    public async Task BurningGroundSetsPeopleAlight()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid victim = default;
        await pair.Server.WaitAssertion(() =>
        {
            // Fire needs air.
            var air = new GasMixture(2500) { Temperature = 293.15f };
            air.AdjustMoles(Gas.Oxygen, 21.8f);
            air.AdjustMoles(Gas.Nitrogen, 82.1f);
            em.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, air);

            victim = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4, 0)));
            var field = em.SpawnEntity("ReclamationFissionFireField", map.GridCoords);
            em.GetComponent<BurningGroundComponent>(field).Radius = 12f;
        });
        await pair.RunTicksSync(80);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.TryGetComponent<Content.Server.Atmos.Components.FlammableComponent>(victim, out var burning),
                "the victim can burn at all");
            Assert.That(burning!.OnFire, "someone standing in burning ground did not catch light");
            Assert.That(burning.FireStacks, Is.GreaterThan(0f), "the ground keeps feeding the fire");
        });
        await pair.CleanReturnAsync();
    }
}
