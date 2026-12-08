using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Damage;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodTurretDefenseTest
{
    // A slow fire rate keeps the targets alive long enough to measure when the sentry stops.
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: BrotherhoodTestSlowSentry
          parent: BoSFieldTurret
          components:
          - type: Gun
            fireRate: 0.25
        - type: entity
          id: MinutemenTestSlowSentry
          parent: MilitiaSentry
          components:
          - type: Gun
            fireRate: 0.25
        """;

    [TestCase("BrotherhoodTestSlowSentry", "BrotherhoodOfSteel", "BoSOffDuty")]
    [TestCase("MinutemenTestSlowSentry", "Minutemen", "MinutemenRecruit")]
    public async Task SentryShootsAnAssailantUntilFifteenSecondsAfterTheirLastHit(string sentryType, string faction, string allyJob)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var session = pair.Server.PlayerMan.GetSessionById(pair.Client.Session!.UserId);
        var blunt = pair.Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Blunt");
        EntityUid sentry = default, member = default, attacker = default, second = default, ally = default;
        int Ammo() => em.GetComponent<BasicEntityAmmoProviderComponent>(sentry).Count!.Value;
        EntityUid[] Targets() => em.System<NPCUtilitySystem>()
            .GetEntities(em.GetComponent<HTNComponent>(sentry).Blackboard, "BoSFieldSentryAssailants", false)
            .Entities.Keys.ToArray();
        void Hit(EntityUid who) => em.System<DamageableSystem>()
            .TryChangeDamage(member, new DamageSpecifier(blunt, 1), origin: who);

        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -6; x <= 6; x++)
            for (var y = -3; y <= 3; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            EntityUid Spawn(string id, int x, int y) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, y)));
            sentry = Spawn(sentryType, 0, 0);
            member = Spawn("MobHuman", 2, 2);
            attacker = Spawn("MobHuman", 4, 0);
            second = Spawn("MobHuman", -4, 0);
            ally = Spawn("MobHuman", 2, 0);
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, ally);
            em.System<SharedRoleSystem>().MindAddRole(mind, new JobComponent { Prototype = allyJob });
            pair.Server.PlayerMan.SetAttachedEntity(session, attacker);
            em.System<NpcFactionSystem>().AddFaction(member, faction);
        });
        await pair.RunSeconds(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Ammo(), Is.EqualTo(150));
            Hit(ally);
            Assert.That(Targets(), Is.Empty, "The sentry recognizes the job even without an ID.");
            Hit(attacker);
            Assert.That(Targets(), Is.EquivalentTo(new[] { attacker }));
        });
        await pair.RunSeconds(7);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Ammo(), Is.LessThan(150));
            Assert.That(em.GetComponent<DamageableComponent>(ally).Damage.DamageDict["Piercing"].Float(), Is.Zero,
                "A faction member was standing between the sentry and its target.");
            Assert.That(em.GetComponent<DamageableComponent>(attacker).Damage.DamageDict["Piercing"].Float(), Is.Positive);
            Hit(second);
            Hit(attacker);
        });
        await pair.RunSeconds(10);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Targets(), Is.EquivalentTo(new[] { attacker, second }));
            Hit(second);
        });
        await pair.RunSeconds(6);
        await pair.Server.WaitAssertion(() => Assert.That(Targets(), Is.EquivalentTo(new[] { second })));
        await pair.RunSeconds(10);
        var remaining = 0;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(Targets(), Is.Empty);
            remaining = Ammo();
        });
        await pair.RunSeconds(6);
        await pair.Server.WaitAssertion(() => Assert.That(Ammo(), Is.EqualTo(remaining)));
        await pair.Server.WaitPost(() => pair.Server.PlayerMan.SetAttachedEntity(session, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyBrotherhoodSentriesThatWitnessTheHitRespond()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.EntMan;
        var blunt = pair.Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Blunt");
        await pair.Server.WaitAssertion(() =>
        {
            for (var x = -3; x <= 24; x++)
            for (var y = -4; y <= 4; y++)
                em.System<SharedMapSystem>().SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            EntityUid Spawn(string id, int x, int y) => em.SpawnEntity(id, map.GridCoords.Offset(new Vector2(x, y)));
            var sentry = Spawn("BoSFieldTurret", 0, 0);
            var farSentry = Spawn("BoSFieldTurret", 24, 0);
            var militia = Spawn("MilitiaSentry", 0, -3);
            var member = Spawn("MobHuman", 4, 3);
            var attacker = Spawn("MobHuman", 4, 0);
            var bystander = Spawn("MobHuman", 3, -2);
            var factions = em.System<NpcFactionSystem>();
            factions.AddFaction(member, "BrotherhoodOfSteel");
            void Hit(EntityUid victim, EntityUid? who, int amount = 1) => em.System<DamageableSystem>()
                .TryChangeDamage(victim, new DamageSpecifier(blunt, amount), origin: who);
            EntityUid[] Targets(EntityUid turret) => em.System<NPCUtilitySystem>().GetEntities(
                em.GetComponent<HTNComponent>(turret).Blackboard, "BoSFieldSentryAssailants", false).Entities.Keys.ToArray();
            Hit(bystander, attacker);
            Hit(member, null);
            Hit(member, member);
            Hit(member, attacker, -1);
            Assert.That(Targets(sentry), Is.Empty);

            var wall = Spawn("WallSolid", 2, 0);
            Hit(member, attacker);
            em.DeleteEntity(wall);
            Assert.That(Targets(sentry), Is.Empty, "The sentry could not see the attacker.");
            var transform = em.System<SharedTransformSystem>();
            var original = em.GetComponent<TransformComponent>(member).Coordinates;
            transform.SetCoordinates(member, map.GridCoords.Offset(new Vector2(20, 2)));
            Hit(member, attacker);
            transform.SetCoordinates(member, original);
            Assert.That(Targets(sentry), Is.Empty, "The member was outside the sentry's vision.");
            Hit(member, attacker);
            Assert.That(Targets(sentry), Is.EquivalentTo(new[] { attacker }));
            Assert.That(Targets(farSentry), Is.Empty);
            Assert.That(Targets(militia), Is.Empty);

            factions.AddFaction(attacker, "BrotherhoodOfSteel");
            Hit(member, attacker);
            Assert.That(Targets(sentry), Is.Empty, "A previously acquired target is now a member.");
            var hostile = Spawn("N14MobGhoulFeral", 2, 0);
            EntityUid[] Ordinary() => em.System<NPCUtilitySystem>().GetEntities(
                em.GetComponent<HTNComponent>(sentry).Blackboard, "BoSFieldTurretTargets", false).Entities.Keys.ToArray();
            Assert.That(Ordinary(), Does.Contain(hostile));
            factions.AddFaction(hostile, "BrotherhoodOfSteel");
            Assert.That(Ordinary(), Does.Not.Contain(hostile), "Membership overrides hostile AI factions.");
        });
        await pair.CleanReturnAsync();
    }
}
