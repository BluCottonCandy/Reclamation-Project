using System.Linq;
using Content.Server._Misfits.Expeditions;
using Content.Server._ReclamationProject.Pack;
using Content.Shared._Misfits.Expeditions;
using Content.Shared._Misfits.TribalHunt;
using Content.Shared.Maps;
using Content.Shared.Chasm;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Misfits.TribalHunt;

public sealed partial class LegendaryCreatureSpawnerSystem
{
    private static readonly Vector2i[] Neighbors = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    public List<EntityUid>? TrySpawnPackHunt(EntityUid caller, MapCoordinates origin,
        PackHuntTier tier, int hunters, out string name)
    {
        var encounter = RollPackHunt(tier, _random.Next());
        name = encounter.Name;
        if (!_mapSystem.TryFindGridAt(origin, out var grid, out var gridComp))
            return null;

        var start = _mapSystem.CoordinatesToTile(grid, gridComp, origin);
        var sites = FindHuntSites(grid, gridComp, start, encounter.Mobs.Length);
        if (sites == null)
            return null;

        var pack = new List<EntityUid>(sites.Count);
        for (var i = 0; i < sites.Count; i++)
        {
            var mob = Spawn(encounter.Mobs[i], _mapSystem.GridTileToLocal(grid, gridComp, sites[i]));
            var target = EnsureComp<MinorHuntCreatureComponent>(mob);
            target.HuntSessionId = caller;
            target.CreatureName = name;
            target.TrophyPoints = encounter.Points;
            if (i == 0 && encounter.GuardianFamily is {} family)
                EntityManager.System<ExpeditionBossSystem>().ConfigureFinalGuardian(mob, family, encounter.Mobs[i],
                    hunters, new Random(_random.Next()));
            if (encounter.Points > 0)
                EntityManager.System<PackHuntTrophySystem>().MarkStartingEquipment(mob, encounter.Points);
            pack.Add(mob);
        }
        return pack;
    }

    public sealed record PackEncounter(string Name, string[] Mobs, int Points, ExpeditionMobFamily? GuardianFamily = null);

    public static PackEncounter RollPackHunt(PackHuntTier tier, int seed)
    {
        var rng = new Random(seed);
        if (tier == PackHuntTier.Easy)
        {
            var prey = MinorHuntPool[rng.Next(MinorHuntPool.Length)];
            return new(prey.CreatureName, Enumerable.Repeat(prey.PrototypeId, rng.Next(prey.MinCount, prey.MaxCount + 1)).ToArray(), 10);
        }
        if (tier == PackHuntTier.Hard)
        {
            var queen = rng.Next(2) == 0;
            var boss = queen ? "ReclamationMobMirelurkQueen" : "ReclamationMobRazorclaw";
            var escort = queen ? "N14MobMirelurk" : "N14MobDeathclaw";
            return new(queen ? "mirelurk queen" : "razorclaw", [boss, .. Enumerable.Repeat(escort, rng.Next(1, 3))], 50);
        }

        var family = (N14ExpeditionEnemyFamily) rng.Next(3);
        var (name, guardianFamily, bosses) = family switch
        {
            N14ExpeditionEnemyFamily.Ghouls => ("feral ghouls", ExpeditionMobFamily.Ghoul,
                new[] { ExpeditionEncounterPlan.NamedEnemies[(int) family], "N14MobGhoulMaypole" }),
            N14ExpeditionEnemyFamily.SuperMutants => ("super mutants", ExpeditionMobFamily.SuperMutant,
                new[] { ExpeditionEncounterPlan.NamedEnemies[(int) family], "ReclamationExpeditionBehemoth", "N14MobSuperMutantNCO", "ReclamationExpeditionNightkinElite" }),
            _ => ("raiders", ExpeditionMobFamily.Raider,
                new[] { ExpeditionEncounterPlan.NamedEnemies[(int) family], "N14MobRaiderBoss", "N14MobRaiderHunter" }),
        };
        var bossId = bosses[rng.Next(bosses.Length)];
        var roster = ExpeditionRosters[family];
        var mobs = new string[rng.Next(4, 9)];
        mobs[0] = bossId;
        for (var i = 1; i < mobs.Length; i++)
            mobs[i] = roster[rng.Next(roster.Length)];
        return new(name, mobs, family == N14ExpeditionEnemyFamily.Raiders ? 0 : 30, guardianFamily);
    }

