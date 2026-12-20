#nullable enable

using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Throwing;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NPC.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.Generator;
using Content.Server.NPC.Systems;
using Content.Shared.Fluids;
using Content.Shared.Slippery;
using Content.Server.Lathe;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Shared.Stacks;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Physics.Components;
using Content.Server._NC.Trade;
using Content.Shared._Misfits.Scavenging;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.NPC;
using Content.Server._ReclamationProject.PowerArmor;
using Content.Shared._ReclamationProject.PowerArmor;
using Content.Shared.Hands;
using Content.Shared.Clothing;
using Content.Client._ReclamationProject.ScribeResearch;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Content.Shared.Overlays.Switchable;
using Content.Shared.Research.Prototypes;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Content.Server.NPC.HTN;
using Content.Server.Xenoarchaeology.Equipment.Systems;
using Content.Shared.Lock;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Map;
using Content.Server.Research.Systems;
using Content.Server.Xenoarchaeology.Equipment.Components;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Shared.Damage;
using Content.Shared.DeviceLinking;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Interaction;
using Content.Shared.Placeable;
using Content.Shared.Research.Components;
using Content.Shared.Xenoarchaeology.Equipment;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodResearchTest
{
    [Test]
    public async Task InitiateAccessAuthorizesBothResearchConsoles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var access = em.System<Content.Shared.Access.Systems.AccessReaderSystem>();
            var terminal = em.SpawnEntity("BoSScribeResearchTerminal", map.GridCoords);
            var analyzer = em.SpawnEntity("BoSScribeAnalyzer", map.GridCoords);
            Assert.That(access.IsAllowed(user, terminal), Is.False);
            Assert.That(access.IsAllowed(user, analyzer), Is.False);

            var spot = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var pad = em.SpawnEntity("BoSScribeFieldScanner", spot);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, analyzer));
            void Pair() => em.EventBus.RaiseLocalEvent(pad, new InteractUsingEvent(user, analyzer, pad, spot));
            var console = em.GetComponent<AnalysisConsoleComponent>(analyzer);
            var fold = em.GetComponent<FoldableComponent>(pad);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(pad, fold));
            Pair();
            Assert.That(console.AnalyzerEntity, Is.Null);

            var tag = em.SpawnEntity("N14IDBrotherhoodOfSteelHolotagInitiate", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(user, tag, "id", force: true));
            Assert.That(access.IsAllowed(user, terminal), Is.True);
            Assert.That(access.IsAllowed(user, analyzer), Is.True);
            Pair();
            Assert.That(console.AnalyzerEntity, Is.EqualTo(pad));
            Assert.That(em.System<SharedHandsSystem>().IsHolding(user, analyzer));
            Assert.That(em.System<SharedUserInterfaceSystem>().TryGetUiState<AnalysisConsoleUpdateState>(
                analyzer, ArtifactAnalzyerUiKey.Key, out var state));
            Assert.That(state!.AnalyzerConnected);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FieldDefenseRequiresBothSupplyBranches()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var terminal = em.SpawnEntity("BoSScribeResearchTerminal", map.GridCoords);
            var archive = em.SpawnEntity("BoSScribeResearchServer", map.GridCoords);
            var research = em.System<ResearchSystem>();
            research.RegisterClient(terminal, archive);
            research.ModifyServerPoints(archive, 100000);
            bool Buy(string project) => research.UnlockTechnology(terminal, "BoSDefense" + project, user);
            Assert.That(Buy("Cores"), Is.False);
            foreach (var id in new[] { "Fortifications", "Energy", "Cores", "Advanced" })
                Assert.That(Buy(id), Is.True, id);
            Assert.That(Buy("Sentry"), Is.False);
            Assert.That(Buy("Ballistics"));
            Assert.That(Buy("Sentry"));
            var bag = em.SpawnEntity("BoSFieldBarricadeBag", map.GridCoords);
            var storage = em.System<SharedStorageSystem>();
            var backpacks = new[] { "ClothingBackpack", "ClothingBackpackHolding" }
                .Select(id => em.SpawnEntity(id, map.GridCoords)).ToArray();
            var crates = new[] { "CrateGenericSteel", "N14CrateArmy", "CrateArtifactContainer" }
                .Select(id => em.SpawnEntity(id, map.GridCoords)).ToArray();
            var containers = em.System<SharedContainerSystem>();
            void CheckStowing()
            {
                foreach (var backpack in backpacks)
                    Assert.That(storage.Insert(backpack, bag, out _), Is.False);
                foreach (var crate in crates)
                {
                    var contents = containers.GetContainer(crate, "entity_storage");
                    Assert.That(containers.CanInsert(bag, contents), Is.False, $"Crate {em.ToPrettyString(crate)}");
                    Assert.That(containers.Insert(bag, contents), Is.False, $"Crate {em.ToPrettyString(crate)}");
                }
            }

            CheckStowing();
            Assert.That(storage.Insert(bag, em.SpawnEntity("Crowbar", map.GridCoords), out _), Is.False);
            for (var i = 0; i < 21; i++)
            {
                var kit = em.SpawnEntity(i % 2 == 0 ? "BoSFieldBarricadeKit" : "BoSFieldTurretKit", map.GridCoords);
                Assert.That(storage.Insert(bag, kit, out _), Is.EqualTo(i < 20), $"kit {i + 1}");
            }
            CheckStowing();
            var crateStorage = em.System<SharedEntityStorageSystem>();
            crateStorage.OpenStorage(crates[0]);
            Assert.That(crateStorage.TryCloseStorage(crates[0]), Is.True);
            Assert.That(containers.IsEntityInContainer(bag), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExpeditionResearchUnlocksInOrderAndEveryKitCountsAsOneSlot()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid fieldCase = default, user = default;
        NetEntity caseNetId = default;
        var loaded = new List<EntityUid>();
        async Task CheckSprite(int count)
        {
            await pair.RunTicksSync(12);
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                var entity = client.GetEntity(caseNetId);
                client.System<Robust.Client.GameObjects.AppearanceSystem>().FrameUpdate(0);
                var sprites = client.System<Robust.Client.GameObjects.SpriteSystem>();
                var layer = sprites.LayerMapGet(entity, "contents");
                var fill = count == 0 ? 0 : 1 + count / 5;
                Assert.That(sprites.LayerGetRsiState(entity, layer).Name, Is.EqualTo($"case-{fill}"));
                Assert.That(client.GetComponent<Robust.Client.GameObjects.SpriteComponent>(entity)[layer].Visible,
                    Is.True, $"The steel case must stay visible with {count} modules.");
            });
        }
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId), user);
            var archive = em.SpawnEntity("BoSScribeResearchServer", map.GridCoords);
            var terminal = em.SpawnEntity("BoSScribeResearchTerminal", map.GridCoords);
            var research = em.System<ResearchSystem>();
            research.RegisterClient(terminal, archive);
            research.ModifyServerPoints(archive, 30000);
            bool Buy(string id) => research.UnlockTechnology(terminal, "BoSPower" + id, user);
            Assert.That(Buy("Generation"), Is.False);
            Assert.That(Buy("Storage"), Is.False);
            Assert.That(Buy("Lighting"), Is.True);
            Assert.That(Buy("Storage"), Is.True);
            Assert.That(Buy("Generation"), Is.True);

            fieldCase = em.SpawnEntity("BoSFieldBarricadeBag", map.GridCoords);
            caseNetId = em.GetNetEntity(fieldCase);
        });
        await CheckSprite(0);
        var kits = new[] { "BoSExpeditionFloodlightKit", "BoSExpeditionCableReel", "BoSExpeditionBankKit",
            "BoSExpeditionGeneratorKit", "BoSFieldTurretKit", "BoSExpeditionChargerKit", "BoSExpeditionAirlockKit" };
        for (var slot = 0; slot < 20; slot++)
        {
            // Reels stack, so use barricades to fill the remaining slots.
            var id = slot < kits.Length ? kits[slot] : "BoSFieldBarricadeKit";
            await pair.Server.WaitAssertion(() =>
            {
                var storage = em.System<SharedStorageSystem>();
                var appearances = em.System<SharedAppearanceSystem>();
                var kit = em.SpawnEntity(id, map.GridCoords);
                Assert.That(storage.Insert(fieldCase, kit, out _), Is.True, id);
                loaded.Add(kit);
                Assert.That(appearances.TryGetData<int>(fieldCase, StackVisuals.Actual, out var shown));
                Assert.That(shown, Is.EqualTo(loaded.Count));
            });
            await CheckSprite(loaded.Count);
        }
        var uiKey = StorageComponent.StorageUiKey.Key;
        await pair.Server.WaitAssertion(() =>
        {
            var storage = em.System<SharedStorageSystem>();
            Assert.That(storage.Insert(fieldCase, em.SpawnEntity("BoSFieldBarricadeKit", map.GridCoords), out _), Is.False);
            storage.OpenStorageUI(fieldCase, user);
            Assert.That(em.System<SharedUserInterfaceSystem>().IsUiOpen(fieldCase, uiKey));
        });
        await CheckSprite(20);
        await pair.Server.WaitAssertion(() => em.System<SharedUserInterfaceSystem>().CloseUi(fieldCase, uiKey, user));
        await CheckSprite(20);
        await pair.Server.WaitAssertion(() =>
        {
            var appearances = em.System<SharedAppearanceSystem>();
            var contents = em.GetComponent<StorageComponent>(fieldCase).Container;
            for (var i = loaded.Count - 1; i >= 0; i--)
            {
                Assert.That(em.System<SharedContainerSystem>().Remove(loaded[i], contents));
                Assert.That(appearances.TryGetData<int>(fieldCase, StackVisuals.Actual, out var shown));
                Assert.That(shown, Is.EqualTo(i));
            }
        });
        await CheckSprite(0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OffDutyHolotagOpensInitiateDoors()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var offDuty = em.SpawnEntity("MobHuman", map.GridCoords);
            var tag = em.SpawnEntity("MisfitsIDBOSOffDuty", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(offDuty, tag, "id", force: true));
            var granted = em.GetComponent<Content.Shared.Access.Components.AccessComponent>(tag).Tags;
            var initiate = em.SpawnEntity("N14IDBrotherhoodOfSteelHolotagInitiate", map.GridCoords);
            var baseline = em.GetComponent<Content.Shared.Access.Components.AccessComponent>(initiate).Tags;
            Assert.That(granted.Select(level => level.Id),
                Is.EquivalentTo(baseline.Select(level => level.Id).Append("BOSOffDuty")));
            var doors = em.System<Content.Server.Doors.Systems.DoorSystem>();
            foreach (var (prototype, allowed) in new[]
                     {
                         ("N14DoorBunkerLockedBoSMidwest", true),
                         ("BoSExpeditionAirlock", true),
                         ("N14DoorBunkerGlassLockedBoSMidwestKnight", false),
                         ("ReclamationDoorBunkerBrotherhoodBrig", false),
                     })
            {
                var door = em.SpawnEntity(prototype, map.GridCoords);
                Assert.That(doors.HasAccess(door, offDuty), Is.EqualTo(allowed), prototype);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FieldAirlockUsesBrotherhoodAccess()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var origin = map.GridCoords;
        EntityUid user = default, kit = default, door = default;
        EntityUid FindAtDoor(string proto) => em.System<EntityLookupSystem>().GetEntitiesInRange(origin, 1)
            .Single(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == proto);
        AlternativeVerb? Fold() => em.System<SharedVerbSystem>().GetLocalVerbs(door, user, typeof(AlternativeVerb))
            .OfType<AlternativeVerb>().SingleOrDefault(verb => verb.Text == "Fold up");
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -2; x <= 2; x++)
                em.System<SharedMapSystem>().SetTile(map.Grid, origin.Offset(new Vector2(x, 0)), map.Tile.Tile);
            var proto = pair.Server.ResolveDependency<IPrototypeManager>();
            Assert.That(proto.Index<TechnologyPrototype>("BoSPowerGeneration").RecipeUnlocks
                .Any(recipe => recipe.Id == "BoSDesignExpeditionAirlockKit"));
            var lathe = em.SpawnEntity("BoSScribeProtolathe", origin.Offset(new Vector2(2, 0)));
            Assert.That(em.GetComponent<LatheComponent>(lathe).DynamicRecipes
                .Any(recipe => recipe.Id == "BoSDesignExpeditionAirlockKit"));
            user = em.SpawnEntity("MobHuman", origin.Offset(new Vector2(-1, 0)));
            var bank = em.SpawnEntity("BoSExpeditionBank", origin.Offset(new Vector2(-2, 0)));
            // A deployed bank receives its stored charge from the packed module.
            var battery = em.GetComponent<BatteryComponent>(bank);
            em.System<BatterySystem>().SetCharge(bank, battery.MaxCharge, battery);
            kit = em.SpawnEntity("BoSExpeditionAirlockKit", origin);
            em.EventBus.RaiseLocalEvent(kit, new InteractHandEvent(user, kit));
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(kit), Is.False);
            door = FindAtDoor("BoSExpeditionAirlock");
            Assert.That(em.GetComponent<TransformComponent>(door).Anchored);
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(door).Powered);
            var doors = em.System<Content.Server.Doors.Systems.DoorSystem>();
            Assert.That(doors.HasAccess(door, user), Is.False);
            Assert.That(Fold(), Is.Null);
            var id = em.SpawnEntity("N14IDBrotherhoodOfSteelHolotagScribe", origin);
            Assert.That(em.System<InventorySystem>().TryEquip(user, id, "id", force: true));
            Assert.That(doors.HasAccess(door, user));
            Assert.That(doors.TryOpen(door, user: user));
            Fold()!.Act!();
        });
        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(door), Is.False);
            Assert.That(em.EntityExists(FindAtDoor("BoSExpeditionAirlockKit")));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExpeditionPowerRunsTheLightsAndPacksRemainingFuelAndCharge()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid generator = default, bank = default, light = default, outside = default, user = default;
        float before = 0;
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -2; x <= 34; x++)
            for (var y = -1; y <= 1; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp,
                    map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            EntityUid Spawn(string id, int x, int y = 0) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, y)));
            user = Spawn("MobHuman", 0, -1);
            var reel = Spawn("BoSExpeditionCableReel", 0, -1);
            for (var x = 0; x <= 3; x++)
            {
                var click = new AfterInteractEvent(user, reel, null, map.GridCoords.Offset(new Vector2(x, 0)), true);
                em.EventBus.RaiseLocalEvent(reel, click);
                Assert.That(click.Handled, Is.True, $"Lay surface cable at {x}");
            }
            Assert.That(em.GetComponent<StackComponent>(reel).Count, Is.EqualTo(6));
            generator = Spawn("BoSExpeditionGenerator", 0);
            bank = Spawn("BoSExpeditionBank", 3);
            // The closer LV cable cannot reach this lamp. It must still find the bank at exactly 30 tiles.
            Spawn("CableApcExtension", 29);
            light = Spawn("BoSExpeditionFloodlight", 33);
            outside = Spawn("BoSExpeditionFloodlight", 34);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(generator, "tank", out var tank));
            Assert.That(solutions.TryAddReagent(tank!.Value, "WeldingFuel", 30));
            em.System<GeneratorSystem>().SetFuelGeneratorOn(generator, true);
        });
        await pair.RunTicksSync(360);
        await pair.Server.WaitAssertion(() =>
        {
            before = em.GetComponent<BatteryComponent>(bank).CurrentCharge;
            Assert.That(before, Is.GreaterThan(0), "Generator must charge the initially empty bank through the wire.");
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(light).Powered, Is.True);
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(outside).Powered, Is.False, "A lamp 31 tiles from the bank is outside its radius.");
            var fold = em.System<SharedVerbSystem>().GetLocalVerbs(generator, user, typeof(AlternativeVerb)).Single(v => v.Text == "Fold up");
            fold.Act!();
        });
        await pair.RunTicksSync(240);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(generator), Is.False);
            var kit = em.System<EntityLookupSystem>().GetEntitiesInRange(map.GridCoords, 2)
                .Single(e => em.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID == "BoSExpeditionGeneratorKit");
            Assert.That(em.System<SharedSolutionContainerSystem>().TryGetSolution(kit, "tank", out _, out var fuel));
            Assert.That(fuel!.Volume.Float(), Is.InRange(1f, 29.99f));
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(light).Powered, Is.True, "The bank must supply the lamp after packing the generator.");
            em.System<SharedTransformSystem>().SetCoordinates(user, map.GridCoords.Offset(new Vector2(3, -1)));
            var fold = em.System<SharedVerbSystem>().GetLocalVerbs(bank, user, typeof(AlternativeVerb)).Single(v => v.Text == "Fold up");
            fold.Act!();
        });
        await pair.RunTicksSync(240);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(bank), Is.False);
            var packed = em.System<EntityLookupSystem>().GetEntitiesInRange(map.GridCoords.Offset(new Vector2(3, 0)), 2)
                .Single(e => em.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID == "BoSExpeditionBankKit");
            Assert.That(em.GetComponent<BatteryComponent>(packed).CurrentCharge, Is.InRange(1f, 119999f));
            Assert.That(em.GetComponent<ApcPowerReceiverComponent>(light).Powered, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SentrySelectsHostileMobsAndIgnoresBystanders()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords;
            for (var x = -4; x <= 4; x++)
            for (var y = -4; y <= 4; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp,
                    origin.Offset(new Vector2(x, y)), map.Tile.Tile);
            EntityUid Spawn(string id, int x, int y) => em.SpawnEntity(id, origin.Offset(new Vector2(x, y)));
            var sentry = Spawn("BoSFieldTurret", 0, 0);
            var molerat = Spawn("N14MobMolerat", 2, 0);
            var deathclaw = Spawn("N14MobDeathclaw", 0, 3);
            Spawn("N14MobIguana", -2, 0);
            var ghoul = Spawn("N14MobGhoulFeral", 0, -2);
            Spawn("N14MobBrahmin", 2, 2);
            Spawn("MobHuman", -2, -2);
            var robot = Spawn("N14MobRobotProtectronHostile", 2, -2);
            var mutant = Spawn("ReclamationExpeditionSuperMutantMelee", 0, 2);
            var raider = Spawn("N14MobRaiderFernMelee", 3, 0);
            var aggressor = Spawn("N14MobGhoulFeral", -1, 3);
            var factions = em.System<Content.Shared.NPC.Systems.NpcFactionSystem>();
            factions.ClearFactions(aggressor);
            factions.AddFaction(aggressor, "Dragon");
            Assert.That(factions.IsEntityHostile(sentry, aggressor), Is.False);
            Assert.That(factions.IsEntityHostile(aggressor, sentry), Is.True);
            var brain = em.GetComponent<HTNComponent>(sentry);
            var utility = em.System<NPCUtilitySystem>();
            var candidates = utility.GetEntities(brain.Blackboard, "BoSFieldTurretTargets", bestOnly: false);
            Assert.That(candidates.Entities.Keys, Is.EquivalentTo(new[] { molerat, deathclaw, ghoul, robot, mutant, raider, aggressor }));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FieldSentryDeploysFiresAtFeralGhoulAndPacksRemainingRounds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid user = default, kit = default, turret = default, ghoul = default;
        int remaining = 0;
        EntityUid? Find(string id)
        {
            var entities = em.EntityQueryEnumerator<Content.Shared._ReclamationProject.ScribeResearch.FieldDeploymentComponent, MetaDataComponent>();
            while (entities.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == id && !em.IsQueuedForDeletion(uid))
                    return uid;
            }
            return null;
        }

        void Click(EntityUid target)
        {
            var click = new InteractHandEvent(user, target);
            em.EventBus.RaiseLocalEvent(target, click);
            Assert.That(click.Handled, Is.True);
        }

        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -4; x <= 9; x++)
            for (var y = -4; y <= 4; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp,
                    map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            user = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(-1, 0)));
            pair.Server.PlayerMan.SetAttachedEntity(pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId), user);
            kit = em.SpawnEntity("BoSFieldTurretKit", map.GridCoords);
            Click(kit);
            Assert.That(Find("BoSFieldTurret"), Is.Null, "Deploy should take time.");
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Find("BoSFieldTurret"), Is.Not.Null, "Ground click must deploy the sentry.");
            turret = Find("BoSFieldTurret")!.Value;
            ghoul = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(5, 0)));
        });
        await pair.RunTicksSync(420);
        await pair.Server.WaitAssertion(() =>
        {
            var feed = em.GetComponent<BasicEntityAmmoProviderComponent>(turret);
            Assert.That(feed.Count, Is.LessThan(150), "The deployed NPC must actually fire.");
            Assert.That(em.GetComponent<DamageableComponent>(ghoul).TotalDamage.Float(), Is.GreaterThan(0), "A real round must hit the feral.");
            em.DeleteEntity(ghoul);
            remaining = feed.Count!.Value;
            var turretXform = em.GetComponent<TransformComponent>(turret);
            em.System<SharedTransformSystem>().SetCoordinates(user, turretXform.Coordinates.Offset(new Vector2(0, -1)));
            var verbs = em.System<SharedVerbSystem>().GetLocalVerbs(turret, user, typeof(AlternativeVerb));
            Assert.That(verbs.Select(v => v.Text), Does.Contain("Fold up"),
                $"Turret {turretXform.Coordinates} grid {turretXform.GridUid}, user {em.GetComponent<TransformComponent>(user).Coordinates}, " +
                $"in reach {em.System<SharedInteractionSystem>().InRangeAndAccessible(user, turret)}, " +
                $"can interact {em.System<Content.Shared.ActionBlocker.ActionBlockerSystem>().CanInteract(user, turret)}");
            var fold = verbs.Single(v => v.Text == "Fold up");
            fold.Act!();
            Assert.That(Find("BoSFieldTurretKit"), Is.Null);
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Find("BoSFieldTurret"), Is.Null);
            kit = Find("BoSFieldTurretKit")!.Value;
            Click(kit);
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            var redeployed = Find("BoSFieldTurret")!.Value;
            Assert.That(em.GetComponent<BasicEntityAmmoProviderComponent>(redeployed).Count, Is.EqualTo(remaining));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FieldBarricadeDeploymentCanBeInterruptedAndRetainsDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid user = default, kit = default, barrier = default;
        var origin = map.GridCoords;
        EntityUid? Find(string id)
        {
            var modules = em.EntityQueryEnumerator<Content.Shared._ReclamationProject.ScribeResearch.FieldDeploymentComponent, MetaDataComponent>();
            while (modules.MoveNext(out var uid, out _, out var meta))
                if (meta.EntityPrototype?.ID == id && !em.IsQueuedForDeletion(uid))
                    return uid;
            return null;
        }
        void Click() => em.EventBus.RaiseLocalEvent(kit, new InteractHandEvent(user, kit));
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -4; x <= 2; x++)
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, origin.Offset(new Vector2(x, 0)), map.Tile.Tile);
            user = em.SpawnEntity("MobHuman", origin.Offset(new Vector2(-1, 0)));
            kit = em.SpawnEntity("BoSFieldBarricadeKit", origin);
            Click();
            em.System<SharedTransformSystem>().SetCoordinates(user, origin.Offset(new Vector2(-4, 0)));
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Find("BoSFieldBarricade"), Is.Null);
            Assert.That(em.EntityExists(kit));
            em.System<SharedTransformSystem>().SetCoordinates(user, origin.Offset(new Vector2(-1, 0)));
            Click();
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            barrier = Find("BoSFieldBarricade")!.Value;
            var transform = em.GetComponent<TransformComponent>(barrier);
            Assert.That(transform.Anchored, Is.True);
            var start = transform.LocalRotation;
            var turns = em.System<SharedVerbSystem>().GetLocalVerbs(barrier, user, typeof(Verb))
                .Where(v => v.Category == VerbCategory.Rotate).ToList();
            turns.Single(v => v.Priority == 0).Act!();
            Assert.That((transform.LocalRotation - start).Degrees, Is.EqualTo(90).Within(0.01));
            turns.Single(v => v.Priority == -1).Act!();
            Assert.That((transform.LocalRotation - start).Degrees, Is.EqualTo(0).Within(0.01));
            Assert.That(transform.Anchored, Is.True);
            var injury = new DamageSpecifier();
            injury.DamageDict["Blunt"] = 40;
            em.System<DamageableSystem>().SetDamage(barrier, em.GetComponent<DamageableComponent>(barrier), injury);
            var fold = em.System<SharedVerbSystem>().GetLocalVerbs(barrier, user, typeof(AlternativeVerb)).Single(v => v.Text == "Fold up");
            fold.Act!();
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
        {
            kit = Find("BoSFieldBarricadeKit")!.Value;
            Click();
        });
        await pair.RunTicksSync(220);
        await pair.Server.WaitAssertion(() =>
            Assert.That(em.GetComponent<DamageableComponent>(Find("BoSFieldBarricade")!.Value).TotalDamage.Float(), Is.EqualTo(40)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeployedSentryRaisesSecondWaveOddsAndSalvagesItsLastRound()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            var tile = maps.CoordinatesToTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords);
            var origin = maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, tile);
            var scanner = em.SpawnEntity("BoSScribeFieldScanner", origin);
            var encounters = em.System<ScribeScanEncounterSystem>();
            float Chance() => encounters.GetBossChance((scanner, em.GetComponent<ScribeScanEncounterComponent>(scanner)));
            em.SpawnEntity("BoSFieldTurretKit", origin);
            Assert.That(Chance(), Is.EqualTo(0.05f));
            EntityUid Deploy(int x)
            {
                var coords = origin.Offset(new Vector2(x, 0));
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, coords, map.Tile.Tile);
                return em.SpawnEntity("BoSFieldTurret", coords);
            }
            Deploy(31);
            Assert.That(Chance(), Is.EqualTo(0.05f));
            var turret = Deploy(30);
            Assert.That(Chance(), Is.EqualTo(0.8f));
            var feed = em.GetComponent<BasicEntityAmmoProviderComponent>(turret);
            Assert.That(feed.Count, Is.EqualTo(150));

            void Fire(int shots)
            {
                var take = new TakeAmmoEvent(shots, new(), origin, turret);
                em.EventBus.RaiseLocalEvent(turret, take);
                Assert.That(take.Ammo.Count, Is.EqualTo(shots));
                var fired = new GunShotEvent(turret, take.Ammo);
                em.EventBus.RaiseLocalEvent(turret, ref fired);
                foreach (var (round, _) in take.Ammo)
                    em.DeleteEntity(round);
            }
            Fire(149);
            Assert.That(feed.Count, Is.EqualTo(1));
            Assert.That(Chance(), Is.EqualTo(0.8f));
            Fire(1);
            Assert.That(Chance(), Is.EqualTo(0.05f));
            Assert.That(em.IsQueuedForDeletion(turret));
            var materials = new Dictionary<string, int>();
            var position = em.GetComponent<TransformComponent>(turret).Coordinates;
            var stacks = em.EntityQueryEnumerator<StackComponent, TransformComponent>();
            while (stacks.MoveNext(out var uid, out var stack, out var transform))
            {
                if (transform.Coordinates == position)
                    materials[em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID] = stack.Count;
            }
            Assert.That(materials, Is.EquivalentTo(new Dictionary<string, int> { ["N14Scrap1"] = 5, ["N14ScrapSteel1"] = 10 }));
        });
        await pair.CleanReturnAsync();
    }

    [TestPrototypes]
    private const string PriceFixture = """
        - type: entity
          id: TestScribePriceRelic
          parent: BoSSuspiciousMachine
          components:
          - type: Artifact
            pointsPerNode: 160
            pointDangerMultiplier: 1
        """;

    private static (EntityUid Relic, ArtifactNode Node) SpawnTriggerSample(IEntityManager em, TestMapData map, string trigger,
        string effect = "BoSRelicSmoke")
    {
        var relic = em.CreateEntityUninitialized("BoSSuspiciousMachine", map.GridCoords);
        var artifact = em.GetComponent<ArtifactComponent>(relic);
        Assert.That(artifact.AllowedTriggers!.Select(id => id.Id), Does.Contain(trigger));
        Assert.That(artifact.AllowedEffects!.Select(id => id.Id), Does.Contain(effect));
#pragma warning disable RA0002 // Set up one deterministic node before the artifact initializes.
        artifact.AllowedTriggers = [trigger];
        artifact.AllowedEffects = [effect];
        artifact.NodesMin = 1;
        artifact.NodesMax = 2;
        artifact.LastActivationTime = -artifact.CooldownTime;
#pragma warning restore RA0002
        em.InitializeAndStartEntity(relic, map.MapId);
        var node = artifact.NodeTree.Single();
        node.Scanned = true; // These fixtures exercise the reaction after its scan.
        Assert.That(node.Trigger.ToString(), Is.EqualTo(trigger));
        return (relic, node);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SouthVentWarnsBeforeBurnAndShove(bool containDuringWarning)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid front = default, dodger = default;
        Vector2 start = default;
        float Heat(EntityUid mob) => em.GetComponent<DamageableComponent>(mob).Damage.DamageDict.GetValueOrDefault("Heat").Float();
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            for (var y = -4; y <= 1; y++)
            for (var x = -1; x <= 2; x++)
                maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            var (relic, _) = SpawnTriggerSample(em, map, "BoSRelicElectricity", "BoSRelicPressureRelief");
            front = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0,-1)));
            dodger = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0,-2)));
            start = em.System<SharedTransformSystem>().GetMapCoordinates(front).Position;
            Assert.That(em.System<ArtifactSystem>().TryActivateArtifact(relic));
            Assert.That(em.HasComponent<ScribeVentingComponent>(relic));
            Assert.That(Heat(front), Is.Zero);
            em.System<SharedTransformSystem>().SetCoordinates(dodger, map.GridCoords.Offset(new Vector2(1,-2)));
            if (containDuringWarning)
                em.System<ScribeRelicSystem>().Contain(relic, em.GetComponent<ArtifactComponent>(relic),
                    em.GetComponent<ScribeRelicComponent>(relic));
        });
        await pair.Server.WaitRunTicks(90);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Heat(dodger), Is.Zero);
            Assert.That(Heat(front) > 0, Is.EqualTo(!containDuringWarning));
            if (!containDuringWarning)
                Assert.That(em.System<SharedTransformSystem>().GetMapCoordinates(front).Position.Y, Is.LessThan(start.Y - 0.4f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SurgePullsOnlyLooseMagneticItems()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var (relic, _) = SpawnTriggerSample(em, map, "BoSRelicElectricity", "BoSRelicMagneticSurge");
            EntityUid At(string id, float x) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, 0)));
            var crowbar = At("N14Crowbar", 2);
            var scrap = At("N14Scrap1", -2);
            var glass = At("Beaker", 1);
            var far = At("N14Wrench", 6);
            var user = At("MobHuman", 1);
            var held = At("N14Wrench", 1);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(user, held));
            Vector2 Velocity(EntityUid ent) => em.GetComponent<PhysicsComponent>(ent).LinearVelocity;
            Assert.That(em.System<ArtifactSystem>().TryActivateArtifact(relic));
            Assert.That(Velocity(crowbar).X, Is.Negative);
            Assert.That(Velocity(scrap).X, Is.Positive);
            Assert.That(Velocity(far), Is.EqualTo(Vector2.Zero));
            Assert.That(Velocity(glass), Is.EqualTo(Vector2.Zero));
            Assert.That(Velocity(user), Is.EqualTo(Vector2.Zero));
            Assert.That(hands.IsHolding(user, held));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CoolantMakesAMoppableSlipperyPuddle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var (relic, _) = SpawnTriggerSample(em, map, "BoSRelicElectricity", "BoSRelicCoolantLeak");
            Assert.That(em.System<ArtifactSystem>().TryActivateArtifact(relic));
            var puddles = em.System<PuddleSystem>();
            Assert.That(puddles.TryGetPuddle(map.Tile, out var puddle));
            Assert.That(em.HasComponent<SlipperyComponent>(puddle));
            var mop = em.SpawnEntity("MopItem", map.GridCoords);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(mop, AbsorbentComponent.SolutionName, out var wetMop));
            Assert.That(solutions.TryAddReagent(wetMop!.Value, "Water", 15));
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<AbsorbentSystem>().Mop(user, puddle, mop, em.GetComponent<AbsorbentComponent>(mop));
            Assert.That(wetMop.Value.Comp.Solution.GetTotalPrototypeQuantity("BoSRelicCoolant").Float(), Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BeaconDrawsNearbyFeralToTheBroadcastLocation()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid feral = default, relic = default, far = default, follower = default;
        await pair.Server.WaitAssertion(() =>
        {
            var gravity = em.EnsureComponent<Content.Shared.Gravity.GravityComponent>(map.Grid);
            gravity.Inherent = true;
            gravity.EnabledVV = true;
            for (var x = -1; x <= 14; x++)
            for (var y = -1; y <= 2; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            (relic, _) = SpawnTriggerSample(em, map, "BoSRelicElectricity", "BoSRelicDistressBeacon");
            feral = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(5,0)));
            far = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(14,0)));
            follower = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(3,1)));
            em.EnsureComponent<RecruitedFollowerComponent>(follower);
            // The headless fixture has no player nearby to keep the test ghoul awake.
            em.RemoveComponent<Content.Shared._Misfits.NPC.ProximityNPCComponent>(feral);
        });
        // Let map initialization and deferred changes to sleeping mobs finish before the activation.
        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            var originalTask = em.GetComponent<HTNComponent>(feral).RootTask;
            Assert.That(em.System<ArtifactSystem>().TryActivateArtifact(relic));
            Assert.That(em.HasComponent<ScribeBeaconInvestigationComponent>(feral));
            Assert.That(em.HasComponent<ScribeBeaconInvestigationComponent>(far), Is.False);
            Assert.That(em.HasComponent<ScribeBeaconInvestigationComponent>(follower), Is.False);
            Assert.That(em.GetComponent<ScribeBeaconInvestigationComponent>(feral).OriginalTask, Is.SameAs(originalTask));
            em.System<SharedTransformSystem>().SetCoordinates(relic, map.GridCoords.Offset(new Vector2(9,0)));
            Assert.That(em.GetComponent<ScribeBeaconInvestigationComponent>(feral).Destination.EntityId, Is.EqualTo(map.Grid.Owner));
        });
        await pair.Server.WaitRunTicks(100);
        await pair.Server.WaitAssertion(() =>
        {
            var route = em.TryGetComponent<NPCSteeringComponent>(feral, out var steering) ? steering.Status.ToString() : "none";
            Assert.That(em.System<SharedTransformSystem>().GetMapCoordinates(feral).Position.X, Is.LessThan(4.8f),
                $"Awake={em.System<NPCSystem>().IsAwake(feral)}, route={route}, investigation={em.HasComponent<ScribeBeaconInvestigationComponent>(feral)}");
        });
        await pair.Server.WaitRunTicks(400);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<ScribeBeaconInvestigationComponent>(feral), Is.False);
            Assert.That(em.GetComponent<HTNComponent>(feral).Blackboard.ContainsKey(NPCBlackboard.FollowTarget), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChapterProtolatheLoadsWastelandStacksAndPrintsOnlyUnlockedDesigns()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var protos = pair.Server.ProtoMan;
        EntityUid archive = default, terminal = default, printer = default;
        await pair.Server.WaitAssertion(() =>
        {
            archive = em.SpawnEntity("BoSScribeResearchServer", map.GridCoords);
            terminal = em.SpawnEntity("BoSScribeResearchTerminal", map.GridCoords);
            printer = em.SpawnEntity("BoSScribeProtolathe", map.GridCoords);
        });
        await pair.Server.WaitRunTicks(10);
        await pair.Server.WaitAssertion(() =>
        {
            const string design = "BoSDesignMisfitsBoSSquireArmor";
            var recipe = protos.Index<LatheRecipePrototype>(design);
            var machine = em.GetComponent<LatheComponent>(printer);
            var lathe = em.System<LatheSystem>();
            var storage = em.System<SharedMaterialStorageSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.GetComponent<ResearchClientComponent>(printer).Server, Is.EqualTo(archive));
            var designs = protos.EnumeratePrototypes<TechnologyPrototype>()
                .Where(t => t.Discipline == "BoSSalvage" || t.Discipline == "BoSFieldDefense" || t.Discipline == "BoSExpeditionPower").SelectMany(t => t.RecipeUnlocks).Distinct().ToArray();
            Assert.That(machine.DynamicRecipes, Is.EquivalentTo(designs));
            Assert.That(lathe.GetAvailableRecipes(printer, machine), Is.Empty);

            foreach (var material in designs.SelectMany(id => protos.Index(id).Materials.Keys).Distinct())
            {
                var feed = protos.Index(material).StackEntity!.Value;
                Assert.That(feed.ToString(), Does.StartWith("N14"));
                var sample = em.SpawnEntity(feed, map.GridCoords);
                Assert.That(storage.TryInsertMaterialEntity(user, sample, printer), Is.True, feed.ToString());
                Assert.That(storage.GetAvailableMaterialAmount(printer, material), Is.EqualTo(100));
            }
            foreach (var (material, amount) in recipe.Materials)
            {
                while (storage.GetAvailableMaterialAmount(printer, material) < amount)
                {
                    var sample = em.SpawnEntity(protos.Index(material).StackEntity!.Value, map.GridCoords);
                    Assert.That(storage.TryInsertMaterialEntity(user, sample, printer));
                }
            }
            Assert.That(lathe.TryAddToQueue(printer, recipe), Is.False);
            var research = em.System<ResearchSystem>();
            research.ModifyServerPoints(archive, 1000);
            var badge = em.SpawnEntity("N14IDBrotherhoodOfSteelHolotagScribe", map.GridCoords);
            Assert.That(em.System<InventorySystem>().TryEquip(user, badge, "id", force: true));
            em.EventBus.RaiseLocalEvent(terminal, new ConsoleUnlockTechnologyMessage("BoSSalvageFieldIssue")
                { Actor = user, UiKey = ResearchConsoleUiKey.Key });
            Assert.That(lathe.GetAvailableRecipes(printer, machine), Does.Contain((ProtoId<LatheRecipePrototype>) design));
            Assert.That(lathe.TryAddToQueue(printer, recipe));
            foreach (var (material, amount) in recipe.Materials)
                Assert.That(storage.GetAvailableMaterialAmount(printer, material), Is.LessThan(amount));
            Assert.That(lathe.TryStartProducing(printer));
            lathe.FinishProducing(printer);
            Assert.That(em.System<EntityLookupSystem>().GetEntitiesInRange(map.GridCoords, 2)
                .Any(e => em.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID == "MisfitsBoSSquireArmor"));
            Assert.That(lathe.GetAvailableRecipes(printer, machine), Does.Not.Contain((ProtoId<LatheRecipePrototype>) "BoSDesignReclamationT51PlateChest"));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("BoSRelicElectricity", "N14Multitool", "N14Crowbar")]
    [TestCase("BoSRelicPrying", "N14Crowbar", "N14Multitool")]
    public async Task RelicToolNodeRequiresItsMatchingTool(string trigger, string matching, string other)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var (relic, node) = SpawnTriggerSample(em, map, trigger);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            void UseTool(string id)
            {
                var tool = em.SpawnEntity(id, map.GridCoords);
                Assert.That(hands.TryPickup(user, tool));
                em.System<SharedInteractionSystem>().InteractUsing(user, tool, relic, map.GridCoords);
                Assert.That(hands.TryDrop(user, tool));
            }
            UseTool(other);
            Assert.That(node.Triggered, Is.False);
            UseTool(matching);
            Assert.That(node.Triggered, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("BoSRelicHemo", "Blood", true)]
    [TestCase("BoSRelicHemo", "WastelandBlood", true)]
    [TestCase("BoSRelicHemo", "NightstalkerBlood", true)]
    [TestCase("BoSRelicHemo", "RadAway", false)]
    [TestCase("BoSRelicChemical", "RadAway", true)]
    [TestCase("BoSRelicChemical", "WeldingFuel", true)]
    [TestCase("BoSRelicChemical", "SpaceCleaner", true)]
    [TestCase("BoSRelicChemical", "Water", false)]
    [TestCase("BoSRelicChemical", "Blood", false)]
    [TestCase("BoSRelicChemical", "RadAway", false, true)]
    public async Task RelicRespondsToThrownLiquid(string trigger, string reagent, bool activates, bool contained = false)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var (relic, node) = SpawnTriggerSample(em, map, trigger);
            if (contained)
                em.System<ScribeRelicSystem>().Contain(relic, em.GetComponent<ArtifactComponent>(relic),
                    em.GetComponent<ScribeRelicComponent>(relic));

            var bucket = em.SpawnEntity("Bucket", map.GridCoords);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(bucket, "bucket", out var solution));
            Assert.That(solutions.TryAddReagent(solution!.Value, reagent, 20));
            var land = new LandEvent(null, false);
            em.EventBus.RaiseLocalEvent(bucket, ref land);
            Assert.That(solution.Value.Comp.Solution.Volume.Float(), Is.Zero);
            Assert.That(node.Triggered, Is.EqualTo(activates));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("BoSRelicChemical", "RadAway", true, true)]
    [TestCase("BoSRelicChemical", "Blood", false, true)]
    [TestCase("BoSRelicHemo", "Blood", true, false)]
    [TestCase("TriggerWater", "Water", true, false)]
    public async Task PourSampleOntoRelicOrItsPad(string trigger, string reagent, bool reacts, bool clickPad)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid relic = default, pad = default;
        await pair.Server.WaitAssertion(() =>
        {
            pad = em.SpawnEntity("BoSScribeFieldScanner", map.GridCoords);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(pad, em.GetComponent<FoldableComponent>(pad)));
            (relic, _) = SpawnTriggerSample(em, map, trigger);
        });
        await pair.Server.WaitRunTicks(5);
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var beaker = em.SpawnEntity("Beaker", map.GridCoords);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(beaker, out var source, out var contents));
            Assert.That(solutions.TryAddReagent(source!.Value, reagent, 20));
            var target = clickPad ? pad : relic;
            var click = new InteractUsingEvent(user, beaker, target, map.GridCoords);
            em.EventBus.RaiseLocalEvent(target, click);
            Assert.That(click.Handled);
            Assert.That(contents!.Volume.Float(), Is.EqualTo(20f - em.GetComponent<Content.Shared.Chemistry.Components.SolutionTransferComponent>(beaker).TransferAmount.Float()));
            Assert.That(em.GetComponent<ArtifactComponent>(relic).NodeTree.Single().Triggered, Is.EqualTo(reacts));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EmptyingContainerOnTileTouchesOnlyExposedRelicsOnThatTile()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            var (_, node) = SpawnTriggerSample(em, map, "BoSRelicChemical");
            var (other, adjacent) = SpawnTriggerSample(em, map, "BoSRelicChemical");
            em.System<SharedTransformSystem>().SetCoordinates(other, map.GridCoords.Offset(Vector2.UnitX));
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var beaker = em.SpawnEntity("Beaker", map.GridCoords);
            var solutions = em.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(beaker, out var source, out var contents));
            Assert.That(solutions.TryAddReagent(source!.Value, "RadAway", 20));
            var verb = em.System<SharedVerbSystem>().GetLocalVerbs(beaker, user, typeof(Verb))
                .Single(v => v.Text == Robust.Shared.Localization.Loc.GetString("spill-target-verb-get-data-text"));
            verb.Act!();
            Assert.That(contents!.Volume.Float(), Is.Zero);
            Assert.That(node.Triggered);
            Assert.That(adjacent.Triggered, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BrotherhoodVendorPaysCapsForTheQuotedRelicAndReturnsTheCarrier()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords;
            EntityUid Spawn(string id) => em.SpawnEntity(id, coords);
            var vendor = Spawn("ReclamationSupplyBrotherhoodVendor");
            var otherVendor = Spawn("ReclamationSupplyTownVendor");
            var seller = Spawn("MobHuman");
            var hands = em.System<SharedHandsSystem>();
            var inventory = em.System<InventorySystem>();
            var verbs = em.System<SharedVerbSystem>();
            Verb? Offer(EntityUid target) => verbs.GetLocalVerbs(target, seller, typeof(Verb))
                .SingleOrDefault(v => v.Text.StartsWith("Sell ") && v.Text.EndsWith(" caps"));
            var wallet = em.System<NcStoreInventorySystem>();
            int Caps() => wallet.BuildInventorySnapshot(seller).StackTypeCounts.GetValueOrDefault("Caps");
            Assert.That(inventory.TryEquip(seller, Spawn("BoSScribeGroundingGloves"), "gloves", force: true));
            var relic = Spawn("TestScribePriceRelic");
            Assert.That(hands.TryPickup(seller, relic));
            Assert.That(Offer(vendor), Is.Null, "The sale requires the vendor's usual access.");
            Assert.That(inventory.TryEquip(seller, Spawn("N14IDBrotherhoodOfSteelHolotagScribe"), "id", force: true));
            Assert.That(Offer(otherVendor), Is.Null);
            var fresh = Offer(vendor);
            Assert.That(fresh?.Text, Does.EndWith("25 caps"));
            var art = em.GetComponent<ArtifactComponent>(relic);
            var artifacts = em.System<ArtifactSystem>();
            var total = (int) artifacts.GetLifetimeResearchPointValue(relic, art);
            Assert.That(total, Is.Positive);
            artifacts.AdjustConsumedPoints(relic, total / 2, art);
            fresh!.Act!();
            Assert.That(em.EntityExists(relic), "An outdated price must be quoted again.");
            Assert.That(Offer(vendor)?.Text, Does.EndWith("138 caps"));
            artifacts.AdjustConsumedPoints(relic, total - art.ConsumedPoints, art);
            var full = Offer(vendor);
            Assert.That(full?.Text, Does.EndWith("250 caps"));
            full!.Act!();
            full.Act!();
            Assert.That(em.EntityExists(relic), Is.False);
            Assert.That(Caps(), Is.EqualTo(250), "A repeat sale must not pay again.");

            var carrier = Spawn("BoSScribeRelicCase");
            var sample = Spawn("BoSWarpedRelay");
            var specimen = em.GetComponent<ArtifactComponent>(sample);
            em.System<ScribeRelicSystem>().Contain(sample, specimen, em.GetComponent<ScribeRelicComponent>(sample));
            artifacts.AdjustConsumedPoints(sample, (int) artifacts.GetLifetimeResearchPointValue(sample, specimen), specimen);
            var caps = hands.EnumerateHeld(seller).Single();
            Assert.That(hands.TryDrop(seller, caps));
            Assert.That(hands.TryPickup(seller, carrier));
            var locks = em.System<LockSystem>();
            Assert.That(locks.TryUnlock(carrier, seller));
            Assert.That(em.System<SharedStorageSystem>().Insert(carrier, sample, out _));
            Assert.That(locks.TryLock(carrier, seller));
            Assert.That(Offer(vendor), Is.Null);
            Assert.That(locks.TryUnlock(carrier, seller));
            var contained = Offer(vendor);
            Assert.That(contained?.Text, Does.EndWith("250 caps"));
            contained!.Act!();
            Assert.That(em.EntityExists(sample), Is.False);
            Assert.That(hands.IsHolding(seller, carrier));
            Assert.That(em.GetComponent<StorageComponent>(carrier).Container.ContainedEntities, Is.Empty);
            Assert.That(Caps(), Is.EqualTo(250), "The second payout is in hand. The first was dropped.");
            Assert.That(Offer(vendor), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScrapSearchHasOneIndependentRelicDrawWithEvenOddsOverSixPiles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid pileToSearch = default, scavenger = default;
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "N14JunkPile1", "N14JunkPile1Refilling12" })
            {
                var pile = em.SpawnEntity(id, map.GridCoords);
                var bonus = em.GetComponent<JunkPileSearchableComponent>(pile).BonusContents;
                var relics = bonus.Where(e => e.GroupId == "scribeRelic").ToArray();
                var prizes = relics.Where(e => e.PrototypeId.HasValue).ToArray();
                Assert.That(prizes.Select(e => e.PrototypeId!.Value.ToString()), Is.EquivalentTo(new[]
                {
                    "BoSSuspiciousMachine", "BoSWarpedRelay", "BoSTelemetryUnit",
                }));
                Assert.That(prizes.All(e => e.Amount == 1 && e.MaxAmount <= 1));
                var chance = prizes.Sum(e => e.SpawnProbability) / relics.Sum(e => e.SpawnProbability);
                Assert.That(1 - Math.Pow(1 - chance, 6), Is.EqualTo(0.5).Within(0.00001));
                Assert.That(bonus.Any(e => e.GroupId == "gameHolotape"));
            }

            pileToSearch = em.SpawnEntity("N14JunkPile1Refilling1", map.GridCoords);
            var searchable = em.GetComponent<JunkPileSearchableComponent>(pileToSearch);
            // Force this one pile's successful draw, then use the normal search and cooldown.
            searchable.BonusContents = searchable.BonusContents
                .Where(e => e.PrototypeId?.ToString() == "BoSSuspiciousMachine").ToList();
            scavenger = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EventBus.RaiseLocalEvent(pileToSearch, new InteractHandEvent(scavenger, pileToSearch));
        });
        await pair.Server.WaitRunTicks(30);
        int FoundRelics() => em.System<EntityLookupSystem>()
            .GetEntitiesInRange<ScribeRelicComponent>(map.GridCoords, 2).Count;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(FoundRelics(), Is.EqualTo(1));
            em.EventBus.RaiseLocalEvent(pileToSearch, new InteractHandEvent(scavenger, pileToSearch));
        });
        await pair.Server.WaitRunTicks(30);
        await pair.Server.WaitAssertion(() => Assert.That(FoundRelics(), Is.EqualTo(1)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeployedScannerDetectsDraggedAndHandPlacedRelicsAfterSittingIdle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var padTile = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        var side = padTile.Offset(new Vector2(1, 0));
        EntityUid pad = default, analyzer = default, user = default, relic = default;
        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            maps.SetTile(map.Grid.Owner, map.Grid.Comp, side, map.Tile.Tile);
            user = em.SpawnEntity("MobHuman", side);
            pad = em.SpawnEntity("BoSScribeFieldScanner", side);
            analyzer = em.SpawnEntity("BoSScribeAnalyzer", side);
            relic = em.SpawnEntity("BoSSuspiciousMachine", side);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickup(user, pad));
            Assert.That(hands.TryDrop(user, pad));
            em.System<SharedTransformSystem>().SetCoordinates(pad, padTile);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(pad, em.GetComponent<FoldableComponent>(pad)));
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, pad);
            Assert.That(em.GetComponent<TransformComponent>(pad).Anchored);
        });

        await pair.Server.WaitRunTicks(80);
        void Check(EntityUid? expected)
        {
            Assert.That(em.System<SharedUserInterfaceSystem>().TryGetUiState<AnalysisConsoleUpdateState>(
                analyzer, ArtifactAnalzyerUiKey.Key, out var state));
            Assert.That(state!.AnalyzerConnected);
            Assert.That(state.ContainmentTarget, Is.EqualTo(em.GetNetEntity(expected)));
            Assert.That(state.CanScan, Is.EqualTo(expected != null));
        }
        await pair.Server.WaitAssertion(() =>
        {
            Check(null);
            var pull = em.System<PullingSystem>();
            Assert.That(pull.TryStartPull(user, relic));
            em.System<SharedTransformSystem>().SetCoordinates(relic, padTile.Offset(new Vector2(0.44f, 0.40f)));
            Assert.That(pull.TryStopPull(relic, user: user));
        });
        await pair.Server.WaitRunTicks(12);
        await pair.Server.WaitAssertion(() =>
        {
            Check(relic);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(user, relic));
        });
        await pair.Server.WaitRunTicks(8);
        await pair.Server.WaitAssertion(() =>
        {
            Check(null);
            var place = new AfterInteractUsingEvent(user, relic, pad, padTile, true);
            em.EventBus.RaiseLocalEvent(pad, place);
            Assert.That(place.Handled);
        });
        await pair.Server.WaitRunTicks(12);
        await pair.Server.WaitAssertion(() => Check(relic));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExtractionRequiresLinkedDeployedScannerAndCreditsOnlyNewData()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid scanner = default, analyzer = default, archive = default, relic = default;
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var rack = coords.Offset(new Vector2(2, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, rack, map.Tile.Tile);
            archive = em.SpawnEntity("BoSScribeResearchServer", rack);
            analyzer = em.SpawnEntity("BoSScribeAnalyzer", rack);
            scanner = em.SpawnEntity("BoSScribeFieldScanner", coords);
            relic = em.SpawnEntity("BoSSuspiciousMachine", coords);
            Assert.That(em.GetComponent<ResearchClientComponent>(analyzer).Server, Is.EqualTo(archive));
            Assert.That(em.GetComponent<AnalysisConsoleComponent>(analyzer).AnalyzerEntity, Is.Null);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, scanner);
            Assert.That(em.GetComponent<AnalysisConsoleComponent>(analyzer).AnalyzerEntity, Is.EqualTo(scanner));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored, Is.False);
        });

        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            var server = em.GetComponent<ResearchServerComponent>(archive);
            void Extract() => em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Extract();
            Assert.That(server.Points, Is.Zero);
            var technician = em.SpawnEntity("MobHuman", map.GridCoords);
            var tool = em.SpawnEntity("Multitool", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(technician, tool));
            var surfaceClick = new AfterInteractUsingEvent(technician, tool, scanner, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(scanner, surfaceClick);
            Assert.That(hands.IsHolding(technician, tool), "linking must leave the multitool in hand");
            em.DeleteEntity(technician);
            var fold = em.GetComponent<FoldableComponent>(scanner);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(scanner, fold));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored);
        });
        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<ItemPlacerComponent>(scanner).PlacedEntities, Does.Contain(relic));
            var expected = em.System<ArtifactSystem>().GetResearchPointValue(relic);
            Assert.That(expected, Is.Positive);
            var server = em.GetComponent<ResearchServerComponent>(archive);
            em.System<SharedDeviceLinkSystem>().RemoveSinkFromSource(analyzer, scanner);
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Assert.That(server.Points, Is.Zero);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, scanner);
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Assert.That(server.Points, Is.EqualTo(expected));

            var root = em.GetComponent<ArtifactComponent>(relic).CurrentNodeId!.Value;
            em.EventBus.RaiseLocalEvent(analyzer, new SelectRelicNodeMessage(em.GetNetEntity(relic), root, root));
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner));
            Assert.That(em.System<FoldableSystem>().TryToggleFold(scanner, em.GetComponent<FoldableComponent>(scanner)));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored, Is.False);
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RelicTreeRequiresActivationAndFinishedScanForEachBranch()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid pad = default, console = default, relic = default;
        AnalysisConsoleUpdateState? scanned = null;
        await pair.Server.WaitAssertion(() =>
        {
            var spot = map.GridCoords;
            var rack = spot.Offset(new Vector2(2, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, rack, map.Tile.Tile);
            em.SpawnEntity("BoSScribeResearchServer", rack);
            console = em.SpawnEntity("BoSScribeAnalyzer", rack);
            pad = em.SpawnEntity("BoSScribeFieldScanner", spot);
            relic = em.CreateEntityUninitialized("BoSSuspiciousMachine", spot);
#pragma warning disable RA0002 // Keep test reactions harmless and the stimulus under test control.
            var artifact = em.GetComponent<ArtifactComponent>(relic);
            ArtifactNode Node(int id, int depth, params int[] edges) => new()
            {
                Id = id, Depth = depth, Edges = new HashSet<int>(edges),
                Trigger = "BoSRelicPrying", Effect = "BoSRelicArc",
            };
            artifact.NodeTree = [Node(101, 0, 202, 303), Node(202, 1, 101, 404),
                Node(303, 1, 101), Node(404, 2, 202)];
#pragma warning restore RA0002
            em.InitializeAndStartEntity(relic, map.MapId);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, console, pad);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(pad, em.GetComponent<FoldableComponent>(pad)));
        });

        AnalysisConsoleUpdateState State()
        {
            Assert.That(em.System<SharedUserInterfaceSystem>().TryGetUiState<AnalysisConsoleUpdateState>(
                console, ArtifactAnalzyerUiKey.Key, out var state));
            return state!;
        }
        void Select(EntityUid sample, int from, int to) => em.EventBus.RaiseLocalEvent(console,
            new SelectRelicNodeMessage(em.GetNetEntity(sample), from, to));

        void Extract() => em.EventBus.RaiseLocalEvent(console, new AnalysisConsoleExtractButtonPressedMessage());

        await pair.Server.WaitRunTicks(5);
        await pair.Server.WaitAssertion(() =>
        {
            var research = em.System<ArtifactSystem>();
            Assert.That(State().Nodes.Count(n => n.Available), Is.EqualTo(1));
            Assert.That(State().Nodes.All(n => n.Activation.Contains("crowbar") && n.Reaction.Contains("electricity")));
            Assert.That(research.ForceActivateArtifact(relic), Is.False, "the first node must be scanned first");

            Select(relic, 101, 202);
            Assert.That(State().Scanning, Is.False);
            Select(relic, 101, 101);
            Assert.That(State().Scanning);
            Assert.That(research.ForceActivateArtifact(relic), Is.False);
            em.System<ArtifactAnalyzerSystem>().CancelScan(relic);
            Assert.That(State().Nodes.Any(n => n.Scanned), Is.False);
        });

        await pair.Server.WaitRunTicks(2);
        await pair.Server.WaitAssertion(() =>
        {
            var art = em.GetComponent<ArtifactComponent>(relic);
            var research = em.System<ArtifactSystem>();
            void Scan(int from, int to)
            {
                Select(relic, from, to);
                Assert.That(State().Scanning);
                Assert.That(State().CurrentNode, Is.EqualTo(to));
                Assert.That(art.CurrentNodeId, Is.EqualTo(from), "the active reaction changes only after the scan");
                Assert.That(research.ForceActivateArtifact(relic), Is.False);
                em.System<ArtifactAnalyzerSystem>().FinishScan(pad);
                Assert.That(art.CurrentNodeId, Is.EqualTo(to));
                Assert.That(em.GetComponent<ArtifactAnalyzerComponent>(pad).LastAnalyzedNode!.Id, Is.EqualTo(to));
                Assert.That(State().Nodes.Single(n => n.Id == to).Scanned);
            }

            Extract(); // Only the root's discovery credit exists so far.
            Assert.That(State().PointAmount, Is.Zero);
            Assert.That(State().Nodes.Single(n => n.Id == 101).Extracted, Is.False);
            Scan(101, 101);
            Assert.That(State().Nodes.Count(n => n.Available), Is.EqualTo(1), "scanning alone cannot open a child");
            Assert.That(research.ForceActivateArtifact(relic));
            Assert.That(State().PointAmount, Is.Positive);
            Extract();
            scanned = State();
            Assert.That(scanned.PointAmount, Is.Zero);
            Assert.That(scanned.Nodes.Single(n => n.Id == 101).Extracted);
            Assert.That(scanned.Nodes.Single(n => n.Id == 101).Available, Is.False);
            Assert.That(scanned.Nodes.Where(n => n.Available && !n.Scanned).Select(n => n.Id),
                Is.EquivalentTo(new[] { 202, 303 }));
            Select(console, 101, 303);
            Select(relic, 202, 303);
            Select(relic, 101, 404);
            Assert.That(State().Scanning, Is.False, "wrong sample, stale source, and locked nodes must not start a scan");
            Scan(101, 303);
            Assert.That(research.ForceActivateArtifact(relic));
            Scan(303, 202); // Go directly from a dead end to its unfinished sibling.
            Scan(202, 303); // A missing stimulus on one branch must not trap the player there.
            Scan(303, 202);
            Assert.That(State().Nodes.Single(n => n.Id == 303).Triggered, "revisiting retains completed research");

            Select(relic, 202, 303);
            Assert.That(State().Scanning);
            Extract(); // Pays the completed leaf and discovery credit for its unfinished sibling.
            Assert.That(State().Scanning, Is.False, "banking the target mid-scan must stop its timer and later waves");
            Assert.That(art.CurrentNodeId, Is.EqualTo(202));
            Assert.That(State().Nodes.Single(n => n.Id == 303).Extracted);
            Assert.That(State().Nodes.Single(n => n.Id == 202).Extracted, Is.False);
        });

        await pair.Server.WaitRunTicks(2);
        await pair.Server.WaitAssertion(() =>
        {
            Select(relic, 202, 303);
            Select(relic, 202, 101);
            Assert.That(State().Scanning, Is.False, "stale requests for paid nodes must not start scans");
            var research = em.System<ArtifactSystem>();
            Assert.That(research.ForceActivateArtifact(relic));
            Extract();
            Assert.That(State().Nodes.Single(n => n.Id == 202).Extracted);
            Assert.That(State().Nodes.Single(n => n.Id == 404).Available);
            Select(relic, 202, 404);
            Assert.That(State().Scanning);
            em.System<ArtifactAnalyzerSystem>().FinishScan(pad);
            Assert.That(research.ForceActivateArtifact(relic));
            var earned = State().PointAmount;
            Assert.That(earned, Is.Positive);
            Extract();
            Assert.That(State().Nodes.All(n => n.Extracted && !n.Available));
            Assert.That(State().PointAmount, Is.Zero);
            Assert.That(research.GetResearchPointValue(relic, getMaxPrice: true), Is.Zero, "includes the full-tree bonus");
            Extract();
            Select(relic, 404, 101);
            Assert.That(State().Scanning, Is.False);
        });

        Content.Client.Xenoarchaeology.Ui.AnalysisConsoleMenu menu = null!;
        Button choice = null!, treeChoice = null!, extracted = null!;
        var requests = new List<SelectRelicNodeMessage>();
        await pair.Client.WaitAssertion(() =>
        {
            menu = new Content.Client.Xenoarchaeology.Ui.AnalysisConsoleMenu();
            menu.OnStudyNode += requests.Add;
            menu.SetButtonsDisabled(scanned!);
            menu.UpdateInformationDisplay(scanned!);
            var graph = menu.FindControl<Content.Client.Xenoarchaeology.Ui.RelicPathGraph>("PathGraph")!;
            Assert.That(graph.ChildCount, Is.EqualTo(scanned!.Nodes.Length));
            Assert.That(menu.SetSize.X, Is.GreaterThanOrEqualTo(1000));
            Assert.That(menu.SetSize.Y, Is.GreaterThanOrEqualTo(650));
            Assert.That(graph.Children.OfType<Button>().All(button => button.SetSize.Y >= 54 && button.StyleBoxOverride != null));
            Assert.That(menu.FindControl<BoxContainer>("RelicPane")!.Visible);
            Assert.That(menu.FindControl<PanelContainer>("ReportPane")!.Visible, Is.False);
            Assert.That(menu.FindControl<Button>("ScanButton")!.Visible, Is.False);
            var choices = menu.FindControl<GridContainer>("BranchChoices")!;
            Assert.That(choices.Visible && choices.ChildCount == 2);
            choice = choices.Children.OfType<Button>().First();
            treeChoice = graph.Children.OfType<Button>().Single(b => b.Text!.Contains("303"));
            Assert.That(choice.ToolTip, Does.Contain("crowbar"));
            extracted = graph.Children.OfType<Button>().Single(b => b.Text!.Contains("Extracted"));
            choice.Mode = treeChoice.Mode = extracted.Mode = BaseButton.ActionMode.Press;
        });

        foreach (var button in new[] { choice, treeChoice, extracted })
            await pair.Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                BoundKeyState.Down, default, default, default, default));

        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(requests.Select(r => r.To), Is.EqualTo(new[] { 202, 303 }));
            Assert.That(requests.All(r => r.From == 101 && r.Relic == scanned!.ContainmentTarget));
            menu.Dispose();
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LegacyExtractionKeepsEarnedPointsAndAccessToChildren(bool outstandingCredit)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var relic = em.SpawnEntity("BoSSuspiciousMachine", map.GridCoords);
            var art = em.GetComponent<ArtifactComponent>(relic);
            var research = em.System<ArtifactSystem>();
            var root = research.GetRootNode(art.NodeTree);
            var child = research.GetNodeFromId(root.Edges.First(), art);
            root.Triggered = true; // Old saves have a reaction and an aggregate balance, without a scan or ledger.
            research.AdjustConsumedPoints(relic, research.GetResearchPointValue(relic, art), art);
            child.Discovered = outstandingCredit;
            var balance = research.GetResearchPointValue(relic, art);
            research.RandomizeArtifact(relic, art);

            Assert.That(research.CanScanResearchNode(relic, art, root.Id), Is.False);
            Assert.That(research.CanScanResearchNode(relic, art, child.Id));
            Assert.That(art.ExtractedNodes?.Contains(root.Id) == true, Is.EqualTo(!outstandingCredit));
            Assert.That(research.ExtractResearchPoints(relic), Is.EqualTo(balance));
            Assert.That(art.ExtractedNodes, Does.Contain(root.Id));
            Assert.That(research.CanScanResearchNode(relic, art, child.Id));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ContainmentRequiresHalfOfThisRelicsLifetimePointsAndPermanentlyShutsItDown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid archive = default, scanner = default, analyzer = default, relic = default;
        AnalysisConsoleUpdateState? locked = null, ready = null, done = null;
        await pair.Server.WaitAssertion(() =>
        {
            var spot = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var rack = spot.Offset(new Vector2(2, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, rack, map.Tile.Tile);
            archive = em.SpawnEntity("BoSScribeResearchServer", rack);
            analyzer = em.SpawnEntity("BoSScribeAnalyzer", rack);
            scanner = em.SpawnEntity("BoSScribeFieldScanner", spot);
            relic = em.SpawnEntity("BoSSuspiciousMachine", spot);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, scanner);
            em.System<ResearchSystem>().ModifyServerPoints(archive, 200000);
        });
        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<FoldableSystem>().TryToggleFold(scanner, em.GetComponent<FoldableComponent>(scanner)));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored);
        });
        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            var research = em.System<ArtifactSystem>();
            Assert.That(em.GetComponent<ItemPlacerComponent>(scanner).PlacedEntities, Does.Contain(relic));
            Assert.That(em.GetComponent<AnalysisConsoleComponent>(analyzer).AnalyzerEntity, Is.EqualTo(scanner));
            var art = em.GetComponent<ArtifactComponent>(relic);
            var ui = em.System<SharedUserInterfaceSystem>();
            AnalysisConsoleUpdateState State()
            {
                Assert.That(ui.TryGetUiState<AnalysisConsoleUpdateState>(analyzer, ArtifactAnalzyerUiKey.Key, out var state));
                return state!;
            }
            void Extract() => em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            void Contain(EntityUid target) => em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleContainMessage(em.GetNetEntity(target)));

            var total = research.GetResearchPointValue(relic, art, getMaxPrice: true);
            var half = (total + 1) / 2;
            Extract();
            locked = State();
            Assert.That(locked.ContainmentThreshold, Is.EqualTo(half));
            Assert.That(State().CanContain, Is.False);
            // A rich archive and points discovered but not yet extracted cannot unlock containment.
            foreach (var node in art.NodeTree)
                node.Discovered = node.Triggered = true;
            art.NodeTree.Last().Triggered = false;
            research.AdjustConsumedPoints(relic, half - 1 - art.ConsumedPoints, art);
            Contain(relic);
            Assert.That(art.Contained, Is.False);
            research.AdjustConsumedPoints(relic, 1, art);
            var other = em.SpawnEntity("BoSWarpedRelay", map.GridCoords.Offset(new Vector2(2, 0)));
            Contain(other);
            Assert.That(art.Contained, Is.False);
            Assert.That(research.GetResearchPointValue(relic) > 0);
            var root = art.CurrentNodeId!.Value;
            em.EventBus.RaiseLocalEvent(analyzer, new SelectRelicNodeMessage(em.GetNetEntity(relic), root, root));
            Assert.That(State().Scanning);
            ready = State();
            Assert.That(ready.CanContain);
            var balance = em.GetComponent<ResearchServerComponent>(archive).Points;
            Contain(relic);
            Assert.That(art.Contained);
            done = State();
            Assert.That(done.Contained);
            Assert.That(State().CanContain || State().CanScan, Is.False);
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);
            var nodeId = art.CurrentNodeId;
            research.SetIsSuppressed(relic, false);
            Assert.That(research.TryActivateArtifact(relic), Is.False);
            research.ForceActivateArtifact(relic);
            Assert.That(art.CurrentNodeId, Is.EqualTo(nodeId));
            Extract();
            Contain(relic);
            em.EventBus.RaiseLocalEvent(analyzer, new SelectRelicNodeMessage(em.GetNetEntity(relic), root, root));
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);
            Assert.That(research.GetResearchPointValue(relic), Is.Zero);
            Assert.That(em.GetComponent<ResearchServerComponent>(archive).Points, Is.EqualTo(balance));
            Assert.That(art.ConsumedPoints, Is.EqualTo(half));
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var damage = em.GetComponent<DamageableComponent>(user);
            var before = damage.TotalDamage;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, relic));
            Assert.That(damage.TotalDamage, Is.EqualTo(before));
        });
        await pair.Client.WaitAssertion(() =>
        {
            using var menu = new Content.Client.Xenoarchaeology.Ui.AnalysisConsoleMenu();
            var contain = menu.FindControl<Button>("ContainButton")!;
            var extract = menu.FindControl<Button>("ExtractButton")!;
            menu.SetButtonsDisabled(locked!);
            Assert.That(contain.Visible && contain.Disabled);
            menu.SetButtonsDisabled(ready!);
            Assert.That(contain.Disabled, Is.False);
            Assert.That(contain.ToolTip, Does.Contain("permanently").IgnoreCase);
            menu.Measure(new Vector2(620, 280));
            menu.Arrange(Robust.Shared.Maths.UIBox2.FromDimensions(Vector2.Zero, new Vector2(620, 280)));
            Assert.That(contain.GlobalRect.Top, Is.GreaterThanOrEqualTo(extract.GlobalRect.Bottom));
            menu.SetButtonsDisabled(done!);
            Assert.That(contain.Disabled);
            Assert.That(contain.Text, Is.EqualTo("Contained"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ArchiveUnlocksBrotherhoodDesignsAndInsulationDoesNotPreventPickupDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid station = default, archive = default, analyzer = default, terminal = default;
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords;
            station = em.SpawnEntity("ResearchAndDevelopmentServer", coords);
            archive = em.SpawnEntity("BoSScribeResearchServer", coords);
            analyzer = em.SpawnEntity("BoSScribeAnalyzer", coords);
            terminal = em.SpawnEntity("BoSScribeResearchTerminal", coords);
        });
        await pair.Server.WaitRunTicks(10);
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords;
            var user = em.SpawnEntity("MobHuman", coords);
            var research = em.System<ResearchSystem>();
            research.RegisterClient(analyzer, station);
            Assert.That(em.GetComponent<ResearchClientComponent>(analyzer).Server, Is.EqualTo(archive));
            Assert.That(research.UnlockTechnology(analyzer, "BoSSalvageFieldIssue", user), Is.False);
            Assert.That(em.GetComponent<Content.Server.Power.Components.ApcPowerReceiverComponent>(terminal).Powered);
            Assert.That(em.GetComponent<ResearchClientComponent>(terminal).Server, Is.EqualTo(archive));
            research.ModifyServerPoints(archive, 1000);
            void Buy(EntityUid machine) => em.EventBus.RaiseLocalEvent(machine,
                new ConsoleUnlockTechnologyMessage("BoSSalvageFieldIssue") { Actor = user, UiKey = ResearchConsoleUiKey.Key });
            Buy(terminal);
            Assert.That(em.GetComponent<ResearchServerComponent>(archive).Points, Is.EqualTo(1000));
            var id = em.SpawnEntity("N14IDBrotherhoodOfSteelHolotagScribe", coords);
            Assert.That(em.System<InventorySystem>().TryEquip(user, id, "id", silent: true, force: true));
            Assert.That(em.System<Content.Shared.Access.Systems.AccessReaderSystem>().IsAllowed(user, terminal));
            Buy(terminal);
            Assert.That(em.GetComponent<ResearchServerComponent>(archive).Points, Is.Zero);
            Buy(analyzer);
            Assert.That(em.GetComponent<ResearchServerComponent>(archive).Points, Is.Zero);
            Assert.That(em.GetComponent<TechnologyDatabaseComponent>(archive).UnlockedRecipes,
                Does.Contain("BoSDesignMisfitsBoSSquireArmor"));
            Assert.That(em.GetComponent<TechnologyDatabaseComponent>(station).UnlockedRecipes,
                Does.Not.Contain("BoSDesignMisfitsBoSSquireArmor"));

            var relic = em.SpawnEntity("BoSWarpedRelay", coords);
            var effects = new[] { "BoSRelicArc", "BoSRelicBlast", "BoSRelicSmoke", "EffectEmp", "BoSRelicRadiation",
                "BoSRelicCoolantLeak", "BoSRelicPressureRelief", "BoSRelicMagneticSurge", "BoSRelicDistressBeacon" };
            Assert.That(em.GetComponent<ArtifactComponent>(relic).NodeTree.Select(n => n.Effect.ToString()).Distinct(), Is.SubsetOf(effects));
            var gloves = em.SpawnEntity("ClothingHandsGlovesColorYellow", coords);
            Assert.That(em.System<InventorySystem>().TryEquip(user, gloves, "gloves", silent: true, force: true));
            var damage = em.GetComponent<DamageableComponent>(user);
            var before = damage.TotalDamage;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, relic));
            Assert.That(damage.TotalDamage > before);

            var carrier = em.SpawnEntity("BoSScribeRelicCase", coords);
            var bag = em.SpawnEntity("ClothingBackpack", coords);
            var storage = em.System<SharedStorageSystem>();
            Assert.That(storage.Insert(bag, relic, out _), Is.False);
            Assert.That(storage.Insert(carrier, relic, out _), Is.False);
            Assert.That(em.System<LockSystem>().TryUnlock(carrier, user));
            Assert.That(storage.Insert(carrier, relic, out _));
            Assert.That(storage.Insert(bag, carrier, out _), Is.False);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, carrier));
            Assert.That(em.System<LockSystem>().TryLock(carrier, user));
        });
        await pair.CleanReturnAsync();
    }
    [TestCase(12, 10, 20)]
    [TestCase(4, 4, 8)]
    public async Task ScanPulsesDrawNarrowMutantsAndOnlyFinalWaveCanHaveABoss(int floorRadius, int minDistance, int maxDistance)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var attackers = new HashSet<EntityUid>();
        EntityUid ordinaryMob = default;
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -floorRadius; x <= floorRadius; x++)
            for (var y = -floorRadius; y <= floorRadius; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp,
                    map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);

            var scanner = em.SpawnEntity("BoSScribeFieldScanner", map.GridCoords);
            var relic = em.SpawnEntity("BoSSuspiciousMachine", map.GridCoords);
            var maps = em.System<SharedMapSystem>();
            var transforms = em.System<SharedTransformSystem>();
            var origin = maps.CoordinatesToTile(map.Grid.Owner, map.Grid.Comp, transforms.GetMapCoordinates(scanner));
            var config = em.GetComponent<ScribeScanEncounterComponent>(scanner);
            config.MutantChance = config.BossChance = 1f;
            var active = em.EnsureComponent<ActiveArtifactAnalyzerComponent>(scanner);
            var timing = pair.Server.Timing;
            active.StartTime = timing.CurTime;
            active.Artifact = relic;
            void Advance(int seconds)
            {
                active.StartTime = timing.CurTime - TimeSpan.FromSeconds(seconds);
                em.System<ArtifactAnalyzerSystem>().Update(0f);
            }
            (int Total, int Bosses) Count()
            {
                var total = 0;
                var bosses = 0;
                var mobs = em.AllEntityQueryEnumerator<HTNComponent>();
                while (mobs.MoveNext(out var uid, out var brain))
                {
                    if (!brain.Blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.FollowTarget, out var target, em)
                        || target.EntityId != relic)
                        continue;

                    var offset = maps.CoordinatesToTile(map.Grid.Owner, map.Grid.Comp, transforms.GetMapCoordinates(uid)) - origin;
                    Assert.That(Math.Abs(offset.X) + Math.Abs(offset.Y), Is.InRange(minDistance, maxDistance));
                    Assert.That(em.GetComponent<TimedDespawnComponent>(uid).Lifetime, Is.EqualTo(300f));
                    attackers.Add(uid);
                    var id = em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                    Assert.That(id, Does.StartWith("ReclamationExpedition"));
                    if (id == "ReclamationExpeditionBehemoth")
                        bosses++;
                    total++;
                }
                return (total, bosses);
            }

            Advance(29);
            Assert.That(Count().Total, Is.Zero);
            Advance(30);
            var first = Count();
            Assert.That(first.Total, Is.InRange(4, 8));
            Assert.That(first.Bosses, Is.Zero);
            Advance(59);
            Assert.That(Count(), Is.EqualTo(first));
            Advance(60);
            var second = Count();
            Assert.That(second.Total - first.Total, Is.InRange(4, 8));
            Assert.That(second.Bosses, Is.EqualTo(1));
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);

            ordinaryMob = em.SpawnEntity("ReclamationExpeditionBehemoth", map.GridCoords);
            Assert.That(em.HasComponent<TimedDespawnComponent>(ordinaryMob), Is.False);
            foreach (var uid in attackers)
                em.GetComponent<TimedDespawnComponent>(uid).Lifetime = 0.01f;
        });

        await pair.Server.WaitRunTicks(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(attackers.All(uid => !em.EntityExists(uid)), Is.True);
            Assert.That(em.EntityExists(ordinaryMob), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScribeResearchReachesFinalGlovesAndRelicRadiationTravelsWithItsCase()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var proto = pair.Server.ResolveDependency<IPrototypeManager>();
        var rng = pair.Server.ResolveDependency<IRobustRandom>();
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var wearer = Spawn("MobHuman");
            var terminal = Spawn("BoSScribeResearchTerminal");
            var archive = Spawn("BoSScribeResearchServer");
            var research = em.System<ResearchSystem>();
            research.RegisterClient(terminal, archive);
            var projects = proto.EnumeratePrototypes<TechnologyPrototype>()
                .Where(t => t.Discipline == "BoSSalvage").OrderBy(t => t.Tier).ThenBy(t => t.Cost).ToArray();
            research.ModifyServerPoints(archive, projects.Sum(t => t.Cost));
            Assert.That(research.UnlockTechnology(terminal, "BoSSalvageGrounding", wearer), Is.False);
            var roots = research.GetAvailableTechnologies(terminal).Select(t => t.ID).ToArray();
            Assert.That(roots, Is.EquivalentTo(new[] { "BoSSalvageFieldIssue", "BoSSalvageUniforms", "BoSSalvageFieldScience", "BoSDefenseFortifications", "BoSPowerLighting" }));
            Assert.That(research.UnlockTechnology(terminal, "BoSSalvageFieldScience", wearer));
            Assert.That(research.UnlockTechnology(terminal, "BoSSalvageSignals", wearer));
            Assert.That(research.UnlockTechnology(terminal, "BoSSalvageFrame", wearer), Is.False);
            foreach (var project in projects)
            {
                if (!research.IsTechnologyUnlocked(archive, project))
                    Assert.That(research.UnlockTechnology(terminal, project.ID, wearer), Is.True, project.ID);
            }

            var db = em.GetComponent<TechnologyDatabaseComponent>(archive);
            Assert.That(projects.Select(t => t.Tier).Distinct().Count(), Is.EqualTo(8));
            Assert.That(db.UnlockedRecipes, Does.Contain("BoSDesignBoSScribeGroundingGloves"));
            var gloves = Spawn("BoSScribeGroundingGloves");
            Assert.That(em.System<InventorySystem>().TryEquip(wearer, gloves, "gloves", force: true));
            var relic = Spawn("BoSSuspiciousMachine");
            var hand = em.System<SharedHandsSystem>().GetActiveHand(wearer)!;
            var damage = em.GetComponent<DamageableComponent>(wearer);
            void Handle(bool burns)
            {
                for (var seed = 0; ; seed++)
                {
                    rng.SetSeed(seed);
                    if (rng.Prob(0.5f) != burns) continue;
                    rng.SetSeed(seed);
                    break;
                }
                em.EventBus.RaiseLocalEvent(relic, new GotEquippedHandEvent(wearer, relic, hand));
            }
            var before = damage.TotalDamage;
            Handle(false);
            Assert.That(damage.TotalDamage, Is.EqualTo(before));
            Handle(true);
            Assert.That(damage.TotalDamage, Is.EqualTo(before));

            var arcs = em.System<Content.Server.Electrocution.ElectrocutionSystem>();
            Assert.That(arcs.TryDoElectrocution(wearer, relic, 8, TimeSpan.FromSeconds(1),
                refresh: false, ignoreInsulation: true), Is.False);
            Assert.That(damage.TotalDamage, Is.EqualTo(before));

            var mixed = new DamageSpecifier { DamageDict = { ["Shock"] = 5, ["Heat"] = 4 } };
            em.System<DamageableSystem>().TryChangeDamage(wearer, mixed, ignoreResistances: true,
                doPartDamage: false, damageSource: relic);
            Assert.That(damage.Damage.DamageDict.GetValueOrDefault("Shock").Float(), Is.Zero);
            Assert.That(damage.Damage.DamageDict.GetValueOrDefault("Heat").Float(), Is.Positive);

            em.EnsureComponent<Content.Shared._Misfits.C27.MisfitsC27Component>(wearer);
            var pulses = em.System<Content.Server.Emp.EmpSystem>();
            var position = em.System<SharedTransformSystem>().GetMapCoordinates(wearer);
            pulses.EmpPulse(position, 2, 10000, 1, relic);
            Assert.That(damage.Damage.DamageDict.GetValueOrDefault("Shock").Float(), Is.Zero);
            pulses.TryEmpEffects(wearer, 10000, 1);
            Assert.That(damage.Damage.DamageDict.GetValueOrDefault("Shock").Float(), Is.Positive);

            Assert.That(em.System<InventorySystem>().TryUnequip(wearer, "gloves", force: true));
            before = damage.TotalDamage;
            Handle(true);
            Assert.That(damage.TotalDamage > before);
            var shockBefore = damage.Damage.DamageDict.GetValueOrDefault("Shock");
            Handle(false);
            Assert.That((damage.Damage.DamageDict.GetValueOrDefault("Shock") - shockBefore).Float(), Is.EqualTo(50f));

            em.EnsureComponent<ScribeRadioactiveArtifactComponent>(relic);
            void Activate() => em.EventBus.RaiseLocalEvent(relic,
                new Content.Server.Xenoarchaeology.XenoArtifacts.Events.ArtifactActivatedEvent { Activator = wearer });
            Activate();
            var source = em.GetComponent<ScribeRelicComponent>(relic).RadiationEmitter!.Value;
            var containers = em.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainingContainer(source, out var slot));
            Assert.That(slot!.Owner, Is.EqualTo(relic));
            var timer = em.GetComponent<TimedDespawnComponent>(source);
            timer.Lifetime = 1;
            Activate();
            Assert.That(em.GetComponent<ScribeRelicComponent>(relic).RadiationEmitter, Is.EqualTo(source));
            Assert.That(timer.Lifetime, Is.EqualTo(20f));
            var carrier = Spawn("BoSScribeRelicCase");
            var id = Spawn("N14IDBrotherhoodOfSteelHolotagScribe");
            Assert.That(em.System<InventorySystem>().TryEquip(wearer, id, "id", force: true));
            Assert.That(em.System<LockSystem>().TryUnlock(carrier, wearer));
            Assert.That(em.System<SharedStorageSystem>().Insert(carrier, relic, out _));
            Assert.That(em.System<ArtifactSystem>().TryActivateArtifact(relic, wearer), Is.False);
            var shields = new List<Content.Server.Radiation.Components.RadiationBlockingContainerComponent>();
            Assert.That(containers.TryFindComponentsOnEntityContainerOrParent(source,
                em.GetEntityQuery<Content.Server.Radiation.Components.RadiationBlockingContainerComponent>(), shields));
            Assert.That(shields.Single().RadResistance, Is.GreaterThanOrEqualTo(
                em.GetComponent<Content.Shared.Radiation.Components.RadiationSourceComponent>(source).Intensity));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScribeTerminalDisplaysSelectablePathsAndMaglocksStayOnTheSoles()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var client = pair.Client.ResolveDependency<IEntityManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid user = default, terminal = default, archive = default;
        NetEntity wearer = default, frame = default;

        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            user = Spawn("MobHuman");
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            var inv = em.System<InventorySystem>();
            Assert.That(inv.TryEquip(user, Spawn("N14IDBrotherhoodOfSteelHolotagScribe"), "id", force: true));
            var suit = Spawn("N14ClothingOuterPowerArmorT45");
            var lockKit = Spawn("BoSScribeModMagLock");
            Assert.That(em.System<SharedHandsSystem>().TryPickup(user, lockKit));
            em.EventBus.RaiseLocalEvent(suit, new InteractUsingEvent(user, lockKit, suit, map.GridCoords));
            Assert.That(em.System<PowerArmorModSystem>().Fitted(suit), Does.Contain(lockKit));
            Assert.That(inv.TryEquip(user, suit, "outerClothing", force: true));
            wearer = em.GetNetEntity(user);
            frame = em.GetNetEntity(suit);
            archive = Spawn("BoSScribeResearchServer");
            terminal = Spawn("BoSScribeResearchTerminal");
            em.System<ResearchSystem>().RegisterClient(terminal, archive);
            em.System<SharedUserInterfaceSystem>().OpenUi(terminal, ResearchConsoleUiKey.Key, user);
            em.System<ResearchSystem>().ModifyServerPoints(archive, 5000);
        });
        await pair.RunTicksSync(25);

        static IEnumerable<Control> Tree(Control node)
        {
            yield return node;
            foreach (var child in node.Children)
            foreach (var descendant in Tree(child))
                yield return descendant;
        }

        void CheckWindow(int ready, int researched)
        {
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            var window = Tree(ui.WindowRoot).OfType<ScribeResearchWindow>().Single();
            var purchase = Tree(window).OfType<Button>().Single(b => b.Text?.StartsWith("Research \u00b7") == true);
            foreach (var size in new[] { window.MinSize, new Vector2(820, 570) })
            {
                window.SetSize = size;
                window.Measure(size);
                window.Arrange(Robust.Shared.Maths.UIBox2.FromDimensions(Vector2.Zero, size));
                Assert.That(window.Size, Is.EqualTo(size));
                Assert.That(purchase.GlobalRect.Left, Is.GreaterThanOrEqualTo(window.GlobalRect.Left));
                Assert.That(purchase.GlobalRect.Right, Is.LessThanOrEqualTo(window.GlobalRect.Right));
                Assert.That(purchase.GlobalRect.Bottom, Is.LessThanOrEqualTo(window.GlobalRect.Bottom));
                Assert.That(Tree(window).OfType<ScrollContainer>().Max(s => s.Height), Is.GreaterThan(60));
            }
            var labels = Tree(window).OfType<Label>().Select(l => l.Text).ToArray();
            Assert.That(labels.Count(l => l == "Available"), Is.EqualTo(ready));
            Assert.That(labels.Count(l => l == "Researched"), Is.EqualTo(researched));
            var projects = pair.Client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<TechnologyPrototype>()
                .Count(t => t.Discipline == "BoSSalvage" && !t.Hidden);
            Assert.That(labels.Count(l => l == "Locked"), Is.EqualTo(projects - ready - researched));
        }

        await pair.Client.WaitAssertion(() =>
        {
            CheckWindow(3, 0);
            var visuals = new GetEquipmentVisualsEvent(client.GetEntity(wearer), "outerClothing");
            client.EventBus.RaiseLocalEvent(client.GetEntity(frame), visuals);
            var soles = visuals.Layers.Single(l => l.Item1 == "pa-mod-MagLock").Item2;
            Assert.That(soles.State, Is.EqualTo("maglock-worn"));
            Assert.That(soles.Scale, Is.EqualTo(new Vector2(1, -1)));
            Assert.That(soles.Offset, Is.EqualTo(new Vector2(0, -0.75f)));
            Assert.That(soles.Color, Is.EqualTo(Robust.Shared.Maths.Color.FromHex("#999999")));
        });
        await pair.Server.WaitAssertion(() => em.EventBus.RaiseLocalEvent(terminal,
            new ConsoleUnlockTechnologyMessage("BoSSalvageFieldScience") { Actor = user, UiKey = ResearchConsoleUiKey.Key }));
        await pair.RunTicksSync(20);
        await pair.Client.WaitAssertion(() => CheckWindow(3, 1));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ResearchedThermalModuleRequiresAccessAndPulsesTheWearersClient()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var client = pair.Client.ResolveDependency<IEntityManager>();
        var overlays = pair.Client.ResolveDependency<IOverlayManager>();
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        NetEntity netMod = default, netWearer = default;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var user = Spawn("MobHuman");
            var suit = Spawn("N14ClothingOuterPowerArmorT45");
            var kit = Spawn("BoSScribeModThermal");
            var pa = em.System<PowerArmorModSystem>();
            var hands = em.System<SharedHandsSystem>();
            var inv = em.System<InventorySystem>();
            void Fit(EntityUid module) => em.EventBus.RaiseLocalEvent(suit, new InteractUsingEvent(user, module, suit, map.GridCoords));
            Assert.That(hands.TryPickup(user, kit));
            Fit(kit);
            Assert.That(pa.Fitted(suit), Is.Empty);
            Assert.That(inv.TryEquip(user, Spawn("N14IDBrotherhoodOfSteelHolotagScribe"), "id", force: true));
            Fit(kit);
            Assert.That(pa.Fitted(suit), Does.Contain(kit));
            var original = Spawn("AtomCatsModNightVision");
            Assert.That(hands.TryPickup(user, original));
            Fit(original);
            Assert.That(pa.Fitted(suit), Does.Contain(kit));
            Assert.That(inv.TryEquip(user, suit, "outerClothing", force: true));
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            netWearer = em.GetNetEntity(user);
            netMod = em.GetNetEntity(kit);
        });
        await pair.RunTicksSync(20);
        await pair.Client.WaitAssertion(() =>
        {
            var user = client.GetEntity(netWearer);
            var kit = client.GetEntity(netMod);
            Assert.That(client.GetComponent<PowerArmorModWearerComponent>(user).ThermalModule, Is.EqualTo(kit));
            var pulse = client.GetComponent<ThermalVisionComponent>(kit);
            Assert.That(pulse.PulseTime, Is.EqualTo(2f));
            client.EventBus.RaiseLocalEvent(kit, new ToggleThermalVisionEvent { Performer = user });
            Assert.That(overlays.HasOverlay<Content.Client.Overlays.Switchable.ThermalVisionOverlay>());
            client.System<SharedThermalVisionSystem>().FrameUpdate(2.1f);
            Assert.That(overlays.HasOverlay<Content.Client.Overlays.Switchable.ThermalVisionOverlay>(), Is.False);
        });
        await pair.CleanReturnAsync();
    }

}
