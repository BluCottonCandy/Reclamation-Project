#nullable enable
using Content.Client._ReclamationProject.Cryptids;
using System.Numerics;
using Content.Server._ReclamationProject.Cryptids;
using Content.Shared.Explosion;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Content.Server.NPC.HTN;
using Content.Server.Store.Systems;
using Content.Shared.Store.Components;
using Content.Shared.StoreDiscount.Components;
using Content.Shared.Nutrition.Components;
using Content.Server._ReclamationProject.Mobs;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Movement.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Server.Station.Systems;
using Content.Shared._ReclamationProject.Cryptids;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.PDA;
using Content.Shared.Access.Components;
using System.Linq;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class CryptidHunterTests
{
    [Test]
    public async Task UndertakerChecksEachTargetAndSpecimenBagAcceptsGeneralItems()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var hunter = Spawn("MobHuman");
            var quarry = Spawn("ReclamationCryptidSalem");
            var rifle = Spawn("CryptidUndertaker");
            var slots = em.System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            var magazine = slots.GetItemOrNull(rifle, "gun_magazine")!.Value;
            var round = slots.GetItemOrNull(rifle, "gun_chamber")!.Value;
            var box = em.GetComponent<BallisticAmmoProviderComponent>(Spawn("CryptidUndertakerBox"));
            Assert.That(box.Capacity, Is.EqualTo(30));
            Assert.That(box.Proto?.Id, Is.EqualTo("CryptidUndertakerCartridge"));
            Assert.That(em.GetComponent<BallisticAmmoProviderComponent>(magazine).Proto, Is.EqualTo(box.Proto));
            var bullet = Spawn(em.GetComponent<CartridgeAmmoComponent>(round).Prototype.Id);
            var projectile = em.GetComponent<ProjectileComponent>(bullet);
            projectile.Weapon = rifle;
            Assert.That((float) projectile.Damage.GetTotal(), Is.EqualTo(50f));
            foreach (var target in new[] { hunter, quarry, Spawn("N14MobDeathclaw"), hunter })
            {
                var hit = new ProjectileHitEvent(projectile.Damage, target, hunter);
                em.EventBus.RaiseLocalEvent(bullet, ref hit);
                Assert.That(projectile.IgnoreResistances, Is.EqualTo(target == quarry));
                var damage = new BeforeDamageChangedEvent(projectile.Damage, hunter, DamageSource: bullet);
                em.EventBus.RaiseLocalEvent(target, ref damage);
                Assert.That((float) damage.Damage.GetTotal(), Is.EqualTo(target == quarry ? 200f : 50f));
            }

            var bag = Spawn("CryptidSpecimenSatchel");
            Assert.That(em.System<InventorySystem>().TryEquip(hunter, bag, "belt", silent: true), Is.False);
            var storage = em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            foreach (var item in new[] { "N14FoodMeatRadRaw", "CryptidGatorHide", "CryptidHunterGauze" })
                Assert.That(storage.CanInsert(bag, Spawn(item), out _), Is.True, item);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterMedicalSuppliesHaveDistinctEffects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        EntityUid hunter = default;
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var solutions = em.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(Spawn("CryptidLastRites"), "pen", out _, out var pen), Is.True);
            Assert.That(pen!.Contents, Has.Count.EqualTo(1));
            Assert.That((float) pen.GetTotalPrototypeQuantity("Epinephrine"), Is.EqualTo(12f));
            Assert.That(em.System<Content.Server.Stack.StackSystem>().GetCount(Spawn("CryptidHunterBlood")), Is.EqualTo(10));

            hunter = Spawn("MobHuman");
            var dose = Spawn("CryptidDeadmansResolve");
            var injector = em.GetComponent<Content.Shared.Chemistry.Components.HyposprayComponent>(dose);
            Assert.That(solutions.TryGetSolution(dose, "pen", out _, out var contents), Is.True);
            Assert.That((float) contents!.GetTotalPrototypeQuantity("DeadmansResolve"), Is.EqualTo(20f));
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, dose), Is.True);
            var spray = em.System<Content.Server.Chemistry.EntitySystems.HypospraySystem>();
            Assert.That(spray.TryDoInject((dose, injector), hunter, hunter), Is.True);
            Assert.That((float) contents.Volume, Is.Zero);
        });
        await pair.RunTicksSync(180);
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            Assert.That(em.HasComponent<DeadmansResolveComponent>(hunter), Is.True);
            var stun = em.System<Content.Shared.Stunnable.SharedStunSystem>();
            Assert.That(stun.TryKnockdown(hunter, System.TimeSpan.FromSeconds(1), true), Is.False);
            var stamina = em.GetComponent<Content.Shared.Damage.Components.StaminaComponent>(hunter);
            em.System<StaminaSystem>().TakeStaminaDamage(hunter, 500f);
            Assert.That(stamina.StaminaDamage, Is.GreaterThan(0f).And.LessThan(stamina.CritThreshold));
            Assert.That(stamina.Critical, Is.False);
            var status = em.System<Content.Shared.StatusEffect.StatusEffectsSystem>();
            Assert.That(status.TryRemoveStatusEffect(hunter, "DeadmansResolve"), Is.True);
            Assert.That(stun.TryKnockdown(hunter, System.TimeSpan.FromSeconds(1), true), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TentUsesCanvasAndBedroll()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var maps = em.System<SharedMapSystem>();
            for (var x = -1; x <= 2; x++)
            for (var y = 0; y <= 3; y++)
                maps.SetTile(map.Grid, new EntityCoordinates(map.Grid, x, y), map.Tile.Tile);

            var tent = em.SpawnEntity("CryptidTent", map.GridCoords);
            var parts = em.GetComponent<Content.Server._ReclamationProject.Minutemen.SettlementCabinComponent>(tent).Pieces;
            string? Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
            Assert.That(parts.Keys.Count(uid => Id(uid) == "N14WallTent"), Is.EqualTo(11));
            var roll = parts.Keys.Single(uid => Id(uid) == "CryptidTentBedroll");
            Assert.That(em.GetComponent<TransformComponent>(roll).Anchored, Is.True);
            Assert.That(parts.Keys.Count(uid => Id(uid) == "MilitiaCabinRoof"), Is.EqualTo(4));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0, 3000)]
    [TestCase(1, 4000)]
    public async Task JournalRequiresThreeSignsAndAlwaysSpawnsSwanForASwanTrail(int guess, int expectedHp)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var maps = em.System<SharedMapSystem>();
            for (var x = -85; x <= 85; x++)
            for (var y = -85; y <= 85; y++)
                maps.SetTile(map.Grid, new EntityCoordinates(map.Grid.Owner, x, y), map.Tile.Tile);

            var job = pair.Server.ResolveDependency<IPrototypeManager>().Index<JobPrototype>("CryptidHunter");
            var hunt = em.System<CryptidHuntSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var hunter = Spawn("MobHuman");
            var partner = Spawn("MobHuman");
            var stranger = Spawn("MobHuman");
            foreach (var member in new[] { hunter, partner })
            {
                foreach (var special in job.Special)
                    special.AfterEquip(member);
                var call = new Content.Shared.Store.CallCryptidHuntEvent { Performer = member };
                em.EventBus.RaiseLocalEvent(member, call);
            }

            var sites = em.System<Content.Server._Misfits.TribalHunt.LegendaryCreatureSpawnerSystem>()
                .FindTrailSites(new MapCoordinates(map.MapCoords.Position + new Vector2(1000f, 1000f), map.MapCoords.MapId));
            Assert.That(sites, Has.Count.EqualTo(3));
            Assert.That(sites, Is.Unique);
            hunt.BeginTrail(sites, 0);
            Assert.That(hunt.BossDeadline, Is.Null);
            var signs = hunt.Clues.ToArray();
            var book = Spawn("CryptidBestiary");
            var id = hunt.ReadJournal(hunter).Hunt;
            Assert.That(hunt.Document(stranger, signs[0]), Is.False);
            var use = new InteractUsingEvent(hunter, book, signs[0], sites[0]);
            em.EventBus.RaiseLocalEvent(signs[0], use);
            Assert.That(use.Handled, Is.True);
            Assert.That(hunt.Document(partner, signs[0]), Is.False);
            Assert.That(hunt.Document(partner, signs[1]), Is.True);
            Assert.That(hunt.Guess(hunter, id, guess), Is.False);
            Assert.That(hunt.Target, Is.Null);
            Assert.That(hunt.Document(hunter, signs[2]), Is.True);
            Assert.That(hunt.Clues, Is.Empty);
            Assert.That(hunt.ReadJournal(partner).Notes, Has.Length.EqualTo(3));
            Assert.That(hunt.ReadJournal(partner).CanGuess, Is.True);
            Assert.That(hunt.Guess(stranger, id, guess), Is.False);
            Assert.That(hunt.Guess(partner, id - 1, guess), Is.False);
            Assert.That(hunt.BossDeadline, Is.Null);
            var spawnTime = pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
            Assert.That(hunt.Guess(partner, id, guess), Is.True);
            Assert.That(hunt.BossDeadline, Is.EqualTo(spawnTime + System.TimeSpan.FromMinutes(8)));
            Assert.That(hunt.Guess(hunter, id, guess), Is.False);
            var leader = hunt.Target!.Value;
            var markers = hunt.LivingTargets().ToArray();
            Assert.That(markers, Has.Length.EqualTo(3));
            Assert.That(markers, Is.Unique);
            Assert.That(markers, Does.Contain(leader));
            Assert.That(em.GetComponent<MetaDataComponent>(leader).EntityPrototype!.ID, Is.EqualTo("ReclamationCryptidSwan"));
            Assert.That((float) em.System<MobThresholdSystem>().GetThresholdForState(leader, MobState.Dead),
                Is.EqualTo((float) expectedHp));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ClearTilesOutsideHuntAreaCannotBeUsedAsFallback()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var maps = em.System<SharedMapSystem>();
            var spawner = em.System<Content.Server._Misfits.TribalHunt.LegendaryCreatureSpawnerSystem>();
            for (var x = 400; x <= 410; x++)
            for (var y = -5; y <= 5; y++)
                maps.SetTile(map.Grid, new EntityCoordinates(map.Grid.Owner, x, y), map.Tile.Tile);

            Assert.That(spawner.FindTrailSites(map.MapCoords).Count, Is.LessThan(3));
            Assert.That(spawner.TrySpawnCryptid("Swan", map.MapCoords), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0, 0, true)]
    [TestCase(315, -220, true)]
    [TestCase(200, -220, false)]
    [TestCase(0, 205, false)]
    [TestCase(-185, 0, false)]
    [TestCase(320, 0, false)]
    [TestCase(0, -205, false)]
    public void HuntBoundaryFollowsWendover(int x, int y, bool expected)
    {
        Assert.That(Content.Server._Misfits.TribalHunt.LegendaryCreatureSpawnerSystem
            .InsideHuntArea(new Vector2(x, y)), Is.EqualTo(expected));
    }

    [Test]
    public async Task EveryHuntSpawnsTwoSmallerCompanions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var spawner = em.System<Content.Server._Misfits.TribalHunt.LegendaryCreatureSpawnerSystem>();
            var maps = em.System<SharedMapSystem>();
            var thresholds = em.System<MobThresholdSystem>();
            Assert.That(spawner.TrySpawnCryptidGroup("Mythic", map.MapCoords), Is.Null);
            for (var x = -5; x <= 5; x++)
            for (var y = -5; y <= 5; y++)
                maps.SetTile(map.Grid, new EntityCoordinates(map.Grid.Owner, x, y), map.Tile.Tile);

            foreach (var suffix in CryptidHuntSystem.Pool)
            {
                var group = spawner.TrySpawnCryptidGroup(suffix, map.MapCoords);
                Assert.That(group, Is.Not.Null, suffix);
                var (leader, first, second) = group!.Value;
                Assert.That(em.GetComponent<MetaDataComponent>(leader).EntityPrototype!.ID, Is.EqualTo("ReclamationCryptid" + suffix));
                var species = suffix is "Mythic" or "Salem" or "Razorclaw" ? "Deathclaw" : suffix;
                var hp = species switch
                {
                    "Swan" => 400,
                    "Deathclaw" => 250,
                    "Queen" => 500,
                    "Maypole" => 750,
                    "Wendigo" => 50,
                    "Zetan" => 1000,
                    "GrandchesterEcho" => 1200,
                    _ => 2000,
                };
                var members = new[] { leader, first, second };
                var fixtureSystem = em.System<Robust.Shared.Physics.Systems.FixtureSystem>();
                foreach (var member in members)
                {
                    var hitbox = em.GetComponent<CryptidHitboxComponent>(member);
                    var fixture = fixtureSystem.GetFixtureOrNull(member,
                        Content.Shared.Weapons.Melee.SharedMeleeWeaponSystem.CryptidFixture);
                    Assert.That(fixture, Is.Not.Null, suffix);
                    Assert.That(fixture!.Hard, Is.True, suffix);
                    Assert.That(fixture.CollisionMask, Is.Zero, suffix);
                    Assert.That(fixture.CollisionLayer, Is.EqualTo((int) Content.Shared.Physics.CollisionGroup.MobLayer), suffix);
                    Assert.That(fixture.Density, Is.Zero, suffix);
                    var circle = (Robust.Shared.Physics.Collision.Shapes.PhysShapeCircle) fixture.Shape;
                    Assert.That(circle.Radius, Is.EqualTo(hitbox.Radius), suffix);
                    Assert.That(circle.Radius, Is.GreaterThan(0.35f), suffix);
                    if (member != leader)
                        Assert.That(circle.Radius, Is.LessThan(em.GetComponent<CryptidHitboxComponent>(leader).Radius), suffix);
                }
                var factions = em.System<NpcFactionSystem>();
                foreach (var source in members)
                foreach (var other in members)
                {
                    if (source != other)
                        Assert.That(factions.IsIgnored(source, other), Is.True, suffix);
                }
                Assert.That(members.Select(id => em.GetComponent<TransformComponent>(id).LocalPosition), Is.Unique);
                foreach (var escort in new[] { first, second })
                {
                    Assert.That(em.GetComponent<MetaDataComponent>(escort).EntityPrototype!.ID, Is.EqualTo("CryptidCompanion" + species));
                    Assert.That((float) thresholds.GetThresholdForState(escort, MobState.Dead), Is.EqualTo((float) hp), suffix);
                    Assert.That(em.HasComponent<CryptidQuarryComponent>(escort), Is.True);
                    Assert.That(em.HasComponent<HTNComponent>(escort), Is.True, suffix);
                }
                foreach (var member in members)
                    em.DeleteEntity(member);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ReclamationCryptidZetan")]
    [TestCase("CryptidCompanionZetan")]
    public async Task ZetanPowerStaysWithVisitorAndBlasterCanBeSold(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var visitor = em.SpawnEntity(prototype, map.GridCoords);
            var hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryGetActiveItem(visitor, out var item), Is.True);
            var gun = item!.Value;
            var cell = em.GetComponent<Content.Server.Power.Components.BatteryComponent>(gun);
            var battery = em.System<Content.Server.Power.EntitySystems.BatterySystem>();
            void Fire(EntityUid user)
            {
                battery.UseCharge(gun, 62.5f);
                var shot = new GunShotEvent(user, new());
                em.EventBus.RaiseLocalEvent(gun, ref shot);
            }

            for (var i = 0; i < 32; i++)
                Fire(visitor);
            Assert.That(cell.CurrentCharge, Is.EqualTo(cell.MaxCharge));
            em.System<MobStateSystem>().ChangeMobState(visitor, MobState.Dead);
            if (hands.IsHolding(visitor, gun))
                hands.TryDrop(visitor, gun, checkActionBlocker: false, doDropInteraction: false);
            Assert.That(hands.TryPickupAnyHand(hunter, gun), Is.True);
            var remaining = cell.CurrentCharge;
            Fire(hunter);
            Assert.That(cell.CurrentCharge, Is.EqualTo(remaining - 62.5f));
            var trade = em.System<HunterUplinkSystem>();
            trade.Issue(hunter);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(em.GetNetEntity(gun)), Is.True);
            Assert.That(trade.Sell(hunter, gun), Is.True);
            Assert.That((float) trade.GetOffers(hunter).Points, Is.EqualTo(145f));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("IngotSilver1", 1, false)]
    [TestCase("IngotSilver", 4, true)]
    public async Task HunterExchangePaysFifteenPerSilverBar(string prototype, int bars, bool sellAll)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var guild = em.System<HunterUplinkSystem>();
            var hands = em.System<SharedHandsSystem>();
            var stacks = em.System<Content.Server.Stack.StackSystem>();
            var hunter = Spawn("MobHuman");
            guild.Issue(hunter);
            var before = (float) guild.GetOffers(hunter).Points;
            var silver = Spawn(prototype);
            var gold = Spawn("IngotGold1");
            Assert.That(guild.Sell(hunter, silver), Is.False);
            Assert.That(hands.TryPickupAnyHand(hunter, silver), Is.True);
            Assert.That(hands.TryPickupAnyHand(hunter, gold), Is.True);
            Assert.That(guild.GetOffers(hunter).Items.Count, Is.EqualTo(1));
            stacks.SetCount(silver, bars);
            Assert.That(sellAll ? guild.SellAll(hunter) : guild.Sell(hunter, silver), Is.True);
            Assert.That(guild.SellAll(hunter), Is.False);
            Assert.That(guild.GetOffers(hunter).Items, Is.Empty);
            Assert.That((float) guild.GetOffers(hunter).Points, Is.EqualTo(before + 15 * bars));
            Assert.That(hands.IsHolding(hunter, gold), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterSellAllChecksPossessionAndPaysOnce()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var guild = em.System<HunterUplinkSystem>();
            var hands = em.System<SharedHandsSystem>();
            var hunter = Spawn("MobHuman");
            var other = Spawn("MobHuman");
            guild.Issue(hunter);
            guild.Issue(other);
            var kit = Spawn("CryptidDeputyKit");
            var contents = em.GetComponent<StorageComponent>(kit).Container.ContainedEntities;
            var trophy = contents.First(id => em.GetComponent<MetaDataComponent>(id).EntityPrototype!.ID == "CryptidDeputyHat");
            var meat = Spawn("N14FoodMeatRadRaw");
            var ground = Spawn("N14FoodMeatRadRaw");
            var drops = new QuarryButcheredEvent(new[] { trophy, meat, ground });
            em.EventBus.RaiseLocalEvent(Spawn("ReclamationCryptidSalem"), ref drops);
            Assert.That(hands.TryPickupAnyHand(hunter, kit), Is.True);
            Assert.That(hands.TryPickupAnyHand(hunter, meat), Is.True);
            var expected = 120 + em.GetComponent<HunterBountyComponent>(trophy).Value
                + em.GetComponent<HunterBountyComponent>(meat).Value;
            Assert.That(guild.GetOffers(hunter).Items.Count, Is.EqualTo(2));
            Assert.That(guild.SellAll(other), Is.False);
            Assert.That(guild.SellAll(hunter), Is.True);
            Assert.That(guild.SellAll(hunter), Is.False);
            Assert.That(guild.GetOffers(hunter).Items, Is.Empty);
            Assert.That((float) guild.GetOffers(hunter).Points, Is.EqualTo((float) expected));
            Assert.That(em.GetComponent<HunterBountyComponent>(ground).Units, Is.Positive);
            Assert.That(hands.IsHolding(hunter, kit), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterSellMenuShowsHeldOffers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        EntityUid implant = default;
        await pair.Server.WaitPost(() => implant = pair.Server.EntMan.SpawnAtPosition("HunterUplinkImplant", map.GridCoords));
        await pair.RunTicksSync(5);
        var owner = pair.ToClientUid(implant);
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var sprites = client.System<Robust.Client.GameObjects.SpriteSystem>();
            foreach (var id in new[] { "CryptidSilverSpread", "CryptidSilverPellet" })
            {
                var pellet = client.SpawnEntity(id, MapCoordinates.Nullspace);
                Assert.That(sprites.TryGetLayer(pellet, 0, out var layer, true), Is.True, id);
                Assert.That(layer!.State.ToString(), Is.EqualTo("pellet"), id);
                client.DeleteEntity(pellet);
            }

            // Opening the menu directly skips the engine close flag.
            var windows = pair.Client.ResolveDependency<Robust.Client.UserInterface.IUserInterfaceManager>().WindowRoot;
            var open = typeof(Content.Client.Store.Ui.StoreBoundUserInterface).GetMethod("Open",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var bound = new Content.Client.Store.Ui.StoreBoundUserInterface(owner, Content.Shared.Store.StoreUiKey.Key);
                open.Invoke(bound, null);
                Assert.That(bound.IsOpened, Is.True);
                windows.Children.OfType<Content.Client.Store.Ui.StoreMenu>().Single().Close();
                Assert.That(bound.IsOpened, Is.False);
            }

            var menu = new Content.Client.Store.Ui.StoreMenu();
            menu.UpdateBalance(new() { ["HunterPoint"] = 0 });
            menu.PopulateStoreCategoryButtons(new());
            Assert.That(menu.CurrentCategory, Is.EqualTo("HunterSell"));
            menu.OpenCentered();
            menu.UpdateListing();
            menu.SetTradeOffers(new Content.Shared.Store.HunterTradeOffers
            {
                Points = 5,
                Items = { [new NetEntity(1)] = "Sell trophy" },
            });
            Assert.That((float) menu.Balance["HunterPoint"], Is.EqualTo(5f));
            var controls = new System.Collections.Generic.Stack<Robust.Client.UserInterface.Control>();
            controls.Push(menu);
            var found = false;
            var foundSellAll = false;
            while (controls.TryPop(out var control))
            {
                if (control is Robust.Client.UserInterface.Controls.Button { Text: "Sell trophy" })
                    found = true;
                if (control is Robust.Client.UserInterface.Controls.Button { Text: "Sell All", Disabled: false })
                    foundSellAll = true;
                foreach (var child in control.Children)
                    controls.Push(child);
            }
            menu.Close();
            Assert.That(found, Is.True);
            Assert.That(foundSellAll, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CommonwealthCryptidsTargetEveryFaction()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var factions = em.System<NpcFactionSystem>();
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(CryptidHuntSystem.Pool, Is.Unique);
            Assert.That(CryptidHuntSystem.Pool, Is.SupersetOf(new[]
            {
                "Swan", "Salem", "Mythic", "Queen", "Zetan", "Razorclaw", "Maypole", "Wendigo",
                "Gatorclaw", "BloodwormQueen", "NukalurkQueen", "GrandchesterEcho",
            }));
            foreach (var suffix in CryptidHuntSystem.Pool)
            {
                var mob = em.SpawnEntity("ReclamationCryptid" + suffix, map.GridCoords);
                Assert.That((float) em.System<MobThresholdSystem>().GetThresholdForState(mob, MobState.Dead),
                    Is.EqualTo(suffix switch { "Mythic" => 6000f, "Zetan" => 2000f, "GrandchesterEcho" => 2400f, _ => 4000f }), suffix);
                var hp = (float) em.System<MobThresholdSystem>().GetThresholdForState(mob, MobState.Dead);
                if (suffix != "Mythic")
                    Assert.That(hp, Is.LessThan(6000f), suffix);
                var mobility = em.GetComponent<MovementSpeedModifierComponent>(mob);
                var healthySprint = mobility.CurrentSprintSpeed;
                var healthyWalk = mobility.CurrentWalkSpeed;
                var speed = new Content.Shared.Movement.Systems.RefreshMovementSpeedModifiersEvent();
                speed.ModifySpeed(0.5f, 0.5f);
                em.EventBus.RaiseLocalEvent(mob, speed);
                Assert.That(speed.WalkSpeedModifier, Is.GreaterThanOrEqualTo(1f), suffix);
                Assert.That(speed.SprintSpeedModifier, Is.GreaterThanOrEqualTo(1f), suffix);
                var multiplier = suffix is "Swan" or "Salem" or "Razorclaw" or "Mythic" ? 2 : 1;
                Assert.That(em.GetComponent<CryptidQuarryComponent>(mob).BountyMultiplier, Is.EqualTo(multiplier), suffix);
                Assert.That(em.HasComponent<HTNComponent>(mob), Is.True, suffix);
                Assert.That(em.GetComponent<ButcherableComponent>(mob).SpawnedEntities, Is.Not.Empty, suffix);
                if (suffix is "Razorclaw" or "Mythic")
                {
                    var brood = em.GetComponent<ButcherableComponent>(mob).SpawnedEntities;
                    Assert.That(brood.Any(drop => drop.PrototypeId?.Id == "CryptidBabyDeathclaw"), Is.True, suffix);
                    Assert.That(brood.Any(drop => drop.PrototypeId?.Id == "ReclamationMobBabyDeathclaw"), Is.False, suffix);
                    var hatchling = em.SpawnEntity("CryptidBabyDeathclaw", map.GridCoords);
                    Assert.That(em.HasComponent<CryptidQuarryComponent>(hatchling), Is.True);
                    Assert.That(em.HasComponent<CryptidHitboxComponent>(hatchling), Is.True);
                    em.DeleteEntity(hatchling);
                }
                var trophy = suffix switch
                {
                    "Gatorclaw" => "CryptidGatorHide",
                    "BloodwormQueen" => "CryptidBloodwormFang",
                    "NukalurkQueen" => "CryptidNukalurkShell",
                    "GrandchesterEcho" => "CryptidFrostedResidue",
                    _ => null,
                };
                if (trophy != null)
                {
                    var loot = em.GetComponent<ButcherableComponent>(mob).SpawnedEntities;
                    Assert.That(loot.Any(drop => drop.PrototypeId?.Id == trophy), Is.True, suffix);
                    var specimen = em.SpawnEntity(trophy, map.GridCoords);
                    var batch = new QuarryButcheredEvent(new[] { specimen });
                    em.EventBus.RaiseLocalEvent(mob, ref batch);
                    Assert.That(em.GetComponent<HunterBountyComponent>(specimen).Value, Is.EqualTo(25), suffix);
                    em.DeleteEntity(specimen);
                }

                if (suffix == "Zetan")
                {
                    var beam = prototypes.Index<HitscanPrototype>("CommonwealthZetanBeam").Damage!.DamageDict;
                    Assert.That((float) beam["Heat"], Is.EqualTo(12.5f));
                    Assert.That((float) beam["Caustic"], Is.EqualTo(2.5f));
                    var scout = em.SpawnEntity("CryptidCompanionZetan", map.GridCoords);
                    Assert.That(factions.IsIgnored(mob, scout), Is.True);
                    Assert.That(factions.IsIgnored(scout, mob), Is.True);
                    Assert.That(em.System<CryptidHitboxSystem>().AreAllies(mob, scout), Is.True);
                    Assert.That(em.System<CryptidHitboxSystem>().AreAllies(mob, target), Is.False);
                    Assert.That(beam.ContainsKey("Structural"), Is.False);
                    var inventory = em.System<InventorySystem>();
                    Assert.That(inventory.TryGetSlotEntity(mob, "head", out var head), Is.True);
                    Assert.That(inventory.TryGetSlotEntity(mob, "outerClothing", out var suit), Is.True);
                    Assert.That(em.GetComponent<MetaDataComponent>(head!.Value).EntityPrototype!.ID, Is.EqualTo("ClothingHeadHelmetEVA"));
                    Assert.That(em.GetComponent<MetaDataComponent>(suit!.Value).EntityPrototype!.ID, Is.EqualTo("ClothingOuterHardsuitEVA"));
                    Assert.That(em.System<SharedHandsSystem>().TryGetActiveItem(mob, out var held), Is.True);
                    Assert.That(em.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype!.ID, Is.EqualTo("CommonwealthZetanBlaster"));
                }
                else
                {
                    var attack = em.GetComponent<MeleeWeaponComponent>(mob);
                    Assert.That(attack.Damage.DamageDict.ContainsKey("Structural"), Is.False, suffix);
                }

                if (suffix == "Mythic")
                {
                    Assert.That((float) em.System<MobThresholdSystem>().GetThresholdForState(mob, MobState.Dead), Is.EqualTo(6000f));
                    var movement = em.GetComponent<MovementSpeedModifierComponent>(mob);
                    var normal = movement.CurrentSprintSpeed;
                    var charge = em.GetComponent<MirelurkQueenChargeComponent>(mob);
                    var claws = em.GetComponent<MeleeWeaponComponent>(mob);
                    void CheckAttack(float bluntDamage, float slashDamage, float impact)
                    {
                        Assert.That((float) claws.Damage.DamageDict["Blunt"], Is.EqualTo(bluntDamage));
                        Assert.That((float) claws.Damage.DamageDict["Slash"], Is.EqualTo(slashDamage));
                        Assert.That((float) charge.ImpactDamage!.DamageDict["Slash"], Is.EqualTo(impact));
                    }

                    CheckAttack(5, 20, 50);
                    var damage = em.System<DamageableSystem>();
                    var blunt = prototypes.Index<DamageTypePrototype>("Blunt");
                    damage.TryChangeDamage(mob, new DamageSpecifier(blunt, 5998));
                    Assert.That(charge.Enraged, Is.False);
                    damage.TryChangeDamage(mob, new DamageSpecifier(blunt, 2));
                    Assert.That(charge.Enraged, Is.True);
                    CheckAttack(6, 24, 60);
                    Assert.That(movement.CurrentSprintSpeed, Is.GreaterThan(normal));
                    Assert.That(claws.Damage.DamageDict.ContainsKey("Structural"), Is.False);
                }

                // Mythic has already taken half its HP in the enrage test above.
                var wound = (int) hp * (suffix == "Mythic" ? 1 : 3) / 4;
                em.System<DamageableSystem>().TryChangeDamage(mob,
                    new DamageSpecifier { DamageDict = { ["Blunt"] = wound } }, ignoreResistances: true);
                em.System<Content.Shared.Movement.Systems.MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(mob);
                Assert.That(mobility.CurrentSprintSpeed, Is.GreaterThanOrEqualTo(healthySprint), suffix);
                Assert.That(mobility.CurrentWalkSpeed, Is.GreaterThanOrEqualTo(healthyWalk), suffix);

                foreach (var faction in prototypes.EnumeratePrototypes<NpcFactionPrototype>())
                {
                    factions.ClearFactions(target);
                    factions.AddFaction(target, faction.ID);
                    Assert.That(factions.IsEntityHostile(mob, target), Is.True, suffix + " vs " + faction.ID);
                    Assert.That(factions.IsEntityFriendly(mob, target), Is.False, suffix + " vs " + faction.ID);
                }
                em.DeleteEntity(mob);
            }
        });
        // A headless spawn alone misses the sex-specific lookups during the first rendered frame.
        await pair.Client.WaitAssertion(() =>
        {
            var prototypes = pair.Client.ResolveDependency<IPrototypeManager>();
            var sprites = prototypes.Index<HumanoidSpeciesBaseSpritesPrototype>("N14MobZetanSprites");
            foreach (var (layer, id) in sprites.Sprites)
            {
                foreach (var sex in System.Enum.GetValues<Sex>())
                {
                    var name = HumanoidVisualLayersExtension.GetSexMorph(layer, sex, id);
                    Assert.That(prototypes.HasIndex<HumanoidSpeciesSpriteLayer>(name), Is.True, name);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("CryptidHunterArmor", 20f)]
    [TestCase("CryptidDeputyDuster", 50f)]
    public async Task QuarryProtectionIncludesArmorBypassAndShapeshifters(string armor, float percentTaken)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var shifter = Spawn("MobHuman");
            em.System<Content.Server._ReclamationProject.SkinWalker.SkinWalkerSystem>().Issue(shifter,
                em.EnsureComponent<Content.Server._ReclamationProject.SkinWalker.SkinWalkerPredatorComponent>(shifter));
            var boss = Spawn("ReclamationCryptidSalem");
            var companion = Spawn("CryptidCompanionDeathclaw");
            var ordinary = Spawn("N14MobDeathclaw");

            void Check(EntityUid attacker, bool bypass, float expected)
            {
                var target = Spawn("MobHuman");
                Assert.That(em.System<InventorySystem>().TryEquip(target, Spawn(armor), "outerClothing",
                    silent: true, force: true), Is.True);
                var hit = new DamageSpecifier { DamageDict = { ["Slash"] = 100 } };
                var result = em.System<DamageableSystem>().TryChangeDamage(target, hit,
                    ignoreResistances: bypass, origin: attacker, doPartDamage: false);
                Assert.That(result, Is.Not.Null);
                Assert.That((float) result!.DamageDict["Slash"], Is.EqualTo(expected).Within(0.02f));
            }

            foreach (var attacker in new[] { boss, companion, shifter })
            {
                Check(attacker, false, percentTaken);
                Check(attacker, true, percentTaken);
            }
            Check(ordinary, true, 100f);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterDamageAndChestProtectionAreQuarrySpecific()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var wearer = Spawn("MobHuman");
            var quarry = Spawn("ReclamationCryptidSalem");
            var ordinary = Spawn("N14MobDeathclaw");
            Assert.That(em.System<InventorySystem>().TryEquip(wearer, Spawn("CryptidHunterArmor"), "outerClothing", silent: true, force: true), Is.True);
            var blade = Spawn("CryptidLongsword");
            var bullet = Spawn("CryptidBullet");
            em.GetComponent<ProjectileComponent>(bullet).Weapon = Spawn("CryptidBrushGun");
            var deputy = Spawn("MobHuman");
            Assert.That(em.System<InventorySystem>().TryEquip(deputy, Spawn("CryptidDeputyDuster"), "outerClothing", silent: true, force: true), Is.True);
            var deputySword = Spawn("CryptidDeputySword");
            var deputyRound = Spawn("CryptidBullet");
            em.GetComponent<ProjectileComponent>(deputyRound).Weapon = Spawn("CryptidDeputyRevolver");
            foreach (var target in new[] { ordinary, quarry })
            {
                foreach (var source in new[] { deputySword, deputyRound })
                {
                    var damage = new DamageSpecifier { DamageDict = { ["Piercing"] = 10 } };
                    var deputyStrike = new BeforeDamageChangedEvent(damage, deputy, DamageSource: source);
                    em.EventBus.RaiseLocalEvent(target, ref deputyStrike);
                    Assert.That((float) deputyStrike.Damage.GetTotal(), Is.EqualTo(target == quarry ? 20f : 10f));
                }
                var deputyHit = new DamageModifyEvent(new DamageSpecifier { DamageDict = { ["Slash"] = 100 } }, target);
                em.EventBus.RaiseLocalEvent(deputy, deputyHit);
                Assert.That((float) deputyHit.Damage.DamageDict["Slash"], Is.EqualTo(target == quarry ? 50f : 75f).Within(0.02f));

                foreach (var id in new[] { "CryptidSilverPellet", "CryptidSilverSpread", "CryptidSilverKnife" })
                {
                    var silver = Spawn(id);
                    var original = id == "CryptidSilverKnife"
                        ? em.GetComponent<MeleeWeaponComponent>(silver).Damage
                        : em.GetComponent<ProjectileComponent>(silver).Damage;
                    var amount = (float) original.GetTotal();
                    var strike = new BeforeDamageChangedEvent(original, wearer, DamageSource: silver);
                    em.EventBus.RaiseLocalEvent(target, ref strike);
                    Assert.That((float) strike.Damage.GetTotal(), Is.EqualTo(amount * (target == quarry ? 2 : 1)), id);
                }

                var attack = new BeforeDamageChangedEvent(em.GetComponent<MeleeWeaponComponent>(blade).Damage, wearer, DamageSource: blade);
                em.EventBus.RaiseLocalEvent(target, ref attack);
                Assert.That((float) attack.Damage.GetTotal(), Is.EqualTo(target == quarry ? 80f : 48f));
                var shot = new BeforeDamageChangedEvent(em.GetComponent<ProjectileComponent>(bullet).Damage, wearer, DamageSource: bullet);
                em.EventBus.RaiseLocalEvent(target, ref shot);
                Assert.That((float) shot.Damage.DamageDict["Piercing"], Is.EqualTo(target == quarry ? 60f : 35f));
                var hit = new DamageModifyEvent(new DamageSpecifier { DamageDict = { ["Slash"] = 100 } }, target);
                em.EventBus.RaiseLocalEvent(wearer, hit);
                Assert.That((float) hit.Damage.DamageDict["Slash"], Is.EqualTo(target == quarry ? 20f : 45f).Within(0.02f));
            }
            var blast = new GetExplosionResistanceEvent("Default");
            em.EventBus.RaiseLocalEvent(wearer, ref blast);
            Assert.That(blast.DamageCoefficient, Is.EqualTo(0.60f).Within(0.001f));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HookReelsTransfersAndReleases(bool falloff)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid user = default, target = default, gun = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            target = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(4, 0)));
            gun = em.SpawnEntity("CryptidHarpoon", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(user, gun), Is.True);
            Assert.That(em.System<WieldableSystem>().TryWield(gun, em.GetComponent<WieldableComponent>(gun), user), Is.True);
        });
        await pair.RunTicksSync(100);
        await pair.Server.WaitAssertion(() =>
        {
            var now = pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;
            em.System<SharedGunSystem>().AttemptShoot(user, gun, em.GetComponent<GunComponent>(gun), new EntityCoordinates(target, Vector2.Zero));
            Assert.That(em.GetComponent<RechargeBasicEntityAmmoComponent>(gun).NextCharge,
                Is.EqualTo(now + System.TimeSpan.FromSeconds(30)));
        });
        await pair.RunTicksSync(20);
        float limit = 0f;
        Vector2 start = default;
        await pair.Server.WaitAssertion(() =>
        {
            var winch = em.GetComponent<HunterWinchComponent>(gun);
            Assert.That(winch.Hook, Is.Not.Null);
            var hook = winch.Hook!.Value;
            var line = em.GetComponent<HunterLineComponent>(hook);
            start = em.System<SharedTransformSystem>().GetWorldPosition(target);
            Assert.That(line.Victim, Is.EqualTo(target));
            Assert.That(line.Joint, Is.Not.Null);
            limit = line.Joint!.MaxLength;
            var use = new UseInHandEvent(user);
            em.EventBus.RaiseLocalEvent(gun, use);
            Assert.That(line.Reeling, Is.True);
        });
        await pair.RunTicksSync(10);
        await pair.Server.WaitAssertion(() =>
        {
            var winch = em.GetComponent<HunterWinchComponent>(gun);
            var hook = winch.Hook!.Value;
            var line = em.GetComponent<HunterLineComponent>(hook);
            var projectiles = em.System<SharedProjectileSystem>();
            var transform = em.System<SharedTransformSystem>();
            Assert.That(transform.GetWorldPosition(target).X, Is.LessThan(start.X));
            Assert.That(line.Joint!.MaxLength, Is.LessThan(limit));
            var remaining = line.Joint.MaxLength;
            var ground = new AfterInteractEvent(user, gun, null, map.GridCoords.Offset(new Vector2(1, 0)), true);
            em.EventBus.RaiseLocalEvent(gun, ground);
            Assert.That(ground.Handled, Is.True);
            Assert.That(line.Stake, Is.Not.Null);
            Assert.That(winch.Hook, Is.Null);
            Assert.That(line.Joint.MaxLength, Is.EqualTo(remaining).Within(0.001f));
            var ammo = em.GetComponent<BasicEntityAmmoProviderComponent>(gun);
            Assert.That(ammo.Count, Is.Zero);
            var center = transform.GetWorldPosition(line.Stake!.Value);
            transform.SetWorldPosition(target, center + Vector2.UnitX * (remaining + 1));
            em.System<HunterWinchSystem>().Update(0.016f);
            Assert.That(Vector2.Distance(transform.GetWorldPosition(target), center), Is.EqualTo(remaining).Within(0.002f));
            var embed = em.GetComponent<EmbeddableProjectileComponent>(hook);
            Assert.That(embed.AutoRemoveTime, Is.Not.Null);
            if (falloff)
            {
                embed.AutoRemoveTime = System.TimeSpan.Zero;
                projectiles.Update(0f);
            }
            else
                projectiles.RemoveEmbed(hook, embed, user);
            Assert.That(line.Joint, Is.Null);
            Assert.That(line.Stake, Is.Null);
            Assert.That(ammo.Count, Is.Zero);
            em.GetComponent<RechargeBasicEntityAmmoComponent>(gun).NextCharge = System.TimeSpan.Zero;
            em.System<RechargeBasicEntityAmmoSystem>().Update(0f);
            Assert.That(ammo.Count, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ButcheringQuarryYieldsSellableMeat()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid hunter = default;
        await pair.Server.WaitAssertion(() =>
        {
            hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var trade = em.System<HunterUplinkSystem>();
            trade.Issue(hunter);
            var implant = trade.Find(hunter)!.Value;
            Assert.That(em.System<SharedUserInterfaceSystem>().HasUi(implant, Content.Shared.Store.StoreUiKey.Key), Is.True);
            var ui = em.System<SharedUserInterfaceSystem>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var open = new Content.Shared.Store.OpenHunterExchangeEvent { Performer = hunter };
                em.EventBus.RaiseLocalEvent(implant, open);
                Assert.That(open.Handled, Is.True);
                Assert.That(ui.IsUiOpen(implant, Content.Shared.Store.StoreUiKey.Key, hunter), Is.True);
                ui.CloseUi(implant, Content.Shared.Store.StoreUiKey.Key, hunter);
                Assert.That(ui.IsUiOpen(implant, Content.Shared.Store.StoreUiKey.Key, hunter), Is.False);
            }
            var action = em.GetComponent<Content.Shared.Implants.Components.SubdermalImplantComponent>(implant).Action;
            Assert.That(action, Is.Not.Null);
            Assert.That(em.GetComponent<MetaDataComponent>(action!.Value).EntityPrototype!.ID, Is.EqualTo("ActionHunterExchange"));
            var quarry = em.SpawnEntity("ReclamationCryptidSalem", map.GridCoords);
            var blade = em.SpawnEntity("CryptidLongsword", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(hunter, blade), Is.True);
            em.GetComponent<ButcherableComponent>(quarry).ButcherDelay = 0.1f;
            em.System<DamageableSystem>().TryChangeDamage(quarry,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 4010 } }, ignoreResistances: true);
            Assert.That(em.System<MobStateSystem>().IsDead(quarry), Is.True);
            var cut = new AfterInteractEvent(hunter, blade, quarry, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(blade, cut);
            Assert.That(cut.Handled, Is.True);
        });
        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            var drops = em.EntityQuery<HunterBountyComponent, MetaDataComponent>().ToList();
            var trophies = drops.Where(d => d.Item1.Value == 50 && d.Item1.Units == 1).ToList();
            Assert.That(trophies.Count, Is.GreaterThanOrEqualTo(3));
            var meat = drops.First(d => d.Item2.EntityPrototype?.ID == "N14FoodMeatRadRaw").Item2.Owner;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(hunter, meat), Is.True);
            var trade = em.System<HunterUplinkSystem>();
            var expected = 120f + (drops.Count(d => em.HasComponent<Content.Server.Nutrition.Components.FoodComponent>(d.Item2.Owner)) > 2 ? 2f : 10f);
            var key = em.GetNetEntity(meat);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(key), Is.True);
            Assert.That(trade.Sell(hunter, meat), Is.True);
            Assert.That(trade.GetOffers(hunter).Items.ContainsKey(key), Is.False);
            Assert.That((float) trade.GetOffers(hunter).Points, Is.EqualTo(expected));
            Assert.That((float) em.GetComponent<StoreComponent>(trade.Find(hunter)!.Value)
                .Balance[HunterUplinkSystem.Currency], Is.EqualTo(expected));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterEyesGlowOnlyWhileUsingHunterAppearance()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Client.WaitAssertion(() =>
        {
            var em = pair.Client.EntMan;
            var appearance = em.System<Content.Client.Humanoid.HumanoidAppearanceSystem>();
            var dummy = em.SpawnEntity("MobCryptidHunterSpeciesDummy", MapCoordinates.Nullspace);
            var sprite = em.GetComponent<Robust.Client.GameObjects.SpriteComponent>(dummy);
            var human = Content.Shared.Preferences.HumanoidCharacterProfile.DefaultWithSpecies("Human");
            var hunter = Content.Shared.Preferences.HumanoidCharacterProfile.DefaultWithSpecies("Hunter");
            Robust.Client.GameObjects.SpriteComponent.Layer Eyes() =>
                (Robust.Client.GameObjects.SpriteComponent.Layer) sprite[HumanoidVisualLayers.Eyes];

            appearance.LoadProfile(dummy, human);
            var normal = Eyes().ShaderPrototype;
            appearance.LoadProfile(dummy, hunter);
            appearance.LoadProfile(dummy, hunter);
            Assert.That(Eyes().Color, Is.EqualTo(SharedHumanoidAppearanceSystem.HunterEyes));
            Assert.That(Eyes().ShaderPrototype?.Id, Is.EqualTo("unshaded"));
            appearance.LoadProfile(dummy, human);
            Assert.That(Eyes().ShaderPrototype, Is.EqualTo(normal));
            em.DeleteEntity(dummy);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterMarkingsMatchHumanOptions()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var markingManager = pair.Server.ResolveDependency<MarkingManager>();
            foreach (var category in System.Enum.GetValues<MarkingCategories>())
            {
                var humanOptions = markingManager.MarkingsByCategoryAndSpecies(category, "Human");
                var hunterOptions = markingManager.MarkingsByCategoryAndSpecies(category, "Hunter");
                Assert.That(hunterOptions.Keys, Is.EquivalentTo(humanOptions.Keys), category.ToString());

                foreach (var sex in System.Enum.GetValues<Sex>())
                {
                    var humanSet = markingManager.MarkingsByCategoryAndSpeciesAndSex(category, "Human", sex);
                    var hunterSet = markingManager.MarkingsByCategoryAndSpeciesAndSex(category, "Hunter", sex);
                    Assert.That(hunterSet.Keys, Is.EquivalentTo(humanSet.Keys), $"{category} / {sex}");
                    foreach (var marking in humanSet.Values)
                        Assert.That(markingManager.CanBeApplied("Hunter", sex, marking), Is.True, marking.ID);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterElixirSeparatesFatalConversionAndHealingDoses()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var species = pair.Server.ResolveDependency<IPrototypeManager>().Index<SpeciesPrototype>("Hunter");
            Assert.That(species.RoundStart && species.WhitelistRequired, Is.True);
            Assert.That(species.JobWhitelistUnlock?.Id, Is.EqualTo("CryptidHunter"));
            var elixir = em.System<HunterElixirSystem>();
            var fatal = em.SpawnEntity("MobHuman", map.GridCoords);
            elixir.Begin(fatal, false, 59);
            Assert.That(em.System<MobStateSystem>().IsDead(fatal), Is.True);
            em.System<MobStateSystem>().ChangeMobState(fatal, MobState.Alive);
            Assert.That(em.System<MobStateSystem>().IsAlive(fatal), Is.True);
            elixir.Begin(fatal, false, 99);
            Assert.That(em.HasComponent<HunterElixirCourseComponent>(fatal), Is.False);
            Assert.That(em.System<MobStateSystem>().IsDead(fatal), Is.True);

            var subject = em.SpawnEntity("MobHuman", map.GridCoords);
            var body = em.GetComponent<HumanoidAppearanceComponent>(subject);
            var damage = em.GetComponent<DamageableComponent>(subject);
            elixir.Begin(subject, false, 60);
            for (var pulse = 1; pulse <= 10; pulse++)
            {
                Assert.That(body.Species.Id, Is.EqualTo("Human"));
                Assert.That(em.GetComponent<HunterElixirCourseComponent>(subject).Pulses, Is.EqualTo(pulse));
                Assert.That(em.HasComponent<Content.Shared.Electrocution.ElectrocutedComponent>(subject), Is.True);
                Assert.That(em.HasComponent<Content.Shared.Jittering.JitteringComponent>(subject), Is.True);
                elixir.Update(2f);
            }
            Assert.That((float) damage.TotalDamage, Is.Zero);
            Assert.That(body.Species.Id, Is.EqualTo("Hunter"));
            Assert.That(body.EyeColor, Is.EqualTo(SharedHumanoidAppearanceSystem.HunterEyes));
            Assert.That(em.HasComponent<CryptidHunterComponent>(subject), Is.False);

            var hunter = em.SpawnEntity("MobCryptidHunterSpecies", map.GridCoords);
            var born = em.GetComponent<HumanoidAppearanceComponent>(hunter);
            Assert.That(born.Species.Id, Is.EqualTo("Hunter"));
            Assert.That(born.EyeColor, Is.EqualTo(SharedHumanoidAppearanceSystem.HunterEyes));
            em.System<DamageableSystem>().TryChangeDamage(hunter,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 12 } }, ignoreResistances: true);
            var health = em.GetComponent<DamageableComponent>(hunter);
            var before = health.TotalDamage;
            var packet = em.SpawnEntity("CryptidHunterElixir", map.GridCoords);
            Assert.That(em.HasComponent<Content.Server.Nutrition.Components.FoodComponent>(packet), Is.True);
            var swallowed = new Content.Server.Nutrition.FoodSwallowedEvent(hunter, new Content.Shared.Chemistry.Components.Solution());
            em.EventBus.RaiseLocalEvent(packet, ref swallowed);
            Assert.That(health.TotalDamage < before, Is.True);
            Assert.That(em.HasComponent<Content.Shared.Electrocution.ElectrocutedComponent>(hunter), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterCoinsWithdrawAndRedeemAtPar()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var guild = em.System<HunterUplinkSystem>();
            var hunter = em.SpawnEntity("MobHuman", map.GridCoords);
            var other = em.SpawnEntity("MobHuman", map.GridCoords);
            guild.Issue(hunter);
            guild.Issue(other);
            var implant = guild.Find(hunter)!.Value;
            var store = em.GetComponent<StoreComponent>(implant);
            var currency = pair.Server.ResolveDependency<IPrototypeManager>().Index<Content.Shared.Store.CurrencyPrototype>(HunterUplinkSystem.Currency);
            Assert.That(currency.CanWithdraw, Is.True);
            Assert.That(currency.Cash![1], Is.EqualTo("HunterDenarius"));
            Assert.That(store.AccountOwner, Is.EqualTo(hunter));
            void Withdraw(EntityUid actor, int count)
            {
                var message = new Content.Shared.Store.StoreRequestWithdrawMessage(HunterUplinkSystem.Currency, count) { Actor = actor };
                Assert.That(message.Actor, Is.EqualTo(actor));
                em.EventBus.RaiseLocalEvent(implant, message);
            }

            Withdraw(other, 1);
            Withdraw(hunter, 121);
            Withdraw(hunter, -1);
            Assert.That((float) store.Balance[HunterUplinkSystem.Currency], Is.EqualTo(120f));
            Withdraw(hunter, 17);
            Assert.That((float) store.Balance[HunterUplinkSystem.Currency], Is.EqualTo(103f));
            Assert.That(em.System<SharedHandsSystem>().TryGetActiveItem(hunter, out var coins), Is.True);
            var stack = coins!.Value;
            Assert.That(em.GetComponent<MetaDataComponent>(stack).EntityPrototype!.ID, Is.EqualTo("HunterDenarius"));
            Assert.That(em.System<Content.Server.Stack.StackSystem>().GetCount(stack), Is.EqualTo(17));
            var recipient = guild.Find(other)!.Value;
            Assert.That(em.System<StoreSystem>().TryAddCurrency(stack, recipient), Is.True);
            Assert.That((float) em.GetComponent<StoreComponent>(recipient).Balance[HunterUplinkSystem.Currency], Is.EqualTo(137f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HuntersHavePersonalSalesAndCertifiedDrops()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var job = prototypes.Index<JobPrototype>("CryptidHunter");
            var guild = em.System<HunterUplinkSystem>();
            var hands = em.System<SharedHandsSystem>();
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var first = Spawn("MobHuman");
            var second = Spawn("MobHuman");
            foreach (var hunter in new[] { first, second })
            {
                foreach (var special in job.Special)
                    special.AfterEquip(hunter);

                var implant = guild.Find(hunter)!.Value;
                var store = em.GetComponent<StoreComponent>(implant);
                Assert.That(store.AccountOwner, Is.EqualTo(hunter));
                Assert.That((float) store.Balance[HunterUplinkSystem.Currency], Is.EqualTo(120f));
                var products = em.System<StoreSystem>().GetAvailableListings(hunter, implant, store).ToArray();
                Assert.That(products, Has.Length.EqualTo(63));
                var cuffs = products.Single(p => p.ProductEntity!.Value.Id == "Handcuffs");
                Assert.That(cuffs.Categories.Contains("HunterField"), Is.True);
                Assert.That((float) cuffs.Cost[HunterUplinkSystem.Currency], Is.EqualTo(10f));
                var picks = products.Single(p => p.ProductEntity!.Value.Id == "ReclamationLockpickSet");
                Assert.That(picks.Categories.Contains("HunterField"), Is.True);
                Assert.That((float) picks.Cost[HunterUplinkSystem.Currency], Is.EqualTo(100f));
                var crucifixOffer = products.Single(p => p.ProductEntity!.Value.Id == "CryptidSilverCrucifix");
                Assert.That(crucifixOffer.Categories.Contains("HunterField"), Is.True);
                Assert.That((float) crucifixOffer.Cost[HunterUplinkSystem.Currency], Is.EqualTo(25f));
                var surplus = products.Where(p => p.Categories.Contains("HunterSurplus")).ToArray();
                Assert.That(surplus, Has.Length.EqualTo(3));
                string[] Unpack(string id, float price)
                {
                    var offer = surplus.Single(p => p.ProductEntity!.Value.Id == id);
                    Assert.That((float) offer.Cost[HunterUplinkSystem.Currency], Is.EqualTo(price).Within(0.001f));
                    var crate = Spawn(id);
                    var storage = em.GetComponent<Content.Server.Storage.Components.EntityStorageComponent>(crate);
                    return storage.Contents.ContainedEntities
                        .Select(item => em.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID).ToArray();
                }

                var random = Unpack("HunterSurplusCrate", 100f);
                Assert.That(random, Has.Length.EqualTo(8));
                var regular = products.Except(surplus).Select(p => p.ProductEntity!.Value.Id).ToHashSet();
                Assert.That(random.All(regular.Contains), Is.True);
                Assert.That(Unpack("HunterMedicalSurplusCrate", 54f), Is.EquivalentTo(new[]
                {
                    "CryptidHunterGauze", "CryptidHunterGauze", "CryptidHunterGauze",
                    "N14HealingPoultice", "N14HealingPoultice", "CryptidHunterBlood",
                    "CryptidDeadmansResolve", "CryptidDeadmansResolve"
                }));
                var ammo = products.Where(p => p.Categories.Contains("HunterAmmo")).ToArray();
                const float ammoPrice = 79f;
                Assert.That(Unpack("HunterAmmoSurplusCrate", ammoPrice),
                    Is.EquivalentTo(ammo.SelectMany(p => Enumerable.Repeat(p.ProductEntity!.Value.Id, 2))));
                Assert.That(products.Any(p => p.ProductEntity!.Value.Id.Contains("Wallet")), Is.False);
                Assert.That(products.All(p => p.Cost.ContainsKey(HunterUplinkSystem.Currency)), Is.True);
                Assert.That(products.Any(p => p.ProductEntity!.Value.Id == "CryptidCartridge"), Is.False);
                foreach (var (item, price) in new[] { ("CryptidSilverBox", 10), ("CryptidHunterAmmoBox", 10),
                             ("CryptidUndertakerMagazine", 5), ("CryptidHunterBedroll", 3), ("CryptidUndertaker", 75), ("CryptidUndertakerBox", 10), ("CryptidHunterBinoculars", 15),
                             ("CryptidSilverAxe", 25), ("CryptidSilverSpear", 25), ("CryptidHunterBrahdo", 50), ("CryptidDeputyBadge", 15),
                             ("CryptidHunterFieldPack", 10), ("CryptidHunterPack", 5), ("CryptidHunterSatchel", 5),
                             ("CryptidHunterDuffel", 5), ("CryptidHunterSteak", 4), ("CryptidHunterTuna", 2),
                             ("CryptidHunterHeadset", 10), ("CryptidHunterBadge", 15), ("CryptidHunterPipBoy", 30),
                             ("CryptidHunterPowder", 3), ("CryptidHunterStim", 10), ("CryptidHunterRadAway", 10),
                             ("CryptidHunterGloves", 5), ("CryptidHunterHat", 5), ("CryptidHunterFlannel", 5),
                             ("CryptidHunterBoots", 5), ("CryptidHunterMask", 20), ("CryptidHunterDuster", 5),
                             ("CryptidSpecimenSatchel", 10), ("CryptidLastRites", 10), ("CryptidHunterBlood", 5),
                             ("CryptidDeadmansResolve", 15), ("CryptidTentKit", 5), ("CryptidTrailFlare", 1), ("CryptidWhiskey", 3), ("CryptidBakedBeans", 2) })
                {
                    var listing = products.Single(p => p.ProductEntity!.Value.Id == item);
                    Assert.That((float) listing.OriginalCost[HunterUplinkSystem.Currency], Is.EqualTo((float) price), item);
                }
                foreach (var (item, price) in new[] { ("CryptidHunterElixir", 25), ("N14HealingPoultice", 5), ("CryptidHunterGauze", 5), ("CryptidHunterSmellingSalts", 2), ("ReclamationClothingBeltSurgicalFilled", 25) })
                {
                    var listing = products.Single(p => p.ProductEntity!.Value.Id == item);
                    Assert.That(listing.Categories.Contains("HunterAid"), Is.True);
                    Assert.That((float) listing.OriginalCost[HunterUplinkSystem.Currency], Is.EqualTo((float) price));
                }
                Assert.That(em.System<Content.Server.Stack.StackSystem>().GetCount(Spawn("CryptidHunterGauze")), Is.EqualTo(10));
                var offers = em.GetComponent<StoreDiscountComponent>(implant).Discounts;
                Assert.That(offers.Select(o => o.ListingId).Distinct().Count(), Is.EqualTo(3));
                Assert.That(products.Count(p => p.Categories.Contains("DiscountedItems")), Is.EqualTo(3));
                foreach (var product in products)
                {
                    var item = Spawn(product.ProductEntity!.Value.Id);
                    var meta = em.GetComponent<MetaDataComponent>(item);
                    Assert.That(meta.EntityName + " " + meta.EntityDescription, Does.Not.Contain("NCR").IgnoreCase);
                }
            }

            Assert.That(job.Whitelisted, Is.True);
            var hunt = em.System<CryptidHuntSystem>();
            foreach (var member in new[] { first, second, first })
            {
                Assert.That(em.GetComponent<CryptidHunterComponent>(member).Action, Is.Not.Null);
                var call = new Content.Shared.Store.CallCryptidHuntEvent { Performer = member };
                em.EventBus.RaiseLocalEvent(member, call);
                Assert.That(call.Handled, Is.True);
            }

            Assert.That(hunt.Party, Is.EqualTo(new[] { first, second }));
            Assert.That(hunt.Target, Is.Null);
            var kit = Spawn("CryptidDeputyKit");
            var contents = em.GetComponent<StorageComponent>(kit).Container.ContainedEntities;
            Assert.That(contents.Select(id => em.GetComponent<MetaDataComponent>(id).EntityPrototype!.ID),
                Is.EquivalentTo(new[] { "CryptidDeputyDuster", "CryptidDeputySword", "CryptidDeputyHat",
                    "CryptidDeputyMask", "CryptidDeputyRevolver", "CryptidDeputyBadge" }));

            foreach (var count in new[] { 2, 3 })
            {
                var cuts = Enumerable.Range(0, count).Select(_ => Spawn("N14FoodMeatRadRaw")).ToArray();
                var batch = new QuarryButcheredEvent(cuts);
                em.EventBus.RaiseLocalEvent(Spawn("ReclamationCryptidSalem"), ref batch);
                foreach (var cut in cuts)
                    Assert.That(em.GetComponent<HunterBountyComponent>(cut).Value, Is.EqualTo(count > 2 ? 2 : 10));
            }

            var account = guild.Find(first)!.Value;
            var other = guild.Find(second)!.Value;
            Assert.That(other, Is.Not.EqualTo(account));
            guild.Issue(first);
            Assert.That(guild.Find(first), Is.EqualTo(account));
            var meat = Spawn("N14FoodMeatRadRaw");
            var baby = Spawn("ReclamationMobBabyDeathclaw");
            Assert.That(hands.TryPickup(first, meat), Is.True);
            Assert.That(guild.Sell(first, meat), Is.False);
            var drops = new QuarryButcheredEvent(new[] { meat, baby });
            em.EventBus.RaiseLocalEvent(Spawn("N14MobDeathclaw"), ref drops);
            Assert.That(em.HasComponent<HunterBountyComponent>(meat), Is.False);
            em.EventBus.RaiseLocalEvent(Spawn("ReclamationCryptidSalem"), ref drops);
            Assert.That(em.HasComponent<HunterBountyComponent>(baby), Is.False);
            Assert.That(guild.Sell(second, meat), Is.False);
            Assert.That(guild.Sell(first, meat), Is.True);
            Assert.That(guild.Sell(first, meat), Is.False);
            Assert.That((float) em.GetComponent<StoreComponent>(account).Balance[HunterUplinkSystem.Currency], Is.EqualTo(130f));
            Assert.That((float) em.GetComponent<StoreComponent>(other).Balance[HunterUplinkSystem.Currency], Is.EqualTo(120f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HunterStartsWithBestiaryAndEquipment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var job = prototypes.Index<JobPrototype>("CryptidHunter");
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<StationSpawningSystem>().EquipStartingGear(human, prototypes.Index(job.StartingGear!.Value));
            var inventory = em.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(human, "pocket1", out var book), Is.True);
            Assert.That(em.GetComponent<MetaDataComponent>(book!.Value).EntityPrototype!.ID, Is.EqualTo("CryptidBestiary"));
            Assert.That(em.System<SharedUserInterfaceSystem>().HasUi(book.Value, BestiaryUiKey.Read), Is.True);
            foreach (var (slot, name) in new[]
                     {
                         ("head", "CryptidHunterHat"), ("gloves", "CryptidHunterGloves"),
                         ("outerClothing", "CryptidHunterArmor"), ("shoes", "CryptidHunterBoots"),
                         ("mask", "CryptidHunterMask"), ("neck", "CryptidHunterDuster"),
                         ("jumpsuit", "CryptidHunterFlannel"), ("id", "CryptidHunterPipBoy"),
                         ("belt", "CryptidHunterHolster"), ("suitstorage", "CryptidBrushGun")
                     })
            {
                Assert.That(inventory.TryGetSlotEntity(human, slot, out var gear), Is.True, slot);
                Assert.That(em.GetComponent<MetaDataComponent>(gear!.Value).EntityPrototype!.ID, Is.EqualTo(name));
            }
            Assert.That(em.System<SharedHandsSystem>().TryGetActiveItem(human, out var held), Is.True);
            Assert.That(em.HasComponent<HunterWinchComponent>(held!.Value), Is.True);
            Assert.That(inventory.TryGetSlotEntity(human, "wallet", out _), Is.False);
            Assert.That(inventory.TryGetSlotEntity(human, "pocket2", out var crucifix), Is.True);
            Assert.That(em.GetComponent<MetaDataComponent>(crucifix!.Value).EntityPrototype!.ID,
                Is.EqualTo("CryptidSilverCrucifix"));
            Assert.That(inventory.TryGetSlotEntity(human, "back", out var bag), Is.True);
            string Id(EntityUid item) => em.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            Assert.That(em.GetComponent<StorageComponent>(bag!.Value).Container.ContainedEntities.Select(Id), Does.Contain("CryptidLongsword"));
            Assert.That(inventory.TryGetSlotEntity(human, "belt", out var belt), Is.True);
            Assert.That(em.GetComponent<StorageComponent>(belt!.Value).Container.ContainedEntities.Select(Id),
                Is.EquivalentTo(new[] { "CryptidHunterWhisper", "CryptidHunterSequoia" }));
            Assert.That(inventory.TryGetSlotEntity(human, "id", out var pip), Is.True);
            var badge = em.GetComponent<PdaComponent>(pip!.Value).IdSlot.Item!.Value;
            Assert.That(Id(badge), Is.EqualTo("CryptidHunterBadge"));
            Assert.That(em.GetComponent<IdCardComponent>(badge).LocalizedJobTitle, Is.EqualTo("cryptid Hunter"));
        });
        await pair.Client.WaitAssertion(() =>
        {
            var window = new BestiaryWindow();
            window.OpenCentered();
            window.Close();
        });
        await pair.CleanReturnAsync();
    }
}
