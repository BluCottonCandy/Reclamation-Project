using System.Linq;
using System.Numerics;
using Content.Server._ReclamationProject.Minutemen;
using Content.Server._ReclamationProject.Medical;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._Misfits.NPC;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.DeviceLinking;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Stacks;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class MinutemenServicesTest
{
    [Test]
    public async Task GardenHarvestsFourPlotsInHalfTheTime()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        await pair.Server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var farm = Spawn("MilitiaLargeFarm");
            var standard = Spawn("MilitiaFarm");
            var tower = Spawn("MilitiaBeacon");
            var picker = Spawn("MobHuman");
            var links = em.System<SharedDeviceLinkSystem>();
            links.LinkDefaults(null, tower, farm);
            links.LinkDefaults(null, tower, standard);
            var garden = em.GetComponent<SettlementProjectComponent>(farm);
            for (var tick = 1; tick <= 36; tick++)
            {
                em.System<SettlementSystem>().Update(5);
                Assert.That(em.GetComponent<SettlementProjectComponent>(standard).Ripe, Is.EqualTo(tick == 36));
                Assert.That(garden.Ripe, Is.EqualTo(tick % 18 == 0));
                if (!garden.Ripe)
                    continue;
                int Crops() => em.EntityQuery<MetaDataComponent>().Count(meta =>
                    garden.Crops.Any(id => id.Id == meta.EntityPrototype?.ID));
                var before = Crops();
                em.EventBus.RaiseLocalEvent(farm, new InteractHandEvent(picker, farm));
                Assert.That(Crops() - before, Is.InRange(12, 24));
                Assert.That(garden.Ripe, Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HospitalRequiresWindAndChargesOnlyForTreatment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        EntityUid hospital = default, patient = default;
        await pair.Server.WaitAssertion(() =>
        {
            hospital = em.SpawnEntity("MilitiaHospital", map.GridCoords);
            patient = em.SpawnTraumaPatient(map.GridCoords);
            Assert.That(em.System<SettlementSystem>().TreatPatient(hospital, patient), Is.EqualTo("mm-hospital-no-power"));
            var windTile = map.GridCoords.Offset(new Vector2(2, 0));
            var grids = em.System<SharedMapSystem>();
            grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(Vector2.UnitX), map.Tile.Tile);
            grids.SetTile(map.Grid.Owner, map.Grid.Comp, windTile, map.Tile.Tile);
            em.SpawnEntity("MilitiaWind", windTile);
        });
        await pair.RunSeconds(12);
        await pair.Server.WaitAssertion(() =>
        {
            var system = em.System<SettlementSystem>();
            Assert.That(em.GetComponent<Content.Server.Power.Components.ExtensionCableReceiverComponent>(hospital).Provider, Is.Not.Null, "windmill link");
            Assert.That(em.GetComponent<Content.Server.Power.Components.ApcPowerReceiverComponent>(hospital).Powered, Is.True, "wind power");
            Assert.That(system.TreatPatient(hospital, patient), Is.EqualTo("mm-hospital-no-injury"));
            var damage = em.System<DamageableSystem>();
            var body = em.GetComponent<DamageableComponent>(patient);
            var medical = em.GetComponent<TraumaBodyComponent>(patient);
            medical.SuppressInjuryRolls = true;
            damage.TryChangeDamage(patient, new DamageSpecifier { DamageDict = { ["Heat"] = 30, ["Poison"] = 35 } },
                true, doPartDamage: false);
            var anatomy = em.System<SharedBodySystem>();
            var kidney = anatomy.GetBodyOrgans(patient).Select(x => x.Id).First(id =>
                em.TryGetComponent<TraumaOrganComponent>(id, out var organ) && organ.Kind == TraumaKind.Kidneys);
            em.System<TraumaSystem>().SetOrganDamage(kidney, 45);
            var limb = anatomy.GetBodyChildren(patient).First(x => x.Component.PartType == BodyPartType.Arm).Id;
            damage.TryChangeDamage(limb, new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } }, true);
            Assert.That(system.TreatPatient(hospital, patient), Is.EqualTo("mm-hospital-no-caps"));
            var caps = em.SpawnEntity("N14CurrencyCap100", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(patient, caps));
            var initial = body.TotalDamage;
            Assert.That(system.TreatPatient(hospital, patient), Is.EqualTo("mm-hospital-treated"));
            Assert.That((initial - body.TotalDamage).Float(), Is.EqualTo(50));
            Assert.That(em.GetComponent<TraumaOrganComponent>(kidney).Damage, Is.EqualTo(20));
            Assert.That(em.GetComponent<DamageableComponent>(limb).TotalDamage.Float(), Is.Zero);
            Assert.That(em.GetComponent<StackComponent>(caps).Count, Is.EqualTo(70));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SoldierFiresAtFeralAndLeavesCivilianUnharmed()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid feral = default, civilian = default;
        await pair.Server.WaitAssertion(() =>
        {
            var grids = em.System<SharedMapSystem>();
            for (var x = -4; x <= 7; x++)
            for (var y = -3; y <= 3; y++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            var leader = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(leader, "Minutemen");
            pair.Server.PlayerMan.SetAttachedEntity(session, leader);
            em.System<MilitiaResponderSystem>().AnswerFlare(leader);
            civilian = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(-3, 2)));
            feral = em.SpawnEntity("N14MobGhoulFeral", map.GridCoords.Offset(new Vector2(6, 0)));
        });
        await pair.RunSeconds(8);
        await pair.Server.WaitAssertion(() =>
        {
            var snapshots = em.EntityQuery<MilitiaResponderComponent>().Select(soldier =>
            {
                var id = soldier.Owner;
                var htn = em.GetComponent<Content.Server.NPC.HTN.HTNComponent>(id);
                var armed = em.System<SharedGunSystem>().TryGetGun(id, out var gun, out _);
                em.TryGetComponent<NPCRangedCombatComponent>(id, out var combat);
                return $"root={htn.RootTask.Task.Id} operator={htn.Plan?.CurrentOperator?.GetType().Name} awake={em.System<NPCSystem>().IsAwake(id)} armed={armed} gun={gun} target={combat?.Target} status={combat?.Status} hostile={em.System<NpcFactionSystem>().IsEntityHostile(id, feral)}";
            }).ToArray();
            Assert.That(em.GetComponent<DamageableComponent>(feral).Damage.DamageDict["Heat"].Float(), Is.Positive, string.Join(" | ", snapshots));
            Assert.That(em.GetComponent<DamageableComponent>(civilian).Damage.DamageDict["Heat"].Float(), Is.Zero);
            foreach (var soldier in em.EntityQuery<MilitiaResponderComponent>())
            {
                Assert.That(em.HasComponent<Content.Shared.Nutrition.Components.HungerComponent>(soldier.Owner), Is.False);
                Assert.That(em.HasComponent<Content.Shared.Nutrition.Components.ThirstComponent>(soldier.Owner), Is.False);
            }
            pair.Server.PlayerMan.SetAttachedEntity(session, null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FlareSoldierRecoversAndRetreatsWhileFighting()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid soldier = default, feral = default;
        await pair.Server.WaitAssertion(() =>
        {
            var gravity = em.EnsureComponent<GravityComponent>(map.Grid.Owner);
            gravity.Inherent = true;
            gravity.EnabledVV = true;
            var grids = em.System<SharedMapSystem>();
            for (var x = -5; x <= 5; x++)
            for (var y = -4; y <= 4; y++)
                grids.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            var leader = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction(leader, "Minutemen");
            pair.Server.PlayerMan.SetAttachedEntity(session, leader);
            em.System<MilitiaResponderSystem>().AnswerFlare(leader);
            var patrol = em.EntityQuery<MilitiaResponderComponent>().Select(s => s.Owner).ToArray();
            soldier = patrol[0];
            em.DeleteEntity(patrol[1]);
            Assert.That(em.System<SharedStunSystem>().TryKnockdown(soldier, TimeSpan.FromSeconds(3), true), Is.True);
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
            Assert.That(em.GetComponent<StandingStateComponent>(soldier).CurrentState, Is.EqualTo(StandingState.Lying)));
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            // A shove can also leave just the prone posture, without a timed stun to stand the NPC up.
            Assert.That(em.System<SharedLayingDownSystem>().TryLieDown(soldier), Is.True);
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<StandingStateComponent>(soldier).CurrentState, Is.EqualTo(StandingState.Standing));
            var here = em.GetComponent<TransformComponent>(soldier).Coordinates;
            feral = em.SpawnEntity("N14MobGhoulFeral", here.Offset(new Vector2(1.75f, 0)));
            em.System<SharedTransformSystem>().AnchorEntity(feral);
        });
        var backedAway = false;
        var samples = new System.Collections.Generic.List<string>();
        for (var i = 0; i < 12 && !backedAway; i++)
        {
            await pair.RunSeconds(0.5f);
            await pair.Server.WaitAssertion(() =>
            {
                var transform = em.System<SharedTransformSystem>();
                var distance = Vector2.Distance(transform.GetWorldPosition(soldier), transform.GetWorldPosition(feral));
                em.TryGetComponent<NPCRangedCombatComponent>(soldier, out var combat);
                em.TryGetComponent<NPCSteeringComponent>(soldier, out var steering);
                var juke = em.HasComponent<NPCJukeComponent>(soldier);
                var input = em.GetComponent<InputMoverComponent>(soldier);
                var htn = em.GetComponent<HTNComponent>(soldier);
                var tasks = htn.Plan?.Tasks.Select(t => t.Operator.GetType().Name) ?? Enumerable.Empty<string>();
                samples.Add($"{htn.RootTask.Task.Id}/{string.Join(",", tasks)}: {distance:F1} tiles, target={combat?.Target}, steering={steering?.Status}, juke={juke}, move={input.CurTickSprintMovement}");
                backedAway = combat?.Target == feral && juke && distance > 2.5f;
            });
        }
        Assert.That(backedAway, Is.True, $"Expected a retreat from {feral}. {string.Join(" | ", samples)}");
        await pair.Server.WaitAssertion(() => pair.Server.PlayerMan.SetAttachedEntity(session, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PlayerFlareRecruitsOnlyMissingSoldiersAndSupportsBothOrders()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        EntityUid user = default;
        EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);

        async Task FireFlare(int expectedSoldiers)
        {
            EntityUid pistol = default;
            var drawTicks = 0;
            await pair.Server.WaitAssertion(() =>
            {
                pistol = Spawn("MilitiaFlarePistol");
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, pistol), Is.True);
                var remaining = em.GetComponent<GunComponent>(pistol).NextFire - pair.Server.Timing.CurTime;
                drawTicks = Math.Max(0, pair.SecondsToTicks((float) remaining.TotalSeconds));
            });
            await pair.RunTicksSync(drawTicks + 1);
            await pair.Server.WaitAssertion(() =>
            {
                int Signals() => em.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == "MilitiaSOSMarker");
                var signals = Signals();
                em.System<SharedGunSystem>().AttemptShoot(user, pistol, em.GetComponent<GunComponent>(pistol),
                    map.GridCoords.Offset(new Vector2(5, 0)));
                Assert.That(Signals(), Is.EqualTo(signals + 1), "Every player-fired flare marks distress.");
                Assert.That(em.EntityQuery<MilitiaResponderComponent>().Count(x => !em.IsQueuedForDeletion(x.Owner)), Is.EqualTo(expectedSoldiers));
                em.DeleteEntity(pistol);
            });
        }

        await pair.Server.WaitAssertion(() =>
        {
            user = Spawn("MobHuman");
            pair.Server.PlayerMan.SetAttachedEntity(session, user);
            Spawn("MilitiaRaidSOSFlare");
            Assert.That(em.EntityQuery<MilitiaResponderComponent>(), Is.Empty);
        });

        await FireFlare(0);
        await pair.Server.WaitAssertion(() => em.System<NpcFactionSystem>().AddFaction(user, "Minutemen"));
        await FireFlare(2);
        await FireFlare(2);
        await pair.Server.WaitAssertion(() =>
        {
            var gunSystem = em.System<SharedGunSystem>();
            var soldiers = em.EntityQuery<MilitiaResponderComponent>().Select(x => x.Owner).ToArray();
            var soldier = soldiers[0];
            var sentry = em.GetComponent<ScribeFieldTurretComponent>(soldier);
            Assert.That(sentry.TrackAssailants, Is.False);
            Assert.That(em.GetComponent<RecruitedFollowerComponent>(soldier).Commander, Is.EqualTo(user));
            Assert.That(gunSystem.TryGetGun(soldier, out var musket, out var gun));
            Assert.That(musket, Is.EqualTo(soldier));
            Assert.That(em.GetComponent<MilitiaResponderComponent>(soldier).IssuedGear.Any(item =>
                em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID == "MilitiaResponderMusket"), Is.True);
            Assert.That(gun!.FireRate, Is.EqualTo(0.5f));
            var shot = new TakeAmmoEvent(1, new(), map.GridCoords, soldier);
            em.EventBus.RaiseLocalEvent(musket, shot);
            Assert.That(shot.Ammo, Has.Count.EqualTo(1));
            Assert.That(em.System<InventorySystem>().TryUnequip(soldier, "head"), Is.False);
            var citizen = Spawn("MobHuman");
            var ally = Spawn("MobHuman");
            em.System<NpcFactionSystem>().AddFaction(ally, "Minutemen");
            var npc = em.System<NPCSystem>();
            npc.IssueFollowerOrder(citizen, FollowerOrderType.MilitiaDefend);
            Assert.That(sentry.TrackAssailants, Is.False);
            npc.IssueFollowerOrder(user, FollowerOrderType.MilitiaDefend);
            var hit = new DamageSpecifier { DamageDict = { ["Blunt"] = 2 } };
            var health = em.System<DamageableSystem>();
            health.TryChangeDamage(ally, hit, true, origin: citizen, doPartDamage: false);
            Assert.That(sentry.WitnessedAttacks?.ContainsKey(citizen), Is.True);
            var bystander = Spawn("MobHuman");
            var collateral = em.GetComponent<DamageableComponent>(bystander);
            health.TryChangeDamage(bystander, hit, true, origin: soldier, doPartDamage: false);
            Assert.That(collateral.TotalDamage.Float(), Is.Zero);
            npc.IssueFollowerOrder(user, FollowerOrderType.MilitiaGuard);
            Assert.That(sentry.TrackAssailants, Is.False);
            Assert.That(sentry.WitnessedAttacks, Is.Empty);
            var verbs = em.System<SharedVerbSystem>();
            var release = verbs.GetLocalVerbs(user, user, typeof(Verb)).Where(v =>
                v.Category?.Text == Loc.GetString("mm-soldier-dismiss")).ToArray();
            Assert.That(release, Has.Length.EqualTo(2));
            verbs.ExecuteVerb(release[0], user, user);
            Assert.That(soldiers.Count(em.IsQueuedForDeletion), Is.EqualTo(1));
        });
        await FireFlare(2);
        await pair.Server.WaitPost(() => pair.Server.PlayerMan.SetAttachedEntity(session, null));
        await pair.CleanReturnAsync();
    }
}