    // Both the surface expedition plans and the underground themes supply encounter variants.
    private static readonly Dictionary<N14ExpeditionEnemyFamily, string[]> ExpeditionRosters = BuildExpeditionRosters();
    private static Dictionary<N14ExpeditionEnemyFamily, string[]> BuildExpeditionRosters()
    {
        var themes = Enum.GetValues<UndergroundTheme>().SelectMany(t => UndergroundThemeProfiles.GetProfile(t).MobThemes)
            .Where(t => !t.IsHodgepodge).ToArray();
        var rosters = new Dictionary<N14ExpeditionEnemyFamily, string[]>();
        foreach (var family in Enum.GetValues<N14ExpeditionEnemyFamily>())
        {
            var underground = family switch
            {
                N14ExpeditionEnemyFamily.SuperMutants => ExpeditionMobFamily.SuperMutant,
                N14ExpeditionEnemyFamily.Raiders => ExpeditionMobFamily.Raider,
                _ => ExpeditionMobFamily.Ghoul
            };
            var pool = themes.Where(t => t.Family == underground).SelectMany(t => t.MobPool.Select(m => m.Prototype)).ToHashSet();
            foreach (var difficulty in Enum.GetValues<N14ExpeditionCombatTier>())
            {
                if (family == N14ExpeditionEnemyFamily.Ghouls && difficulty != N14ExpeditionCombatTier.Easy ||
                    family == N14ExpeditionEnemyFamily.SuperMutants && difficulty == N14ExpeditionCombatTier.Easy)
                    continue;
                pool.UnionWith(ExpeditionEncounterPlan.Create(difficulty, 1, family).Enemies);
            }
            pool.ExceptWith(ExpeditionEncounterPlan.NamedEnemies);
            pool.ExceptWith(["N14MobRaiderBoss", "ReclamationExpeditionNightkinElite", "N14MobGhoulMaypole", "N14MobBehemoth"]);
            rosters.Add(family, pool.Order().ToArray());
        }
        return rosters;
    }

    // Explore only cardinally connected floor on the caller's grid. An open tile beyond
    // a perimeter fence can never enter the frontier. Search cost is bounded per hunt.
    private List<Vector2i>? FindHuntSites(EntityUid grid, MapGridComponent map, Vector2i start, int count)
    {
        var offset = _random.NextVector2(MinorPackDistanceMin, MinorPackDistanceMax);
        var goal = start + new Vector2i((int) offset.X, (int) offset.Y);
        var checkedTiles = new Dictionary<Vector2i, bool>();
        bool Walkable(Vector2i tile)
        {
            if (checkedTiles.TryGetValue(tile, out var walkable))
                return walkable;
            var turf = _mapSystem.GetTileRef(grid, map, tile);
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid, map, tile);
            while (anchored.MoveNext(out var entity))
                if (HasComp<ChasmComponent>(entity))
                    return checkedTiles[tile] = false;
            return checkedTiles[tile] = !turf.Tile.IsSpace() &&
                !_turf.IsTileBlocked(turf, CollisionGroup.MobMask, minIntersectionArea: 0f) &&
                !_atmosphere.IsTileAirBlocked(grid, tile, mapGridComp: map);
        }

        var seen = new HashSet<Vector2i> { start };
        var frontier = new PriorityQueue<Vector2i, float>();
        frontier.Enqueue(start, 0);
        Vector2i? center = null;
        var closest = float.MaxValue;
        for (var step = 0; step < 700 && frontier.TryDequeue(out var tile, out _); step++)
        {
            var distance = (tile - start).Length;
            var toGoal = (tile - goal).Length;
            if (distance >= MinorPackDistanceMin && distance <= MinorPackDistanceMax && toGoal < closest)
            {
                center = tile;
                closest = toGoal;
                if (toGoal < 3)
                    break;
            }
            foreach (var direction in Neighbors)
            {
                var next = tile + direction;
                if ((next - start).Length <= MinorPackDistanceMax && seen.Add(next) && Walkable(next))
                    frontier.Enqueue(next, (next - goal).Length);
            }
        }
        if (center is not {} anchor)
            return null;

        var sites = new List<Vector2i> { anchor };
        var nearby = new Queue<Vector2i>();
        nearby.Enqueue(anchor);
        seen.Clear();
        seen.Add(anchor);
        while (nearby.TryDequeue(out var tile))
        {
            foreach (var direction in Neighbors)
            {
                var next = tile + direction;
                if ((next - anchor).Length > MinorPackMemberDistanceMax || !seen.Add(next) || !Walkable(next))
                    continue;
                nearby.Enqueue(next);
                if ((next - anchor).Length >= MinorPackMemberDistanceMin && (next - start).Length >= MinorPackDistanceMin)
                    sites.Add(next);
            }
        }
        if (sites.Count < count)
            return null;
        _random.Shuffle(sites);
        return sites.GetRange(0, count);
    }
}
