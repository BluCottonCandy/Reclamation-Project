using System.Numerics;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared.Buckle.Components;
using Content.Shared.Light.Components;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class SettlementCabinKitComponent : Component;

[RegisterComponent]
public sealed partial class SettlementCabinComponent : Component
{
    [DataField] public EntProtoId Wall = "MilitiaCabinWall";
    [DataField] public EntProtoId Bed = "MilitiaCabinBed";
    [DataField] public Dictionary<EntityUid, Vector2i> Pieces = new();
}

public sealed class SettlementCabinSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    // Interior offsets relative to the front door, which always faces south.
    private static readonly Vector2i[] Interior = [new(0, 1), new(1, 1), new(0, 2), new(1, 2)];

    private static bool IsWall(Vector2i offset) => offset.X is -1 or 2 || offset.Y is 0 or 3;

    private static IEnumerable<Vector2i> Footprint()
    {
        for (var y = 0; y < 4; y++)
        for (var x = -1; x <= 2; x++)
            yield return new Vector2i(x, y);
    }

    public override void Initialize()
    {
        SubscribeLocalEvent<SettlementCabinKitComponent, FieldPlacementAttemptEvent>(OnPlace);
        SubscribeLocalEvent<SettlementCabinComponent, FieldPlacementAttemptEvent>(OnFoldAttempt);
        SubscribeLocalEvent<SettlementCabinComponent, MapInitEvent>(OnBuild);
        SubscribeLocalEvent<SettlementCabinComponent, FieldModuleChangedFormEvent>(OnFold);
        SubscribeLocalEvent<SettlementCabinComponent, EntityTerminatingEvent>(OnRemoved);
    }

    private bool GetGrid(EntityUid uid, out Entity<MapGridComponent> grid, out Vector2i door)
    {
        grid = default;
        door = default;
        var xform = Transform(uid);
        if (xform.GridUid is not {} id || !TryComp<MapGridComponent>(id, out var comp))
            return false;
        grid = (id, comp);
        door = _maps.TileIndicesFor(id, comp, xform.Coordinates);
        return true;
    }

    private void OnPlace(EntityUid kit, SettlementCabinKitComponent component, FieldPlacementAttemptEvent args)
    {
        args.Popup = "mm-cabin-clearance";
        if (GetGrid(args.User, out var grid, out var builderTile) && Transform(kit).GridUid == grid.Owner)
        {
            foreach (var interior in Interior)
            {
                var door = builderTile - interior;
                if (!HasRoom(grid, door, kit, args.User))
                    continue;

                args.DeploymentTile = door;
                return;
            }
        }
        args.Cancel();
    }

    private bool HasRoom(Entity<MapGridComponent> grid, Vector2i door, EntityUid kit, EntityUid builder)
    {
        foreach (var offset in Footprint())
        {
            var tile = _maps.GetTileRef(grid.Owner, grid.Comp, door + offset);
            if (tile.Tile.IsEmpty)
                return false;
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(tile, -0.01f, LookupFlags.Uncontained))
            {
                if (uid == kit || uid == builder && !IsWall(offset))
                    continue;
                if (HasComp<MobStateComponent>(uid) || HasComp<StrapComponent>(uid) ||
                    TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide && (body.Hard || Transform(uid).Anchored))
                    return false;
            }
        }
        return true;
    }

    private Vector2i ChooseBed(Entity<MapGridComponent> grid, Vector2i door)
    {
        // Map-placed empty cabins use the northeast corner. A deployment puts the cot farthest from its occupant.
        foreach (var offset in Interior)
        {
            var tile = _maps.GetTileRef(grid.Owner, grid.Comp, door + offset);
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(tile, 0f, LookupFlags.Dynamic))
            {
                if (!HasComp<MobStateComponent>(uid))
                    continue;
                var occupant = _maps.LocalToGrid(grid.Owner, grid.Comp, Transform(uid).Coordinates);
                return Interior.MaxBy(corner => Vector2.DistanceSquared(occupant,
                    _maps.GridTileToLocal(grid.Owner, grid.Comp, door + corner).Position));
            }
        }
        return new Vector2i(1, 2);
    }

    private void OnBuild(EntityUid cabin, SettlementCabinComponent component, MapInitEvent args)
    {
        if (component.Pieces.Count != 0 || !GetGrid(cabin, out var grid, out var door))
            return;
        var bed = ChooseBed(grid, door);
        EnsureComp<RoofComponent>(grid);
        foreach (var offset in Footprint())
        {
            if (offset == Vector2i.Zero)
                continue;
            var edge = IsWall(offset);
            var pos = _maps.GridTileToLocal(grid.Owner, grid.Comp, door + offset);
            component.Pieces.Add(Spawn(edge ? component.Wall : "MilitiaCabinRoof", pos), offset);
            if (offset == bed)
                component.Pieces.Add(Spawn(component.Bed, pos), offset);
        }
    }

    private void OnFoldAttempt(EntityUid cabin, SettlementCabinComponent component, FieldPlacementAttemptEvent args)
    {
        if (!GetGrid(cabin, out var grid, out var door) || component.Pieces.Count == 0 ||
            component.Pieces.Any(part => !Exists(part.Key) || TerminatingOrDeleted(part.Key) ||
                !Transform(part.Key).Anchored || Transform(part.Key).GridUid != grid.Owner ||
                _maps.TileIndicesFor(grid.Owner, grid.Comp, Transform(part.Key).Coordinates) != door + part.Value ||
                TryComp<StrapComponent>(part.Key, out var bed) && bed.BuckledEntities.Count > 0) ||
            Footprint().Any(offset => _lookup.GetLocalEntitiesIntersecting(
                _maps.GetTileRef(grid.Owner, grid.Comp, door + offset), -0.04f).Any(uid => HasComp<MobStateComponent>(uid))))
        {
            args.Popup = "mm-cabin-fold";
            args.Cancel();
        }
    }

    private void OnFold(Entity<SettlementCabinComponent> cabin, ref FieldModuleChangedFormEvent args)
    {
        foreach (var part in cabin.Comp.Pieces.Keys)
            QueueDel(part);
        cabin.Comp.Pieces.Clear();
    }

    private void OnRemoved(Entity<SettlementCabinComponent> cabin, ref EntityTerminatingEvent args)
    {
        // If the entrance is destroyed, leave the physical furniture and walls in the world.
        foreach (var part in cabin.Comp.Pieces.Keys)
        {
            if (HasComp<IsRoofComponent>(part) && !TerminatingOrDeleted(part) && !HasComp<PhysicsComponent>(part))
                QueueDel(part);
        }
    }
}
