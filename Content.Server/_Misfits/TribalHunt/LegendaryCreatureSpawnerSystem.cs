using System.Collections.Generic;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Misfits.TribalHunt;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Misfits.TribalHunt;

/// <summary>
/// Handles spawning, tracking, and loot drops for tribal hunt targets.
/// Legendary hunts use a single scaled creature; minor hunts use a nearby pack.
/// </summary>
public sealed partial class LegendaryCreatureSpawnerSystem : EntitySystem
{
    private const int SpawnAttempts = 30;
    private const float MinSpawnDistance = 100f;
    private const float MaxSpawnDistance = 500f;
    private const float MinorPackDistanceMin = 35f;
    private const float MinorPackDistanceMax = 120f;
    private const float MinorPackMemberDistanceMin = 2f;
    private const float MinorPackMemberDistanceMax = 12f;
    private const int LegendaryHealthMultiplier = 3;

    private static readonly (string PrototypeId, string CreatureName, int MinCount, int MaxCount)[] MinorHuntPool =
    {
        ("N14MobDogFeral", "feral dog", 3, 6),
        ("N14MobDogFeral", "feral dog", 3, 6),
        ("N14MobMolerat", "molerat", 4, 6),
        ("N14MobMolerat", "molerat", 4, 6),
        ("N14MobGecko", "gecko", 3, 5),
        ("N14MobGecko", "gecko", 3, 5),
        ("N14MobGeckoFire", "fire gecko", 2, 4),
        ("N14MobGeckoGolden", "golden gecko", 2, 3),
        ("N14MobRadscorpion", "radscorpion", 2, 4),
        ("N14MobRadscorpion", "radscorpion", 2, 4),
        ("N14MobMirelurk", "mirelurk", 2, 3),
        // Minor hunts can roll yao guai, but they are capped to pairs so they stay minor.
        ("N14MobYaoguai", "yao guai", 2, 2),
    };

    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly SharedMapSystem _mapManager = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly SharedTransformSystem _transformSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Subscribe to MobStateChanged instead of DestructionEventArgs so the entity
        // still has a valid TransformComponent when we spawn loot and raise events.
        SubscribeLocalEvent<LegendaryCreatureComponent, MobStateChangedEvent>(OnCreatureMobStateChanged);
    }

    /// <summary>
    /// Spawns a legendary creature near the hunt leader on a valid, unobstructed tile.
    /// </summary>
    public EntityUid? TrySpawnLegendaryCreature(string creatureProto, EntityUid huntSessionId, MapCoordinates leaderMapCoords)
    {
        EntityCoordinates spawnCoords = default;
        var foundSpawn = false;

        for (var i = 0; i < SpawnAttempts; i++)
        {
            var offset = _random.NextVector2(MinSpawnDistance, MaxSpawnDistance);
            var candidate = new MapCoordinates(leaderMapCoords.Position + offset, leaderMapCoords.MapId);

            if (!TryGetValidSpawnCoordinates(candidate, out spawnCoords))
                continue;

            foundSpawn = true;
            break;
        }

        if (!foundSpawn)
            return null;

        var creature = Spawn(creatureProto, spawnCoords);
        ApplyLegendaryHealthMultiplier(creature);

        var legComp = EnsureComp<LegendaryCreatureComponent>(creature);
        legComp.HuntSessionId = huntSessionId;
        legComp.CreatureName = "Deathclaw";
        legComp.LeatherDropCount = 3;
        legComp.RevealLocation = true;
        Dirty(creature, legComp);

        return creature;
    }

    /// <summary>
    /// Spawns a randomized minor-hunt pack near the hunt caller.
    /// The pack center is intentionally much closer than a legendary hunt target.
    /// </summary>
    public List<EntityUid>? TrySpawnMinorHuntPack(EntityUid huntSessionId, MapCoordinates leaderMapCoords, out string creatureName)
    {
        creatureName = string.Empty;
        var availablePool = new List<(string PrototypeId, string CreatureName, int MinCount, int MaxCount)>();

        foreach (var entry in MinorHuntPool)
        {
            if (_prototypeManager.TryIndex<EntityPrototype>(entry.PrototypeId, out _))
                availablePool.Add(entry);
        }

        if (availablePool.Count == 0)
            return null;

        var definition = availablePool[_random.Next(availablePool.Count)];
        creatureName = definition.CreatureName;
        var desiredCount = _random.Next(definition.MinCount, definition.MaxCount + 1);

        EntityCoordinates packCenterCoords = default;
        MapCoordinates packCenterMapCoords = default;
        var centerFound = false;

        for (var i = 0; i < SpawnAttempts; i++)
        {
            var offset = _random.NextVector2(MinorPackDistanceMin, MinorPackDistanceMax);
            var candidate = new MapCoordinates(leaderMapCoords.Position + offset, leaderMapCoords.MapId);

            if (!TryGetValidSpawnCoordinates(candidate, out packCenterCoords))
                continue;

            packCenterMapCoords = candidate;
            centerFound = true;
            break;
        }

        if (!centerFound)
            return null;

        var pack = new List<EntityUid>(desiredCount);
        for (var i = 0; i < desiredCount; i++)
        {
            var spawnCoords = packCenterCoords;
            var foundSpawn = false;

            for (var attempt = 0; attempt < SpawnAttempts; attempt++)
            {
                var offset = _random.NextVector2(MinorPackMemberDistanceMin, MinorPackMemberDistanceMax);
                var candidate = new MapCoordinates(packCenterMapCoords.Position + offset, packCenterMapCoords.MapId);

                if (!TryGetValidSpawnCoordinates(candidate, out spawnCoords))
                    continue;

                foundSpawn = true;
                break;
            }

            if (!foundSpawn)
                continue;

            var creature = Spawn(definition.PrototypeId, spawnCoords);
            var minorComp = EnsureComp<MinorHuntCreatureComponent>(creature);
            minorComp.HuntSessionId = huntSessionId;
            minorComp.CreatureName = definition.CreatureName;
            minorComp.RevealLocation = true;
            pack.Add(creature);
        }

        if (pack.Count < definition.MinCount)
        {
            foreach (var creature in pack)
            {
                if (Exists(creature))
                    QueueDel(creature);
            }

            return null;
        }

        return pack;
    }

    private void ApplyLegendaryHealthMultiplier(EntityUid creature)
    {
        if (!TryComp(creature, out MobThresholdsComponent? thresholds))
            return;

        ScaleThreshold(creature, MobState.SoftCritical, thresholds);
        ScaleThreshold(creature, MobState.Critical, thresholds);
        ScaleThreshold(creature, MobState.Dead, thresholds);
    }

    private void ScaleThreshold(EntityUid creature, MobState state, MobThresholdsComponent thresholds)
    {
        var threshold = _mobThreshold.GetThresholdForState(creature, state, thresholds);
        if (threshold <= 0)
            return;

        _mobThreshold.SetMobStateThreshold(creature, threshold * LegendaryHealthMultiplier, state, thresholds);
    }

    private const float TrailSeparation = 20f;

    // Traced just inside the marked Wendover perimeter in surface world coordinates
    // (map_configs.yml: west -517, south -328, east 484, north 311).
    // Keep the southeast spur without admitting the compound immediately west of it.
    private static readonly Vector2[] HuntBoundary =
    {
        new(-156, 59), new(-137, 113), new(-112, 125), new(-33, 153),
        new(128, 167), new(142, 182), new(235, 166), new(268, 130),
        new(280, 96), new(268, -8), new(293, -73), new(305, -130),
        new(334, -202), new(334, -247), new(323, -257), new(290, -242),
        new(272, -180), new(252, -159), new(191, -163), new(114, -155),
        new(-51, -167), new(-97, -159), new(-130, -130), new(-140, -36),
    };

    internal static bool InsideHuntArea(Vector2 position)
    {
        // Horizontal ray crossing handles the concave southern edge.
        var inside = false;
        var previous = HuntBoundary[^1];
        foreach (var point in HuntBoundary)
        {
            if ((point.Y > position.Y) != (previous.Y > position.Y) &&
                position.X < point.X + (position.Y - point.Y) * (previous.X - point.X) / (previous.Y - point.Y))
                inside = !inside;

            previous = point;
        }
        return inside;
    }

    // Check the actual tile center after snapping, including both randomized escorts.
    // Keep ordinary bounties within the same playable boundary as legendary hunts.
    public List<EntityCoordinates> BountySites(MapCoordinates origin, int count)
    {
        var result = new List<EntityCoordinates>();
        for (var i = 0; i < 256 && result.Count < count; i++)
        {
            var center = result.Count == 0 ? origin : _transformSystem.ToMapCoordinates(result[0]);
            var offset = result.Count > 0 ? _random.NextVector2(2f, 5f)
                : i < 96 ? _random.NextVector2(40f, 180f) : _random.NextVector2(14f, 40f);
            var candidate = new MapCoordinates(center.Position + offset, origin.MapId);
            if (TryGetHuntTile(candidate, out var site) && !result.Contains(site) &&
                Vector2.DistanceSquared(origin.Position, _transformSystem.ToMapCoordinates(site).Position) >= 64f)
                result.Add(site);
        }
        return result;
    }

    private bool TryGetHuntTile(MapCoordinates candidate, out EntityCoordinates tile)
    {
        return TryGetValidSpawnCoordinates(candidate, out tile) &&
               InsideHuntArea(_transformSystem.ToMapCoordinates(tile).Position);
    }

    // The wasteland can be the map entity itself, not a child grid. Include both.
    private List<EntityCoordinates> HuntTiles(MapId mapId)
    {
        var tiles = new List<EntityCoordinates>();
        var grids = AllEntityQuery<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var id, out var grid, out var xform))
        {
            if (xform.MapID != mapId || TerminatingOrDeleted(id))
                continue;

            var enumerator = _mapSystem.GetAllTilesEnumerator(id, grid);
            while (enumerator.MoveNext(out var tile))
            {
                if (tile is not { } entry || entry.Tile.IsSpace())
                    continue;
                tiles.Add(_mapSystem.GridTileToLocal(id, grid, entry.GridIndices));
            }
        }
        return tiles;
    }

    // Draw without replacement so a miss never wastes a later attempt on the same tile.
    private IEnumerable<MapCoordinates> RandomHuntSites(MapId mapId)
    {
        var tiles = HuntTiles(mapId);
        for (var remaining = tiles.Count; remaining > 0; remaining--)
        {
            var index = _random.Next(remaining);
            var chosen = tiles[index];
            tiles[index] = tiles[remaining - 1];
            var candidate = _transformSystem.ToMapCoordinates(chosen);
            if (InsideHuntArea(candidate.Position))
                yield return candidate;
        }
    }

    internal List<EntityCoordinates> FindTrailSites(MapCoordinates origin)
    {
        var sites = new List<EntityCoordinates>(3);
        var fallback = new List<EntityCoordinates>(3);
        foreach (var candidate in RandomHuntSites(origin.MapId))
        {
            if (!TryGetHuntTile(candidate, out var site))
                continue;

            // On small maps keep three distinct clear tiles even if the preferred
            // spacing is impossible. Never relax terrain or collision checks.
            if (fallback.Count < 3 && !fallback.Contains(site))
                fallback.Add(site);

            var position = _transformSystem.ToMapCoordinates(site).Position;
            if (sites.Exists(other => (_transformSystem.ToMapCoordinates(other).Position - position).LengthSquared()
                < TrailSeparation * TrailSeparation))
                continue;

            sites.Add(site);
            if (sites.Count == 3)
                return sites;
        }
        return fallback;
    }

    public (EntityUid Leader, EntityUid First, EntityUid Second)? TrySpawnCryptid(string suffix, MapCoordinates origin)
    {
        foreach (var candidate in RandomHuntSites(origin.MapId))
        {
            if (TrySpawnCryptidGroup(suffix, candidate) is { } group)
                return group;
        }

        return null;
    }

    internal (EntityUid Leader, EntityUid First, EntityUid Second)? TrySpawnCryptidGroup(string suffix, MapCoordinates center)
    {
        if (!TryGetHuntTile(center, out var leader))
            return null;

        // Reserve two distinct, clear tiles on the same grid before spawning any of the group.
        EntityCoordinates? first = null;
        for (var i = 0; i < SpawnAttempts; i++)
        {
            var position = center.Position + _random.NextVector2(2f, 4f);
            if (!TryGetHuntTile(new MapCoordinates(position, center.MapId), out var slot)
                || slot.EntityId != leader.EntityId || (slot.Position - leader.Position).LengthSquared() < 4f)
                continue;

            if (first is not { } other)
            {
                first = slot;
                continue;
            }

            if ((slot.Position - other.Position).LengthSquared() < 4f)
                continue;

            var species = suffix is "Salem" or "Razorclaw" or "Mythic" ? "Deathclaw" : suffix;
            var escort = "CryptidCompanion" + species;
            var boss = Spawn("ReclamationCryptid" + suffix, leader);
            var left = Spawn(escort, other);
            var right = Spawn(escort, slot);
            // CommonwealthCryptid is hostile to itself. Only exempt this specific pack.
            _factions.IgnoreEntities(boss, new[] { left, right });
            _factions.IgnoreEntities(left, new[] { boss, right });
            _factions.IgnoreEntities(right, new[] { boss, left });
            return (boss, left, right);
        }

        return null;
    }

    private bool TryGetValidSpawnCoordinates(MapCoordinates mapCoords, out EntityCoordinates spawnCoords)
    {
        spawnCoords = default;

        if (!_mapManager.TryFindGridAt(mapCoords, out var gridUid, out var gridComp))
            return false;

        var tileIndices = _mapSystem.CoordinatesToTile(gridUid, gridComp, mapCoords);
        var gridCoords = _mapSystem.GridTileToLocal(gridUid, gridComp, tileIndices);
        var tileRef = _mapSystem.GetTileRef(gridUid, gridComp, gridCoords);

        // #Misfits Fix - Also reject air-blocked tiles (inside walls, sealed rooms) and
        // space tiles. Using only IsTileBlocked with MobMask missed fully enclosed areas
        // where no mob-collidable fixture overlaps the exact tile center.
        if (tileRef.Tile.IsSpace()
            || _turf.IsTileBlocked(tileRef, CollisionGroup.MobMask)
            || _atmosphere.IsTileAirBlocked(gridUid, tileIndices, mapGridComp: gridComp))
            return false;

        spawnCoords = gridCoords;
        return true;
    }

    /// <summary>
    /// Fires when the creature transitions to Dead. The entity still has a valid
    /// TransformComponent here, so physics queries and loot spawns are safe.
    /// </summary>
    private void OnCreatureMobStateChanged(EntityUid uid, LegendaryCreatureComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        // Cache coordinates while the entity is still fully intact.
        var coords = _transformSystem.GetMoverCoordinates(uid);

        RaiseLocalEvent(uid, new LegendaryCreatureKilledEvent());

        // Spawn loot at the cached position instead of querying the dying entity's physics.
        for (var i = 0; i < comp.LeatherDropCount; i++)
        {
            Spawn("TribalLegendaryLeather", coords);
        }
    }
}
