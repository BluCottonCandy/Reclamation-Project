using System;
using System.Numerics;
using Content.Server._ReclamationProject.Encounters;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared._Misfits.NPC;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Gravity;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests.NPC;

[TestFixture]
public sealed class HostileObstacleTest
{
    [TestCase("N14MobGhoulFeral")]
    [TestCase("N14MobRaiderPsycho")]
    [TestCase("N14MobSuperMutantNPC")]
    public async Task PursuitCanBreachWithoutPrototypeOptIn(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var npc = em.SpawnEntity(prototype, map.GridCoords);
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            em.System<NpcFactionSystem>().AddFaction((target, null), "Wastelander");
            var board = em.GetComponent<HTNComponent>(npc).Blackboard;
            em.System<NPCSystem>().SetBlackboard(npc, NPCBlackboard.NavSmash, false);
            var pathfinding = em.System<PathfindingSystem>();
            var goal = new EntityCoordinates(target, Vector2.Zero);
            Assert.That(pathfinding.GetFlags(npc, goal).HasFlag(PathFlags.Smashing), Is.True);
            Assert.That(pathfinding.GetFlags(board, goal, false).HasFlag(PathFlags.Smashing), Is.False);
            Assert.That(pathfinding.GetFlags(npc, map.GridCoords).HasFlag(PathFlags.Smashing), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("MilitiaBarricade", false)]
    [TestCase("WallWood", false)]
    [TestCase("WallWood", true)]
    public async Task AttackerBreaksBarrierAndReachesDestination(string barrier, bool pursuePlayer)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var transform = em.System<SharedTransformSystem>();
        EntityUid attacker = default;
        EntityUid blocker = default;
        EntityUid objective = default;
        EntityCoordinates Tile(int x, int y) => new(map.Grid, new Vector2(x + 0.5f, y + 0.5f));

        await pair.Server.WaitAssertion(() =>
        {
            var maps = em.System<SharedMapSystem>();
            var gravity = em.EnsureComponent<GravityComponent>(map.Grid);
            gravity.Inherent = true;
            gravity.EnabledVV = true;
            // The only available spawn tiles are on the far side of the barrier.
            for (var y = -1; y <= 9; y++)
            {
                var width = y >= 4 ? 3 : 1;
                for (var x = -width; x <= width; x++)
                {
                    maps.SetTile(map.Grid, Tile(x, y), map.Tile.Tile);
                    if (Math.Abs(x) == width || y is -1 or 9 || y == 4 && Math.Abs(x) >= 1)
                        em.SpawnEntity("WallPlastitaniumIndestructible", Tile(x, y));
                }
            }
            blocker = em.SpawnEntity(barrier, Tile(0, 2));
            if (barrier == "WallWood")
            {
                // Leave a few HP so the ghoul can finish before its retaliation memory expires.
                var structural = pair.Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Structural");
                em.System<DamageableSystem>().TryChangeDamage(blocker, new DamageSpecifier(structural, 147), ignoreResistances: true);
            }
            objective = em.SpawnEntity(pursuePlayer ? "MobHuman" : null, Tile(0, 0));
        });
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            if (pursuePlayer)
            {
                attacker = em.SpawnEntity("N14MobGhoulFeral", Tile(0, 5));
                em.System<NpcFactionSystem>().AddFaction((objective, null), "Wastelander");
                em.System<NPCSystem>().SetBlackboard(attacker, NPCBlackboard.NavSmash, false);
                Assert.That(em.System<NPCRetaliationSystem>().TryRetaliate(
                    (attacker, em.GetComponent<NPCRetaliationComponent>(attacker)), objective), Is.True);
            }
            else
            {
                var spawned = em.System<WastelandEncounterSystem>().SpawnWave(objective, objective, 1,
                    _ => "N14MobGhoulFeral", mob => attacker = mob);
                Assert.That(spawned, Is.EqualTo(1));
            }
            em.RemoveComponent<ProximityNPCComponent>(attacker);
            em.System<NPCSystem>().WakeNPC(attacker);
            Assert.That(transform.GetWorldPosition(attacker).Y, Is.GreaterThan(transform.GetWorldPosition(blocker).Y));
        });

        var reached = false;
        for (var i = 0; i < 25 && !reached; i++)
        {
            await pair.RunSeconds(2);
            await pair.Server.WaitAssertion(() =>
                reached = (transform.GetWorldPosition(attacker) - transform.GetWorldPosition(objective)).Length() < 1.9f);
        }
        await pair.Server.WaitAssertion(() =>
        {
            var steering = em.TryGetComponent<NPCSteeringComponent>(attacker, out var nav)
                ? $"{nav.Status}, {nav.Flags}, {nav.CurrentPath.Count} nodes" : "no steering order";
            Assert.That(em.EntityExists(blocker), Is.False,
                $"Attacker at {transform.GetWorldPosition(attacker)}, {steering}, barrier damage " +
                $"{(em.TryGetComponent<DamageableComponent>(blocker, out var damage) ? damage.TotalDamage : 0)}");
            Assert.That(reached, Is.True, "The attacker must continue toward its original objective after breaching.");
        });
        await pair.CleanReturnAsync();
    }
}
