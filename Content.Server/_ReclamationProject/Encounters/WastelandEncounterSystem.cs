using System.Numerics;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Spawning;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;

namespace Content.Server._ReclamationProject.Encounters;

public sealed class WastelandEncounterSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly PathfindingSystem _pathfinding = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly HTNSystem _htn = default!;

    private const int PreferredSpawnDistance = 10;
    private const int MaxSpawnDistance = 20;
    private const int MinSpawnDistance = 4;
    private const float AttackerLifetimeSeconds = 5 * 60;

    private static readonly Vector2i[] Neighbors = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    public int SpawnWave(EntityUid origin, EntityUid objective, int count, Func<int, EntProtoId> select,
        Action<EntityUid>? onSpawn = null, float lifetimeSeconds = AttackerLifetimeSeconds)
    {
        var positions = FindApproaches(origin);
        var spawned = 0;
        foreach (var position in positions)
        {
            var prototype = select(spawned);
            var mob = EntityManager.SpawnIfUnobstructed(prototype, position, CollisionGroup.MobMask);
            if (mob == null)
                continue;

            EnsureComp<TimedDespawnComponent>(mob.Value).Lifetime = lifetimeSeconds;
            if (TryComp<HTNComponent>(mob, out var brain))
            {
                var follow = _prototypes.Index(brain.RootTask.Task).FollowerFollow ?? "N14FollowHostileCompound";
                brain.RootTask = new HTNCompoundTask { Task = follow };
                _npc.SetBlackboard(mob.Value, NPCBlackboard.FollowTarget, new EntityCoordinates(objective, Vector2.Zero), brain);
                _npc.SetBlackboard(mob.Value, NPCBlackboard.RaidObjective, objective, brain);
                _npc.SetBlackboard(mob.Value, "FollowRange", 1.5f, brain);
                _npc.SetBlackboard(mob.Value, "FollowCloseRange", 1f, brain);
                _htn.Replan(brain);
            }

            onSpawn?.Invoke(mob.Value);
            if (++spawned == count)
                break;
        }
        return spawned;
    }

    private List<EntityCoordinates> FindApproaches(EntityUid scanner)
    {
        var outer = new List<EntityCoordinates>();
        var inner = new List<EntityCoordinates>();
        var origin = _transform.GetMapCoordinates(scanner);
        if (!_map.TryFindGridAt(origin, out var gridUid, out var grid))
            return outer;

        var start = _map.CoordinatesToTile(gridUid, grid, origin);
        var seen = new HashSet<Vector2i> { start };
        var queue = new Queue<(Vector2i Tile, int Distance)>();
        queue.Enqueue((start, 0));
        while (queue.TryDequeue(out var node))
        {
            foreach (var step in Neighbors)
            {
                var tile = node.Tile + step;
                if (!seen.Add(tile))
                    continue;

                var position = _map.GridTileToLocal(gridUid, grid, tile);
                var tileRef = _map.GetTileRef(gridUid, grid, position);
                if (tileRef.Tile.IsSpace())
                    continue;

                var blocked = _turf.IsTileBlocked(tileRef, CollisionGroup.MobMask);
                if (blocked && _turf.IsTileBlocked(gridUid, tile, CollisionGroup.MobMask, _pathfinding.CanSmash, grid))
                    continue;

                var distance = node.Distance + 1;
                if (distance < MaxSpawnDistance)
                    queue.Enqueue((tile, distance));

                // A raid can approach through a barricade, but cannot spawn inside it.
                if (blocked)
                    continue;

                if (distance >= PreferredSpawnDistance)
                    outer.Add(position);
                else if (distance >= MinSpawnDistance)
                    inner.Add(position);
            }
        }

        _random.Shuffle(outer);
        _random.Shuffle(inner);
        outer.AddRange(inner);
        return outer;
    }
}
