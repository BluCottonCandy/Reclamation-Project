using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Items;
using Content.Shared.Item;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Content.Server._Misfits.TribalHunt;
using Content.Server.Body.Components;
using Content.Server.Projectiles;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Content.Shared._NC.Trade;
using Content.Server._NC.Trade;
using Content.Shared.Stacks;
using Content.Shared.Mind;
using Content.Server.Roles.Jobs;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Physics.Components;
using Content.Server._ReclamationProject.Pack;
using Content.Server._ReclamationProject.Supplies;
using Content.Shared._Misfits.TribalHunt;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class PackHuntsTest
{
    [Test]
    public async Task TierPopulationsResolveAndNeverCrossAClosedPerimeter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var mobs = pair.Server.ResolveDependency<IPrototypeManager>();
            var observed = new HashSet<string>();
            foreach (var tier in System.Enum.GetValues<PackHuntTier>())
            {
                for (var seed = 0; seed < 200; seed++)
                {
                    var plan = LegendaryCreatureSpawnerSystem.RollPackHunt(tier, seed);
                    Assert.That(plan.Mobs.Length, tier == PackHuntTier.Medium ? Is.InRange(4, 8) :
                        tier == PackHuntTier.Hard ? Is.InRange(2, 3) : Is.InRange(2, 6));
                    foreach (var id in plan.Mobs)
                        if (observed.Add(id))
                            Assert.That(mobs.HasIndex<EntityPrototype>(id), Is.True, id);
                    if (tier == PackHuntTier.Medium)
                        Assert.That(plan.Points, Is.EqualTo(plan.Name == "raiders" ? 0 : 30));
                    if (tier == PackHuntTier.Hard)
                        Assert.That(plan.Mobs.Skip(1), Is.All.EqualTo(plan.Name == "razorclaw" ? "N14MobDeathclaw" : "N14MobMirelurk"));
                }
            }

            var maps = em.System<SharedMapSystem>();
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = 0; x < 97; x++)
                tiles.Add((new Vector2i(x, 0), map.Tile.Tile));
            maps.SetTiles(map.Grid, tiles);
            var caller = em.SpawnEntity("MobHuman", maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(1, 0)));
            var origin = em.System<SharedTransformSystem>().GetMapCoordinates(caller);
            var fence = em.SpawnEntity("N14WallFenceChainMapBoundary", maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(8, 0)));
            var hunt = em.System<LegendaryCreatureSpawnerSystem>();
            foreach (var tier in System.Enum.GetValues<PackHuntTier>())
                Assert.That(hunt.TrySpawnPackHunt(caller, origin, tier, 1, out _), Is.Null, tier.ToString());
            em.DeleteEntity(fence);
            var pit = em.SpawnEntity("FloorChasmEntity", maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, new Vector2i(8, 0)));
            Assert.That(hunt.TrySpawnPackHunt(caller, origin, PackHuntTier.Hard, 1, out _), Is.Null);
            em.DeleteEntity(pit);
            var pack = hunt.TrySpawnPackHunt(caller, origin, PackHuntTier.Hard, 1, out _);
            Assert.That(pack, Has.Count.InRange(2, 3));
            foreach (var target in pack!)
                Assert.That(em.GetComponent<MinorHuntCreatureComponent>(target).TrophyPoints, Is.EqualTo(50));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MagazineFeedsTenFiveUnitArmorPiercingBolts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var gun = em.SpawnEntity("PackRepeatingCrossbow", map.GridCoords);
            var mag = em.SpawnEntity("PackBoltMagazine", map.GridCoords);
            Assert.That(em.System<ItemSlotsSystem>().TryInsert(gun, "gun_magazine", mag, null));
            Assert.That(em.GetComponent<GunComponent>(gun).FireRate, Is.EqualTo(1));
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var victim = em.SpawnEntity("MobHuman", map.GridCoords);
            var armor = em.SpawnEntity("ClothingOuterArmorBulletproof", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(victim, armor, "outerClothing", force: true));
            var solutions = em.System<SharedSolutionContainerSystem>();
            for (var i = 0; i < 10; i++)
            {
                var shot = new TakeAmmoEvent(1, new(), map.GridCoords);
                em.EventBus.RaiseLocalEvent(gun, shot);
                Assert.That(shot.Ammo, Has.Count.EqualTo(1));
                var bolt = shot.Ammo[0].Entity!.Value;
                var projectile = em.GetComponent<ProjectileComponent>(bolt);
                Assert.That(projectile.IgnoreResistances);
                Assert.That((float) projectile.Damage.DamageDict["Piercing"], Is.EqualTo(20));
                Assert.That(em.System<SharedSolutionContainerSystem>().TryGetSolution(bolt, "dart", out var solution));
                Assert.That((float) solution!.Value.Comp.Solution.MaxVolume, Is.EqualTo(5));
                if (i != 0)
                    continue;

                solutions.TryAddReagent(solution.Value, "Water", 3);
                solutions.TryAddReagent(solution.Value, "Sugar", 2);
                var load = new InteractUsingEvent(user, bolt, mag, map.GridCoords);
                em.EventBus.RaiseLocalEvent(mag, load);
                Assert.That(load.Handled);
                var reloaded = new TakeAmmoEvent(1, new(), map.GridCoords);
                em.EventBus.RaiseLocalEvent(gun, reloaded);
                Assert.That(reloaded.Ammo.Single().Entity, Is.EqualTo(bolt));
                projectile.Shooter = user;
                projectile.Weapon = gun;
                var damage = em.GetComponent<DamageableComponent>(victim);
                var before = damage.Damage.DamageDict["Piercing"];
                em.System<ProjectileSystem>().ProjectileCollide((bolt, projectile, em.GetComponent<PhysicsComponent>(bolt)), victim);
                Assert.That((float) (damage.Damage.DamageDict["Piercing"] - before), Is.EqualTo(20));
                Assert.That(solutions.TryGetSolution(victim, em.GetComponent<BloodstreamComponent>(victim).ChemicalSolutionName, out var blood));
                Assert.That((float) blood!.Value.Comp.Solution.GetTotalPrototypeQuantity("Water"), Is.EqualTo(3));
                Assert.That((float) blood.Value.Comp.Solution.GetTotalPrototypeQuantity("Sugar"), Is.EqualTo(2));
            }
            var emptyShot = new TakeAmmoEvent(1, new(), map.GridCoords);
            em.EventBus.RaiseLocalEvent(gun, emptyShot);
            Assert.That(emptyShot.Ammo, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CrossbowWieldCounterAndVisibleBolt()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var client = pair.Client.EntMan;
        EntityUid gun = default, target = default, user = default, bolt = default;
        NetEntity gunNet = default, boltNet = default, wielderNet = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            wielderNet = server.GetNetEntity(user);
            target = server.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0, 4)));
            gun = server.SpawnEntity("PackRepeatingCrossbow", map.GridCoords);
            gunNet = server.GetNetEntity(gun);
            var magazine = server.SpawnEntity("PackBoltMagazine", map.GridCoords);
            Assert.That(server.System<ItemSlotsSystem>().TryInsert(gun, "gun_magazine", magazine, null));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, gun));
            var wieldable = server.GetComponent<WieldableComponent>(gun);
            Assert.That(server.System<WieldableSystem>().TryWield(gun, wieldable, user));
            Assert.That(server.GetComponent<ItemComponent>(gun).HeldPrefix, Is.EqualTo("loaded-wielded"));
        });
        await pair.RunTicksSync(10);

        static IEnumerable<string> Labels(Control control)
        {
            if (control is Label label)
                yield return label.Text;
            foreach (var child in control.Children)
                foreach (var text in Labels(child))
                    yield return text;
        }

        var hud = new ItemStatusCollectMessage();
        void CheckCounter(string expected)
        {
            if (hud.Controls.Count == 0)
                client.EventBus.RaiseLocalEvent(client.GetEntity(gunNet), hud);

            // Keep the very same control open while firing and ejecting.
            Assert.That(hud.Controls.SelectMany(Labels), Does.Contain(expected));
        }

        string readyLayer = string.Empty;
        await pair.Client.WaitAssertion(() =>
        {
            CheckCounter("10/10");
            var holder = client.GetEntity(wielderNet);
            var sprite = client.GetComponent<SpriteComponent>(holder);
            var sprites = client.System<SpriteSystem>();
            readyLayer = new[] { "loaded-wielded-inhand-left", "loaded-wielded-inhand-right" }
                .Single(key => sprites.LayerMapTryGet((holder, sprite), key, out _, false));
            Assert.That(sprites.LayerMapTryGet((holder, sprite), readyLayer, out var front, false));
            Assert.That(sprites.LayerMapTryGet((holder, sprite), readyLayer + "-behind", out var rear, false));
            Assert.That(rear, Is.LessThan(front));
            Assert.That(sprites.LayerGetRsiState((holder, sprite), rear).Name, Is.EqualTo(readyLayer + "-behind"));
            Assert.That(sprites.LayerGetEffectiveRsi((holder, sprite), front)!.Path.ToString(),
                Does.EndWith("Pack/repeating_crossbow_held.rsi"));
        });
        await pair.Server.WaitAssertion(() =>
        {
            var shot = new TakeAmmoEvent(1, new(), map.GridCoords.Offset(new Vector2(1, 0)));
            server.EventBus.RaiseLocalEvent(gun, shot);
            bolt = shot.Ammo.Single().Entity!.Value;
            boltNet = server.GetNetEntity(bolt);
            // Slow this shot so the client has time to observe it in flight.
            server.System<Content.Server.Weapons.Ranged.Systems.GunSystem>()
                .ShootProjectile(bolt, Vector2.UnitX, Vector2.Zero, gun, user, 1f);
        });
        await pair.RunTicksSync(8);
        void CheckVisibleBolt()
        {
            var sprite = client.GetComponent<SpriteComponent>(client.GetEntity(boltNet));
            Assert.That(sprite.Visible && sprite[0].Visible && !sprite.ContainerOccluded, Is.True);
            Assert.That(client.System<SpriteSystem>().LayerGetRsiState((client.GetEntity(boltNet), sprite), 0).Name, Is.EqualTo("bolt"));
            Assert.That(sprite.DrawDepth, Is.GreaterThan((int) Content.Shared.DrawDepth.DrawDepth.Mobs));
        }
        await pair.Client.WaitAssertion(() =>
        {
            CheckCounter("9/10");
            CheckVisibleBolt();
        });
        await pair.Server.WaitAssertion(() =>
        {
            server.System<ProjectileSystem>().ProjectileCollide(
                (bolt, server.GetComponent<ProjectileComponent>(bolt), server.GetComponent<PhysicsComponent>(bolt)), target);
            Assert.That(server.GetComponent<EmbeddableProjectileComponent>(bolt).Target, Is.EqualTo(target));
            Assert.That(server.System<ItemSlotsSystem>().TryEject(gun, "gun_magazine", null, out _));
            Assert.That(server.System<WieldableSystem>().TryUnwield(gun, server.GetComponent<WieldableComponent>(gun), user));
        });
        await pair.RunTicksSync(8);
        await pair.Client.WaitAssertion(() =>
        {
            CheckCounter("0");
            var holder = client.GetEntity(wielderNet);
            var sprite = client.GetComponent<SpriteComponent>(holder);
            var sprites = client.System<SpriteSystem>();
            Assert.That(sprites.LayerMapTryGet((holder, sprite), readyLayer, out _, false), Is.False);
            Assert.That(sprites.LayerMapTryGet((holder, sprite), readyLayer + "-behind", out _, false), Is.False);
            CheckVisibleBolt();
            Assert.That(client.GetComponent<EmbeddableProjectileComponent>(client.GetEntity(boltNet)).Target, Is.Not.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ButcheringHuntedGhoulsTagsTheirMeat()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var knife = em.SpawnEntity("CombatKnife", map.GridCoords);
            var prey = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords);
            em.EnsureComponent<MinorHuntCreatureComponent>(prey).TrophyPoints = 30;
            em.System<MobStateSystem>().ChangeMobState(prey, MobState.Dead);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, knife));
            var cut = new AfterInteractEvent(hunter, knife, prey, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(knife, cut);
            Assert.That(cut.Handled);
        });
        await pair.RunSeconds(12);
        await pair.Server.WaitAssertion(() =>
        {
            var items = em.EntityQueryEnumerator<PackHuntTrophyComponent, MetaDataComponent>();
            var meats = 0;
            while (items.MoveNext(out _, out var value, out var meta))
            {
                if (meta.EntityPrototype?.ID != "N14FoodMeatRadRaw")
                    continue;
                Assert.That(value.Points, Is.EqualTo(30));
                meats++;
            }
            Assert.That(meats, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ReclamationSupplyPackMedicalandfood", "N14Bandage", 15)]
    [TestCase("MilitiaDepotMedicine", "N14CleanGauze10", 10)]
    public async Task VendorDispensesOneFullBandageStack(string category, string product, int expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var listing = prototypes.Index<StoreCategoryStructuredPrototype>(category).Entries.Single(e => e.Proto == product);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(listing.Amount, Is.EqualTo(expected));
            Assert.That(em.System<NcStoreLogicSystem>().TrySpawnProductUnits(product, user, listing.Amount), Is.EqualTo(expected));
            var stacks = em.EntityQueryEnumerator<StackComponent, MetaDataComponent>();
            var delivered = 0;
            while (stacks.MoveNext(out _, out var stack, out var meta))
            {
                if (meta.EntityPrototype?.ID != product)
                    continue;
                Assert.That(stack.Count, Is.EqualTo(expected));
                delivered++;
            }
            Assert.That(delivered, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PackPaysTheExactTierForHeldMeatAndRejectsOrgans()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var vendor = em.SpawnEntity("ReclamationSupplyPackVendor", map.GridCoords);
            var hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null, "Pack hunter");
            em.System<JobSystem>().MindAddJob(mind, "PackBeastTamer");
            minds.TransferTo(mind, hunter);
            var trophies = em.System<PackHuntTrophySystem>();
            var supplies = em.System<FactionSupplySystem>();
            const string currency = "Supply points: Pack";
            foreach (var points in new[] { 10, 30, 50 })
            {
                var meat = em.SpawnEntity("N14FoodMeatRadRaw", map.GridCoords);
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, meat));
                Assert.That(trophies.TrySell(vendor, hunter, currency, points), Is.False);
                trophies.MarkItem(meat, points);
                var before = supplies.Balance(currency);
                Assert.That(trophies.TrySell(vendor, hunter, currency, points));
                Assert.That(supplies.Balance(currency), Is.EqualTo(before + points));
                Assert.That(em.EntityExists(meat), Is.False);
            }
            var organ = em.SpawnEntity("OrganHumanHeart", map.GridCoords);
            trophies.MarkItem(organ, 50);
            Assert.That(em.HasComponent<PackHuntTrophyComponent>(organ), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
