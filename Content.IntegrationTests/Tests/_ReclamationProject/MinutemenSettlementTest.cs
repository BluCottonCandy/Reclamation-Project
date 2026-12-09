using System.Numerics;
using System.Linq;
using Content.Server._NC.Trade;
using Content.Shared._NC.Trade;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Server._Misfits.WastelandMap;
using Content.Server._ReclamationProject.Minutemen;
using Content.Server.Power.Components;
using Content.Server.Lathe;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Server.Research.Systems;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Minutemen;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Doors.Systems;
using Content.Shared.Physics;
using Content.Shared.DeviceLinking;
using Content.Shared.Interaction;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared.Verbs;
using Robust.Shared.Physics.Components;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Labels;
using Content.Shared.Labels.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Stacks;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Client.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class MinutemenSettlementTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task CabinDeploysAroundBuilderFromGroundOrHandAndFoldsWhenEmpty(bool held)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var grids = em.System<SharedMapSystem>();
        var weather = em.System<Content.Shared.Weather.SharedWeatherSystem>();
        var interaction = em.System<SharedInteractionSystem>();
        var forms = em.System<SharedTransformSystem>();
        EntityUid user = default, kit = default, door = default, obstacle = default;
        // A free-moving character can stand on the junction of four tiles as well as at a tile center.
        var offset = held ? Vector2.Zero : new Vector2(0.5f);
        EntityCoordinates At(int x, int y) => map.GridCoords.Offset(new Vector2(x, y) + offset);
        EntityCoordinates Position(EntityUid uid) => em.GetComponent<TransformComponent>(uid).Coordinates;
        Vector2i TileOf(EntityUid uid) => grids.TileIndicesFor(map.Grid, Position(uid));
        void Click()
        {
            if (held)
                Assert.That(interaction.UseInHandInteraction(user, kit));
            else
                interaction.UserInteraction(user, Position(kit), kit);
        }
        bool Exposed(int x, int y) => weather.CanWeatherAffect(map.Grid.Owner, map.Grid.Comp,
            grids.GetTileRef(map.Grid.Owner, map.Grid.Comp, At(x, y)));
        await pair.Server.WaitAssertion(() =>
        {
            var outside = new Tile(pair.Server.ResolveDependency<ITileDefinitionManager>()["FloorConcrete"].TileId);
            for (var x = -2; x <= 3; x++)
            for (var y = -2; y <= 4; y++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, At(x, y), outside);
            Assert.That(Exposed(0, 1));
            user = em.SpawnEntity("MobHuman", At(0, 1));
            var bag = em.SpawnEntity("MisfitsClothingBackpackSquire", At(0, 1));
            Assert.That(em.System<InventorySystem>().TryEquip(user, bag, "back", force: true));
            Assert.That(em.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>()
                .Insert(bag, em.SpawnEntity("SheetSteel10", At(0, 1)), out _));
            kit = em.SpawnEntity("MilitiaCabinKit", At(1, 1));
            if (held)
                Assert.That(em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().TryPickupAnyHand(user, kit));
            obstacle = em.SpawnEntity("MilitiaBarricade", At(0, 2));
            Click();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), "A wall next to the builder must block all possible layouts.");
            em.DeleteEntity(obstacle);
            Click();
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), "Construction should take three seconds.");
            obstacle = em.SpawnEntity("MobHuman", At(0, 2));
        });
        await pair.RunSeconds(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), "An arriving bystander must block completion without consuming the kit.");
            em.DeleteEntity(obstacle);
            Click();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), Is.False);
            var query = em.EntityQueryEnumerator<SettlementCabinComponent>();
            Assert.That(query.MoveNext(out door, out var cabin));
            var standing = TileOf(user) - TileOf(door);
            Assert.That(standing.X, Is.InRange(0, 1));
            Assert.That(standing.Y, Is.InRange(1, 2));
            Assert.That(TileOf(user), Is.EqualTo(grids.TileIndicesFor(map.Grid, At(0, 1))));
            var cot = cabin!.Pieces.Keys.Single(uid => em.HasComponent<Content.Shared.Buckle.Components.StrapComponent>(uid));
            Assert.That(TileOf(cot), Is.Not.EqualTo(TileOf(user)));
            for (var x = 0; x <= 1; x++)
            for (var y = 1; y <= 2; y++)
                Assert.That(weather.CanWeatherAffect(map.Grid.Owner, map.Grid.Comp,
                    grids.GetTileRef(map.Grid.Owner, map.Grid.Comp, TileOf(door) + new Vector2i(x, y))), Is.False);
            Assert.That(em.System<SharedDoorSystem>().TryOpen(door));
            var occupied = new FieldPlacementAttemptEvent(user);
            em.EventBus.RaiseLocalEvent(door, occupied);
            Assert.That(occupied.Cancelled);
            forms.SetCoordinates(user, Position(door).Offset(new Vector2(0, -1)));
            em.System<SharedVerbSystem>().GetLocalVerbs(door, user, typeof(AlternativeVerb))
                .Single(v => v.Text == Robust.Shared.Localization.Loc.GetString("bos-scribe-fold-module")).Act!();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(door), Is.False);
            Assert.That(em.EntityQuery<SettlementCabinKitComponent>().Count(), Is.EqualTo(1));
            Assert.That(Exposed(0, 1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MarchingBootsIncreaseWalkingAndSprintingByFivePercent()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            var move = em.GetComponent<Content.Shared.Movement.Components.MovementSpeedModifierComponent>(user);
            var walk = move.CurrentWalkSpeed;
            var sprint = move.CurrentSprintSpeed;
            Assert.That(em.System<InventorySystem>().TryEquip(user, Spawn("MilitiaMarchingBoots"), "shoes", force: true));
            Assert.That(move.CurrentWalkSpeed, Is.EqualTo(walk * 1.05f).Within(0.001));
            Assert.That(move.CurrentSprintSpeed, Is.EqualTo(sprint * 1.05f).Within(0.001));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SentryStaysUprightAndFiresFromItsAnchoredBase()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var client = pair.Client.EntMan;
        EntityUid turret = default, ghoul = default;
        NetEntity net = default;
        EntityCoordinates start = default;
        Robust.Shared.Maths.Angle idle = default;

        await pair.Server.WaitAssertion(() =>
        {
            var grids = server.System<SharedMapSystem>();
            for (var x = -3; x <= 7; x++)
            for (var y = -2; y <= 2; y++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            var user = server.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(-1, 0)));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId), user);
            turret = server.SpawnEntity("MilitiaSentry", map.GridCoords);
            net = server.GetNetEntity(turret);
            var transform = server.GetComponent<TransformComponent>(turret);
            start = transform.Coordinates;
            idle = transform.LocalRotation;
        });
        await pair.RunTicksSync(80);
        await pair.Client.WaitAssertion(() =>
        {
            var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(client.GetEntity(net));
            Assert.That(sprite.NoRotation, Is.True, "Aim selects a facing without rotating the base image.");
            Assert.That(sprite.Color, Is.EqualTo(Robust.Shared.Maths.Color.FromHex("#769FE8")));
            Assert.That(sprite[0].RsiState.Name, Is.EqualTo("turret_lethal"));
            Assert.That(sprite[0].ActualRsi!.Path.ToString(), Does.EndWith("/_Nuclear14/Structures/Machines/turrets.rsi"));
            Assert.That(sprite.GetLayerDirectionCount(sprite[0]), Is.EqualTo(8));
        });
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(server.GetComponent<TransformComponent>(turret).LocalRotation, Is.EqualTo(idle));
            Assert.That(server.GetComponent<FieldDeploymentComponent>(turret).OtherForm.ToString(), Is.EqualTo("MilitiaSentryKit"));
            Assert.That(server.GetComponent<BasicEntityAmmoProviderComponent>(turret).Count, Is.EqualTo(150));
            ghoul = server.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(5, 0)));
        });
        await pair.RunTicksSync(420);
        await pair.Server.WaitAssertion(() =>
        {
            var transform = server.GetComponent<TransformComponent>(turret);
            Assert.That(transform.Anchored);
            Assert.That(transform.Coordinates, Is.EqualTo(start));
            Assert.That(server.GetComponent<BasicEntityAmmoProviderComponent>(turret).Count, Is.LessThan(150));
            Assert.That(server.GetComponent<DamageableComponent>(ghoul).TotalDamage.Float(), Is.GreaterThan(0));
            server.DeleteEntity(turret);
        });
        // Let the last ejected casings expire on the client before the test map is unloaded.
        await pair.RunSeconds(11);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GateAllowsSightAndOnlyBlocksPassageWhenClosed()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid gate = default;
        void Check(bool closed)
        {
            var center = em.System<SharedTransformSystem>().GetMapCoordinates(gate);
            var west = new MapCoordinates(center.Position - Vector2.UnitX, center.MapId);
            var east = new MapCoordinates(center.Position + Vector2.UnitX, center.MapId);
            var sight = em.System<SharedInteractionSystem>();
            Assert.That(em.GetComponent<OccluderComponent>(gate).Enabled, Is.False);
            Assert.That(sight.InRangeUnobstructed(west, east, 3, CollisionGroup.Opaque));
            Assert.That(sight.InRangeUnobstructed(west, east, 3, CollisionGroup.MidImpassable), Is.EqualTo(!closed));
        }
        await pair.Server.WaitAssertion(() =>
        {
            var builder = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0, 1)));
            foreach (var prototype in new[] { "MilitiaBarricade", "MilitiaGate" })
            {
                var defense = em.SpawnEntity(prototype, map.GridCoords);
                var transform = em.GetComponent<TransformComponent>(defense);
                var facing = transform.LocalRotation;
                var turns = em.System<SharedVerbSystem>().GetLocalVerbs(defense, builder, typeof(Verb))
                    .Where(verb => verb.Category == VerbCategory.Rotate).ToList();
                var left = turns.Single(verb => verb.Priority == 0);
                left.Act!();
                Assert.That((transform.LocalRotation - facing).Degrees, Is.EqualTo(90).Within(0.01));
                turns.Single(verb => verb.Priority == -1).Act!();
                Assert.That((transform.LocalRotation - facing).Degrees, Is.Zero.Within(0.01));
                left.Act!();
                Assert.That(transform.Anchored);
                if (prototype == "MilitiaGate")
                    gate = defense;
                else
                    em.DeleteEntity(defense);
            }
            Check(true);
            Assert.That(em.System<SharedDoorSystem>().TryOpen(gate));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Check(false);
            Assert.That(em.System<SharedDoorSystem>().TryClose(gate));
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() => Check(true));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BothWindGeneratorsAnimateUntilDisabledAndResumeAfterRepair()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var client = pair.Client.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var towers = new (EntityUid Entity, NetEntity Net, string State)[2];
        await pair.Server.WaitAssertion(() =>
        {
            var user = server.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            var mapSystem = server.System<SharedMapSystem>();
            for (var i = 0; i < towers.Length; i++)
            {
                var tile = map.GridCoords.Offset(new Vector2(i == 0 ? -1 : 1, 0));
                mapSystem.SetTile(map.Grid.Owner, map.Grid.Comp, tile, map.Tile.Tile);
                var tower = server.SpawnEntity(i == 0 ? "MilitiaWind" : "MilitiaWindfarm", tile);
                towers[i] = (tower, server.GetNetEntity(tower), i == 0 ? "wind" : "windfarm");
            }
        });
        async Task CheckBlades(bool running)
        {
            await pair.RunTicksSync(15);
            await pair.Client.WaitAssertion(() =>
            {
                foreach (var tower in towers)
                {
                    var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(client.GetEntity(tower.Net));
                    var layer = sprite[0];
                    var name = running ? tower.State : tower.State + "-still";
                    Assert.That(layer.RsiState.Name, Is.EqualTo(name));
                    Assert.That(layer.ActualRsi!.TryGetState(name, out var state), Is.True);
                    Assert.That(state!.IsAnimated, Is.EqualTo(running));
                }
            });
        }
        await CheckBlades(true);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var tower in towers)
                server.System<DamageableSystem>().TryChangeDamage(tower.Entity, new DamageSpecifier { DamageDict = { ["Blunt"] = 85 } });
        });
        await CheckBlades(false);
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var tower in towers)
                server.System<DamageableSystem>().SetAllDamage(tower.Entity, server.GetComponent<DamageableComponent>(tower.Entity), 0);
        });
        await CheckBlades(true);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OutpostsProduceOnlyForTheirArchiveAndCropsRegrow()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var desk = Spawn("MilitiaDesk");
            var beacon = Spawn("MilitiaBeacon");
            var archive = Spawn("MilitiaArchive");
            var press = Spawn("MilitiaPress");
            var bos = Spawn("BoSScribeResearchServer");
            var bosDesk = Spawn("BoSScribeResearchTerminal");
            var research = em.System<ResearchSystem>();
            foreach (var client in new[] { beacon, desk, press })
            {
                research.RegisterClient(client, bos);
                Assert.That(em.GetComponent<ResearchClientComponent>(client).Server, Is.EqualTo(archive));
            }
            research.RegisterClient(bosDesk, archive);
            Assert.That(em.GetComponent<ResearchClientComponent>(bosDesk).Server, Is.EqualTo(bos));
            var farm = Spawn("MilitiaFarm");
            var well = Spawn("MilitiaWell");
            var unused = Spawn("MilitiaFarm");
            var links = em.System<SharedDeviceLinkSystem>();
            links.LinkDefaults(null, beacon, farm);
            links.LinkDefaults(null, beacon, well);
            var system = em.System<SettlementSystem>();
            var db = em.GetComponent<ResearchServerComponent>(archive);
            var start = db.Points;
            for (var i = 0; i < 36; i++)
                system.Update(5);
            Assert.That(db.Points, Is.EqualTo(start + 6));
            Assert.That(em.GetComponent<SettlementProjectComponent>(unused).Ripe, Is.False);
            var crops = em.GetComponent<SettlementProjectComponent>(farm);
            Assert.That(crops.Ripe);
            var user = Spawn("MobHuman");
            int ProduceCount() => em.EntityQuery<MetaDataComponent>().Count(m =>
                m.EntityPrototype != null && crops.Crops.Any(id => id.Id == m.EntityPrototype.ID));
            var beforeHarvest = ProduceCount();
            var pick = new InteractHandEvent(user, farm);
            em.EventBus.RaiseLocalEvent(farm, pick);
            Assert.That(pick.Handled);
            var afterHarvest = ProduceCount();
            Assert.That(afterHarvest - beforeHarvest, Is.InRange(3, 6));
            em.EventBus.RaiseLocalEvent(farm, new InteractHandEvent(user, farm));
            Assert.That(ProduceCount(), Is.EqualTo(afterHarvest));
            Assert.That(crops.Ripe, Is.False);
            for (var i = 0; i < 36; i++)
                system.Update(5);
            Assert.That(crops.Ripe);
            Assert.That(em.System<SharedSolutionContainerSystem>().TryGetSolution(well, "well", out _, out var water));
            Assert.That(water!.Volume.Float(), Is.EqualTo(72));
            Assert.That(em.GetComponent<ResearchServerComponent>(bos).Points, Is.EqualTo(0));
            var flare = Spawn("MilitiaSOSFlare");
            var shot = new AmmoShotEvent { FiredProjectiles = [Spawn("PelletShotgunFlare")] };
            em.EventBus.RaiseLocalEvent(flare, shot);
            var labeler = em.GetComponent<HandLabelerComponent>(beacon);
            const string callSign = "Wendover Supply Post";
            Assert.That(labeler.MaxLabelChars, Is.EqualTo(20));
            em.EventBus.RaiseLocalEvent(beacon, new HandLabelerLabelChangedMessage(callSign + "!"));
            Assert.That(labeler.AssignedLabel, Is.EqualTo(callSign));
            foreach (var feed in Enum.GetValues<WastelandMapTacticalFeedKind>())
            {
                var state = em.System<WastelandMapSystem>().BuildState(new WastelandMapComponent(), map.MapId, feed);
                Assert.That(state.TrackedBlips.Any(b => b.Label == "S.O.S." && b.Kind == WastelandMapTrackedBlipKind.DistressSignal), Is.True, feed.ToString());
                Assert.That(state.TrackedBlips.Any(b => b.Label == callSign && b.Kind == WastelandMapTrackedBlipKind.SettlementBeacon), Is.True, feed.ToString());
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SettlementsCanFinishBothResearchPaths()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid archive = default, terminal = default, press = default;
        await pair.Server.WaitAssertion(() =>
        {
            archive = em.SpawnEntity("MilitiaArchive", map.GridCoords);
            terminal = em.SpawnEntity("MilitiaDesk", map.GridCoords);
            press = em.SpawnEntity("MilitiaPress", map.GridCoords);
        });
        await pair.Server.WaitRunTicks(10);
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(press).Powered);
            var research = em.System<ResearchSystem>();
            var storage = em.System<SharedMaterialStorageSystem>();
            var lathe = em.System<LatheSystem>();
            var recipe = pair.Server.ProtoMan.Index<LatheRecipePrototype>("MilitiaPrintFarmKit");
            var door = pair.Server.ProtoMan.Index<LatheRecipePrototype>("MilitiaPrintSecureDoorKit");
            var coreRecipe = pair.Server.ProtoMan.Index<LatheRecipePrototype>("MilitiaPrintN14FusionCore");
            foreach (var material in new[] { "SheetSteel10", "MaterialWoodPlank10", "N14IngotCopper",
                         "N14MaterialCircuitry10", "N14ScrapElectronic", "N14IngotGold1" })
                Assert.That(storage.TryInsertMaterialEntity(user, em.SpawnEntity(material, map.GridCoords), press), Is.True, material);
            Assert.That(lathe.TryAddToQueue(press, recipe), Is.False);
            Assert.That(lathe.TryAddToQueue(press, door), Is.False);
            Assert.That(lathe.TryAddToQueue(press, coreRecipe), Is.False);
            research.ModifyServerPoints(archive, 1000);
            bool Buy(string id) => research.UnlockTechnology(terminal, "MilitiaTech" + id, user);
            Assert.That(Buy("Command"), Is.False);
            Assert.That(Buy("WindFarms"), Is.False);
            Assert.That(Buy("Defenses"), Is.True);
            Assert.That(lathe.TryAddToQueue(press, door), Is.True);
            Assert.That(lathe.TryStartProducing(press), Is.True);
            lathe.FinishProducing(press);
            var kits = em.AllEntityQueryEnumerator<MetaDataComponent>();
            var printed = false;
            while (kits.MoveNext(out _, out var meta))
                printed |= meta.EntityPrototype?.ID == "MilitiaSecureDoorKit";
            Assert.That(printed, Is.True);
            foreach (var id in new[] { "Signals", "Farms", "FieldGear", "Arms", "Command", "Caravans", "Pumps", "WindFarms", "Shelters", "Sentries", "MarketGarden", "Hospital" })
                Assert.That(Buy(id), Is.True, id);

            Assert.That(lathe.TryAddToQueue(press, coreRecipe), Is.True);
            Assert.That(lathe.TryStartProducing(press), Is.True);
            lathe.FinishProducing(press);
            var origin = em.System<SharedTransformSystem>().GetMapCoordinates(press);
            var core = em.System<EntityLookupSystem>().GetEntitiesInRange<BatteryComponent>(origin, 2f)
                .Single(e => em.GetComponent<MetaDataComponent>(e.Owner).EntityPrototype?.ID == "N14FusionCore");
            Assert.That(core.Comp.IsFullyCharged, Is.True);
            var gatling = em.SpawnEntity("N14WeaponLaserGatling", map.GridCoords);
            var slots = em.System<ItemSlotsSystem>();
            slots.TryEject(gatling, "gun_magazine", null, out _);
            Assert.That(slots.TryInsert(gatling, "gun_magazine", core.Owner, user), Is.True);
            var shot = new TakeAmmoEvent(1, new(), map.GridCoords, user);
            em.EventBus.RaiseLocalEvent(gatling, shot);
            Assert.That(shot.Ammo, Has.Count.EqualTo(1));
            Assert.That(core.Comp.IsFullyCharged, Is.False);
            Assert.That(lathe.TryAddToQueue(press, recipe), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SecureDoorRequiresMinutemenAccessToOpenAndFold()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid builder = default, outsider = default, kit = default, door = default;
        await pair.Server.WaitAssertion(() =>
        {
            var adjacent = map.GridCoords.Offset(new Vector2(-1, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, adjacent, map.Tile.Tile);
            builder = em.SpawnEntity("MobHuman", adjacent);
            outsider = em.SpawnEntity("MobHuman", adjacent);
            var tags = em.SpawnEntity("MinutemenIDDogtagsPrivate", adjacent);
            Assert.That(em.System<InventorySystem>().TryEquip(builder, tags, "id", force: true));
            kit = em.SpawnEntity("MilitiaSecureDoorKit", map.GridCoords);
            em.EventBus.RaiseLocalEvent(kit, new InteractHandEvent(builder, kit));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), Is.False);
            var structures = em.EntityQueryEnumerator<FieldDeploymentComponent, MetaDataComponent>();
            while (structures.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == "MilitiaSecureDoor")
                    door = uid;
            }
            Assert.That(em.EntityExists(door), Is.True);
            var doors = em.System<SharedDoorSystem>();
            Assert.That(doors.CanOpen(door, user: outsider), Is.False);
            Assert.That(doors.CanOpen(door, user: builder), Is.True);
            var verbs = em.System<SharedVerbSystem>();
            var fold = Robust.Shared.Localization.Loc.GetString("bos-scribe-fold-module");
            Assert.That(verbs.GetLocalVerbs(door, outsider, typeof(AlternativeVerb)).Any(v => v.Text == fold), Is.False);
            verbs.GetLocalVerbs(door, builder, typeof(AlternativeVerb)).Single(v => v.Text == fold).Act!();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() => Assert.That(em.EntityExists(door), Is.False));
        await pair.CleanReturnAsync();
    }

    [TestCase("MilitiaSecureDoor", "MinutemenIDDogtagsPrivate", "N14IDBrotherhoodOfSteelHolotagScribe")]
    [TestCase("BoSExpeditionAirlock", "N14IDBrotherhoodOfSteelHolotagScribe", "MinutemenIDDogtagsPrivate")]
    public async Task FoldingRequiresMatchingCredentialsEvenWhenTheDoorIsBypassed(
        string doorPrototype, string authorizedId, string otherFactionId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid door = default, user = default, outsider = default, credential = default;
        var adjacent = map.GridCoords.Offset(new Vector2(-1, 0));
        Verb Fold(EntityUid who) => em.System<SharedVerbSystem>()
            .GetLocalVerbs(door, who, typeof(AlternativeVerb))
            .SingleOrDefault(v => v.Text == Robust.Shared.Localization.Loc.GetString("bos-scribe-fold-module"));
        EntityUid EquipId(EntityUid who, string id)
        {
            var card = em.SpawnEntity(id, adjacent);
            Assert.That(em.System<InventorySystem>().TryEquip(who, card, "id", force: true));
            return card;
        }

        await pair.Server.WaitAssertion(() =>
        {
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, adjacent, map.Tile.Tile);
            door = em.SpawnEntity(doorPrototype, map.GridCoords);
            user = em.SpawnEntity("MobHuman", adjacent);
            outsider = em.SpawnEntity("MobHuman", adjacent);
            credential = EquipId(user, authorizedId);
            Assert.That(Fold(outsider), Is.Null);
            EquipId(outsider, otherFactionId);
            Assert.That(Fold(outsider), Is.Null);

            // A bypassed door permits entry even without matching credentials.
            em.GetComponent<AccessReaderComponent>(door).Enabled = false;
            Assert.That(em.System<SharedDoorSystem>().HasAccess(door, outsider), Is.True);
            Assert.That(Fold(outsider), Is.Null);
            Assert.That(Fold(user), Is.Not.Null);
            Fold(user)!.Act!();
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitPost(() => em.DeleteEntity(credential));
        await pair.RunSeconds(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(door), Is.True, "Losing access during folding must leave the door deployed.");
            Assert.That(Fold(user), Is.Null);
            EquipId(user, authorizedId);
            Fold(user)!.Act!();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(door), Is.False);
            door = em.SpawnEntity(doorPrototype, map.GridCoords);
            Assert.That(em.System<AccessReaderSystem>().GetMainAccessReader(door, out var reader), Is.True);
            reader!.AccessLists.Clear();
            Assert.That(Fold(outsider), Is.Null, "An unconfigured lock cannot authorize folding.");
            em.RemoveComponent<AccessReaderComponent>(door);
            Assert.That(Fold(outsider), Is.Null, "A missing reader cannot authorize folding.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FarmDeploysWithAnEmptyHandAndFoldsWithoutLosingItsCrop()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid user = default;
        EntityUid Find(bool packed)
        {
            var query = em.EntityQueryEnumerator<FieldDeploymentComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out var deploy, out var meta))
            {
                if (!em.IsQueuedForDeletion(uid) && deploy.Packed == packed &&
                    meta.EntityPrototype?.ID == (packed ? "MilitiaFarmKit" : "MilitiaFarm"))
                    return uid;
            }
            return EntityUid.Invalid;
        }
        void ClickKit() => em.EventBus.RaiseLocalEvent(Find(true), new InteractHandEvent(user, Find(true)));
        await pair.Server.WaitAssertion(() =>
        {
            var adjacent = map.GridCoords.Offset(new Vector2(-1, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, adjacent, map.Tile.Tile);
            user = em.SpawnEntity("MobHuman", adjacent);
            em.SpawnEntity("MilitiaFarmKit", map.GridCoords);
            ClickKit();
            Assert.That(Find(false), Is.EqualTo(EntityUid.Invalid));
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            var farm = Find(false);
            var crops = em.GetComponent<SettlementProjectComponent>(farm);
            crops.Ripe = true;
            crops.GrowthMinutes = 3;
            var verbs = em.System<SharedVerbSystem>().GetLocalVerbs(farm, user, typeof(AlternativeVerb));
            var fold = verbs.Single(v => v.Text == Robust.Shared.Localization.Loc.GetString("bos-scribe-fold-module"));
            fold.Act!();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<PackedSettlementEquipmentComponent>(Find(true)).Ripe, Is.True);
            ClickKit();
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() => Assert.That(em.GetComponent<SettlementProjectComponent>(Find(false)).Ripe));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SignalPistolDisplaysOpenAndClosedAndHasASpentCasing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server.EntMan;
        var client = pair.Client.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid user = default, pistol = default;
        NetEntity netPistol = default, netShell = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = server.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            pistol = server.SpawnEntity("MilitiaFlarePistol", map.GridCoords);
            netPistol = server.GetNetEntity(pistol);
            netShell = server.GetNetEntity(server.SpawnEntity("MilitiaSOSFlare", map.GridCoords));
        });
        foreach (var closed in new[] { true, false, true })
        {
            await pair.Server.WaitPost(() => server.System<SharedGunSystem>().SetBoltClosed(pistol,
                server.GetComponent<ChamberMagazineAmmoProviderComponent>(pistol), closed, user));
            await pair.RunTicksSync(15);
            await pair.Client.WaitAssertion(() =>
            {
                var sprite = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(client.GetEntity(netPistol));
                Assert.That(sprite.LayerMapTryGet(GunVisualLayers.Base, out var layer));
                var state = closed ? "base" : "bolt-open";
                Assert.That(sprite[layer].RsiState.Name, Is.EqualTo(state));
                Assert.That(sprite[layer].ActualRsi!.TryGetState(state, out _));
                var shell = client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(client.GetEntity(netShell));
                Assert.That(shell.LayerMapTryGet(AmmoVisualLayers.Base, out var casing));
                Assert.That(shell[casing].ActualRsi!.TryGetState("base-spent", out _));
            });
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TwoOperatingProjectsDrawEightRaiders()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var grids = em.System<SharedMapSystem>();
            for (var x = -14; x <= 14; x++)
            for (var y = -3; y <= 3; y++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            EntityUid Spawn(string id, int x) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, 0)));
            var beacon = Spawn("MilitiaBeacon", 0);
            var links = em.System<SharedDeviceLinkSystem>();
            var well = Spawn("MilitiaWell", -1);
            var farm = Spawn("MilitiaFarm", 1);
            links.LinkDefaults(null, beacon, well);
            links.LinkDefaults(null, beacon, farm);
            Spawn("MilitiaFarm", 3);
            var system = em.System<SettlementSystem>();
            var tower = em.GetComponent<SettlementBeaconComponent>(beacon);
            const string callSign = "Wendover Supply Post";
            em.EventBus.RaiseLocalEvent(beacon, new HandLabelerLabelChangedMessage(callSign));
            var mapSystem = em.System<WastelandMapSystem>();
            WastelandMapTrackedBlip[] Blips() =>
                mapSystem.BuildState(new WastelandMapComponent(), map.MapId, WastelandMapTacticalFeedKind.None).TrackedBlips;
            tower.RaidSeconds = 35;
            system.Update(5);
            Assert.That(Blips().Any(b => b.Kind == WastelandMapTrackedBlipKind.DistressSignal), Is.False);
            tower.RaidSeconds = 5;
            system.Update(5);
            Assert.That(tower.PendingAttackers, Is.EqualTo(4));
            var raidMob = tower.RaidMob;
            Assert.That(raidMob, Is.Not.Null);
            // Remove the chosen type from the pool so a second roll cannot pass by chance.
            tower.Raiders = tower.Raiders.Where(id => id != raidMob).ToList();
            system.Update(5);
            Assert.That(tower.PendingAttackers, Is.Zero);
            var attackers = em.EntityQuery<OutpostRaiderComponent>().Where(r => r.Objective == farm || r.Objective == well).ToList();
            Assert.That(attackers, Has.Count.EqualTo(8));
            foreach (var attacker in attackers)
            {
                Assert.That(em.GetComponent<MetaDataComponent>(attacker.Owner).EntityPrototype!.ID, Is.EqualTo(raidMob!.Value.Id));
                Assert.That(em.GetComponent<TimedDespawnComponent>(attacker.Owner).Lifetime, Is.EqualTo(600));
            }
            var flare = em.EntityQuery<SettlementSignalComponent>().Single(s => s.DistressCallSign == callSign).Owner;
            Assert.That(em.GetComponent<TransformComponent>(flare).Coordinates,
                Is.EqualTo(em.GetComponent<TransformComponent>(beacon).Coordinates));
            Assert.That(em.GetComponent<TimedDespawnComponent>(flare).Lifetime, Is.EqualTo(180));
            var distress = Blips().Single(b => b.Kind == WastelandMapTrackedBlipKind.DistressSignal);
            Assert.That(distress.Label, Does.Contain(callSign));
            Assert.That(Blips().Any(b => b.Kind == WastelandMapTrackedBlipKind.SettlementBeacon && b.Label == callSign), Is.False);
            em.DeleteEntity(flare);
            Assert.That(Blips().Any(b => b.Kind == WastelandMapTrackedBlipKind.SettlementBeacon && b.Label == callSign));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RaidBreachesWoodenBarricadeToReachProject()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityCoordinates At(int x, int y) => map.GridCoords.Offset(new Vector2(x + 0.5f, y + 0.5f));
        EntityUid barricade = default, farm = default;
        await pair.Server.WaitAssertion(() =>
        {
            var grids = em.System<SharedMapSystem>();
            for (var x = -1; x <= 15; x++)
            for (var y = -3; y <= 3; y++)
            {
                if (x < 7 && Math.Abs(y) > 1)
                    continue;
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, At(x, y), map.Tile.Tile);
                if (x < 7 && y != 0)
                    em.SpawnEntity("WallSolid", At(x, y));
            }

            var beacon = em.SpawnEntity("MilitiaBeacon", At(-1, 0));
            farm = em.SpawnEntity("MilitiaFarm", At(0, 0));
            barricade = em.SpawnEntity("Barricade", At(2, 0));
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, beacon, farm);
            var tower = em.GetComponent<SettlementBeaconComponent>(beacon);
            tower.Raiders = ["N14MobGhoulFeral"];
            tower.RaidSeconds = 5;
            em.System<SettlementSystem>().Update(5);
            var attackers = em.EntityQuery<OutpostRaiderComponent>().Where(r => r.Objective == farm).ToArray();
            Assert.That(attackers, Has.Length.EqualTo(4));
            foreach (var attacker in attackers)
            {
                Assert.That(em.GetComponent<TransformComponent>(attacker.Owner).Coordinates.X, Is.GreaterThan(At(2, 0).X));
                // Keep the NPCs awake even though the test has no player standing nearby.
                em.RemoveComponent<Content.Shared._Misfits.NPC.ProximityNPCComponent>(attacker.Owner);
                em.System<Content.Server.NPC.Systems.NPCSystem>().WakeNPC(attacker.Owner);
            }
        });
        await pair.RunSeconds(35);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(barricade), Is.False, "The raiders should destroy the barricade in the corridor.");
            Assert.That(!em.EntityExists(farm) || em.GetComponent<DamageableComponent>(farm).TotalDamage > 0, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RepairsConsumeTwoSteelAndFourWoodAndTakeTenSeconds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid well = default;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            well = Spawn("MilitiaWell");
            var steel = Spawn("SheetSteel10");
            var wood = Spawn("MaterialWoodPlank10");
            em.System<DamageableSystem>().TryChangeDamage(well, new DamageSpecifier { DamageDict = { ["Blunt"] = 85 } });
            foreach (var stack in new[] { steel, wood })
                em.EventBus.RaiseLocalEvent(well, new InteractUsingEvent(user, stack, well, map.GridCoords));
            Assert.That(em.GetComponent<StackComponent>(steel).Count, Is.EqualTo(8));
            Assert.That(em.GetComponent<StackComponent>(wood).Count, Is.EqualTo(6));
        });
        await pair.RunSeconds(8);
        await pair.Server.WaitAssertion(() => Assert.That(em.GetComponent<DamageableComponent>(well).TotalDamage.Float(), Is.EqualTo(85)));
        await pair.RunSeconds(3);
        await pair.Server.WaitAssertion(() => Assert.That(em.GetComponent<DamageableComponent>(well).TotalDamage.Float(), Is.Zero));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WindPowersThirtyTilesAndDeliveryRequiresTwoHundred()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid light = default, outside = default;
        await pair.Server.WaitAssertion(() =>
        {
            var grids = em.System<SharedMapSystem>();
            for (var x = 0; x <= 202; x++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);
            EntityUid Spawn(string id, int x) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, 0)));
            var archive = Spawn("MilitiaArchive", 0);
            var beacon = Spawn("MilitiaBeacon", 0);
            var other = Spawn("MilitiaBeacon", 200);
            var src = Spawn("MilitiaDepot", 0);
            var shortStop = Spawn("MilitiaDepot", 199);
            var dest = Spawn("MilitiaDepot", 200);
            var links = em.System<SharedDeviceLinkSystem>();
            links.LinkDefaults(null, beacon, src);
            links.LinkDefaults(null, other, dest);
            links.LinkDefaults(null, other, shortStop);
            var user = Spawn("MobHuman", 0);
            void Click(EntityUid target) => em.EventBus.RaiseLocalEvent(target, new InteractHandEvent(user, target));
            var shelf = em.GetComponent<NcStoreComponent>(dest);
            Assert.That(em.System<NcStoreSystem>().CanUseStore(dest, shelf, user));
            Assert.That(shelf.Listings.Count, Is.EqualTo(17));
            Assert.That(shelf.Listings.All(item => item.RemainingCount == 0));
            Click(src);
            var depot = em.GetComponent<CaravanDepotComponent>(src);
            Assert.That(depot.Outstanding, Is.Null);
            Assert.That(em.System<InventorySystem>().TryEquip(user, Spawn("MinutemenIDDogtagsPrivate", 0), "id", force: true));
            Click(src);
            Assert.That(depot.Outstanding, Is.Not.Null);
            var crate = depot.Outstanding!.Value;
            Assert.That(em.HasComponent<ItemComponent>(crate), Is.False);
            Assert.That(em.GetComponent<HeldSpeedModifierComponent>(crate).WalkModifier, Is.EqualTo(0.7f));
            var containers = em.System<SharedContainerSystem>();
            var container = containers.GetContainer(Spawn("CrateGenericSteel", 0), "entity_storage");
            Assert.That(containers.CanInsert(crate, container), Is.False);
            var xform = em.System<SharedTransformSystem>();
            xform.SetCoordinates(crate, map.GridCoords.Offset(new Vector2(199, 0)));
            xform.SetCoordinates(user, map.GridCoords.Offset(new Vector2(199, 0)));
            Assert.That(em.System<PullingSystem>().TryStartPull(user, crate));
            Assert.That(em.GetComponent<PhysicsComponent>(crate).FixedRotation, Is.True);
            Assert.That(em.GetComponent<TransformComponent>(crate).NoLocalRotation, Is.True);
            var db = em.GetComponent<ResearchServerComponent>(archive);
            var before = db.Points;
            Click(shortStop);
            Assert.That(db.Points, Is.EqualTo(before));
            Assert.That(em.GetComponent<NcStoreComponent>(shortStop).Listings.All(item => item.RemainingCount == 0));
            var nearlyFull = shelf.Listings.Single(item => item.ProductEntity == "Shovel");
            nearlyFull.RemainingCount = 9;
            Click(dest);
            Click(dest);
            Assert.That(db.Points, Is.EqualTo(before + 50));
            Assert.That(nearlyFull.RemainingCount, Is.EqualTo(10));
            Assert.That(shelf.Listings.Where(item => item != nearlyFull)
                .All(item => item.RemainingCount is >= 1 and <= 4));
            Assert.That(em.GetComponent<NcStoreComponent>(src).Listings.All(item => item.RemainingCount == 0));

            var outsider = Spawn("MobHuman", 200);
            var caps = Spawn("N14CurrencyCap100", 200);
            Assert.That(em.System<InventorySystem>().TryEquip(outsider, caps, "pocket1", force: true));
            var water = shelf.Listings.Single(item => item.ProductEntity == "DrinkWaterBottleFull");
            var available = water.RemainingCount;
            Assert.That(em.System<NcStoreLogicSystem>().TryBuy(water.Id, dest, shelf, outsider));
            Assert.That(water.RemainingCount, Is.EqualTo(available - 1));

            var depotKit = Spawn("MilitiaDepotKit", 200);
            var packed = new FieldModuleChangedFormEvent(depotKit);
            em.EventBus.RaiseLocalEvent(dest, ref packed);
            var rebuilt = Spawn("MilitiaDepot", 200);
            var deployed = new FieldModuleChangedFormEvent(rebuilt);
            em.EventBus.RaiseLocalEvent(depotKit, ref deployed);
            Assert.That(em.GetComponent<NcStoreComponent>(rebuilt).Listings.Select(item => item.RemainingCount),
                Is.EqualTo(shelf.Listings.Select(item => item.RemainingCount)));
            Spawn("MilitiaWind", 50);
            light = Spawn("MilitiaLamp", 80);
            outside = Spawn("MilitiaLamp", 81);
        });
        await pair.RunTicksSync(180);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(light).Powered);
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(outside).Powered, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
