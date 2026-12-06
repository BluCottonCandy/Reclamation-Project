using System.Numerics;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Xenoarchaeology.Equipment.Systems;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Spawning;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeScanEncounterComponent : Component
{
    [DataField(required: true)] public List<ScribeWaveFamily> CommonFamilies = new();
    [DataField(required: true)] public ScribeWaveFamily Mutants = default!;
    [DataField] public float MutantChance = 0.05f;
    [DataField] public float BossChance = 0.05f;
    [DataField] public float DefendedBossChance = 0.8f;
    [DataField] public float TurretRange = 30f;
}

[DataDefinition]
public sealed partial class ScribeWaveFamily
{
    [DataField(required: true)] public List<EntProtoId> Members = new();
    [DataField(required: true)] public EntProtoId Boss;
}

public sealed class ScribeScanEncounterSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly HTNSystem _htn = default!;

    private const int PreferredSpawnDistance = 10;
    private const int MaxSpawnDistance = 20;
    private const int MinSpawnDistance = 4;
    private const float AttackerLifetimeSeconds = 5 * 60;

    private static readonly Vector2i[] Neighbors = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeScanEncounterComponent, ArtifactScanPulseEvent>(OnPulse);
    }

    private void OnPulse(Entity<ScribeScanEncounterComponent> ent, ref ArtifactScanPulseEvent pulse)
    {
        var family = _random.Prob(ent.Comp.MutantChance) ? ent.Comp.Mutants : _random.Pick(ent.Comp.CommonFamilies);
        var boss = pulse.Number == 2 && _random.Prob(GetBossChance(ent));
        var count = _random.Next(4, 9);
        var positions = FindApproaches(ent.Owner);
        var spawned = 0;
        foreach (var position in positions)
        {
            var prototype = boss && spawned == 0 ? family.Boss : _random.Pick(family.Members);
            var mob = EntityManager.SpawnIfUnobstructed(prototype, position, CollisionGroup.MobMask);
            if (mob == null)
                continue;

            EnsureComp<TimedDespawnComponent>(mob.Value).Lifetime = AttackerLifetimeSeconds;
            if (TryComp<HTNComponent>(mob, out var brain))
            {
                var follow = _prototypes.Index(brain.RootTask.Task).FollowerFollow ?? "N14FollowHostileCompound";
                brain.RootTask = new HTNCompoundTask { Task = follow };
                _npc.SetBlackboard(mob.Value, NPCBlackboard.FollowTarget, new EntityCoordinates(pulse.Artifact, Vector2.Zero), brain);
                _npc.SetBlackboard(mob.Value, "FollowRange", 1.5f, brain);
                _npc.SetBlackboard(mob.Value, "FollowCloseRange", 1f, brain);
                _htn.Replan(brain);
            }

            if (++spawned == count)
                break;
        }
    }

    public float GetBossChance(Entity<ScribeScanEncounterComponent> scanner)
    {
        var origin = _transform.GetMapCoordinates(scanner.Owner);
        var turrets = EntityQueryEnumerator<ScribeFieldTurretComponent, TransformComponent>();
        while (turrets.MoveNext(out var uid, out var turret, out var transform))
        {
            if (turret.Spent || !transform.Anchored)
                continue;

            var position = _transform.GetMapCoordinates(uid, transform);
            if (origin.MapId == position.MapId &&
                Vector2.DistanceSquared(origin.Position, position.Position) <= scanner.Comp.TurretRange * scanner.Comp.TurretRange)
                return scanner.Comp.DefendedBossChance;
        }

        return scanner.Comp.BossChance;
    }

    // Search only once per wave. Walk out from the scanner so walls and vacuum separate rooms.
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
                if (tileRef.Tile.IsSpace() || _turf.IsTileBlocked(tileRef, CollisionGroup.MobMask))
                    continue;

                var distance = node.Distance + 1;
                if (distance < MaxSpawnDistance)
                    queue.Enqueue((tile, distance));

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
