using System;
using Content.Server.GameTicking;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.Operators;

/// <summary>
/// Apply the Wendover cellar layout before MapInit activates the hostile spawners.
/// Both ladder ends are on the surface grid, despite the separate interiors.
/// </summary>
public sealed class OperatorBaseSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _readers = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded);
    }

    private void OnMapLoaded(PostGameMapLoad ev)
    {
        if (ev.GameMap.ID != "ReclamationWendover")
            return;

        foreach (var grid in ev.Grids)
        {
            var entrance = false;
            var cellar = false;
            var remove = new List<EntityUid>();
            var doors = new List<EntityUid>();
            var shutters = new List<EntityCoordinates>();

            // Include non-physical markers. Defer changes until enumeration ends.
            var children = Transform(grid).ChildEnumerator;
            while (children.MoveNext(out var uid))
            {
                var pos = Transform(uid).LocalPosition;
                if (!(pos.X >= 265 && pos.X < 276 && pos.Y >= -93 && pos.Y < -85) &&
                    !(pos.X >= 309 && pos.X < 329 && pos.Y >= -108 && pos.Y < -87))
                    continue;

                var tile = ((int) MathF.Floor(pos.X), (int) MathF.Floor(pos.Y));
                switch (Prototype(uid)?.ID)
                {
                    case "LadderTopMetalRusted" when tile == (266, -91):
                        entrance = true;
                        break;
                    case "LadderBottomMetalRusted" when tile == (312, -90):
                        cellar = true;
                        break;
                    case "N14SpawnMobFeralGhoulRotter" when tile == (268, -91):
                    case "N14SpawnMobSuperMutantRanged" when tile == (269, -89):
                    case "N14SpawnMobNightkinElite" when tile == (325, -106):
                    case "N14SpawnMobNightkinVeteran" when tile is
                        (316, -95) or (323, -97) or (310, -97) or (325, -103) or (312, -101):
                    case "NCDecorFloorBarrelsToxicDuo1" when tile is
                        (267, -89) or (313, -97) or (314, -98) or (317, -96) or (311, -92) or (317, -91):
                    case "NCDecorFloorBarrelsToxicDuo2" when tile is (316, -90) or (312, -92):
                    case "NCDecorFloorBarrelToxic" when tile is (313, -98) or (314, -97) or (323, -98):
                    case "NCDecorFloorBarrelToxic1" when tile is (266, -92) or (316, -99):
                    case "NCDecorFloorBarrelToxic2" when tile is (311, -89) or (317, -92):
                    case "NCDecorFloorBarrelToxic3" when tile is (270, -91) or (317, -99):
                        remove.Add(uid);
                        break;
                    case "N14DoorBunker" when tile == (268, -87):
                    case "N14DoorBunkerGlass" when tile is (271, -90) or (318, -102) or (312, -99) or (318, -97):
                        doors.Add(uid);
                        break;
                    case "ShuttersWindow" when tile is (272, -93) or (273, -93) or (274, -93):
                    case "ShuttersWindowOpen" when tile is (272, -93) or (273, -93) or (274, -93):
                        shutters.Add(Transform(uid).Coordinates);
                        remove.Add(uid);
                        break;
                }
            }

            if (!entrance || !cellar)
                continue;

            foreach (var uid in remove)
                Del(uid);
            foreach (var coordinates in shutters)
                Spawn("OperatorBaseShutters", coordinates);
            foreach (var uid in doors)
                _readers.SetAccesses(uid, EnsureComp<AccessReaderComponent>(uid), ["OperatorGhost"]);

            // The gunsmith bench extends one tile east into the second cleared barrel tile.
            Spawn("RPGunsmithBench", new EntityCoordinates(grid, 316.5f, -98.5f));
            Spawn("N14CryoBunkerLadder", new EntityCoordinates(grid, 311.5f, -95.5f));

            Spawn("SpawnPointOperatorsWraith", new EntityCoordinates(grid, 325.5f, -102.5f));
            Spawn("SpawnPointOperatorsSpirit", new EntityCoordinates(grid, 325.5f, -103.5f));
            Spawn("SpawnPointOperatorsSpectre", new EntityCoordinates(grid, 325.5f, -104.5f));
            Spawn("SpawnPointOperatorsShade", new EntityCoordinates(grid, 325.5f, -105.5f));
            Spawn("SpawnPointOperatorsRevenant", new EntityCoordinates(grid, 325.5f, -106.5f));
            Spawn("SpawnPointOperatorsPhantom", new EntityCoordinates(grid, 324.5f, -102.5f));
            Spawn("SpawnPointOperatorsGhost", new EntityCoordinates(grid, 324.5f, -103.5f));
            return;
        }
    }
}
