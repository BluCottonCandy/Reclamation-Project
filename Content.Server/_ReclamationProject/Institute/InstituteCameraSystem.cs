// #Reclamation Project - Institute cameras (user, 2026-12-27): they can hide themselves, and an Institute member can
// splice somebody else's camera into Overwatch with a multitool. Only the Institute can do either.
using Content.Server.SurveillanceCamera;
using Content.Shared._ReclamationProject.Institute;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute;

/// <summary>#Reclamation Project - goes on a wall, turned to fit it (user, 2026-12-28).</summary>
[RegisterComponent]
public sealed partial class InstituteCameraMountComponent : Component
{
    [DataField(required: true)] public EntProtoId Prototype;
    [DataField] public TimeSpan Delay = TimeSpan.FromSeconds(3);
}

public sealed class InstituteCameraSystem : EntitySystem
{
    /// <summary>How visible a hidden camera is. -1 is gone, 1 is plain to see.</summary>
    public const float Hidden = -0.85f;

    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedPointLightSystem _lights = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<InstituteWatchedComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<SurveillanceCameraComponent, InteractUsingEvent>(OnSplice);
        SubscribeLocalEvent<SurveillanceCameraComponent, CameraSpliceDoAfterEvent>(OnSpliced);
        SubscribeLocalEvent<InstituteCameraMountComponent, AfterInteractEvent>(OnMount);
        SubscribeLocalEvent<InstituteCameraMountComponent, CameraMountDoAfterEvent>(OnMounted);
    }

    private void OnMount(Entity<InstituteCameraMountComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || _transform.GetGrid(args.ClickLocation) is not { } gridUid
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        args.Handled = true;
        if (!TryFindSpot((gridUid, grid), args.ClickLocation, Transform(args.User).Coordinates, out var tile, out var side))
        {
            _popup.PopupEntity(Loc.GetString("institute-camera-no-wall"), args.User, args.User);
            return;
        }

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, ent.Comp.Delay,
            new CameraMountDoAfterEvent(GetNetEntity(gridUid), tile, side), ent, null, ent)
        {
            BreakOnMove = true,
            NeedHand = true,
        });
    }

    private void OnMounted(Entity<InstituteCameraMountComponent> ent, ref CameraMountDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryGetEntity(args.Grid, out var gridUid) || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;
        args.Handled = true;

        // The wall may have come down meanwhile, or somebody built one on the spot.
        if (!Fits((gridUid.Value, grid), args.Tile, args.Side))
        {
            _popup.PopupEntity(Loc.GetString("institute-camera-no-wall"), args.User, args.User);
            return;
        }

        var camera = Spawn(ent.Comp.Prototype, _map.GridTileToLocal(gridUid.Value, grid, args.Tile));
        _transform.SetLocalRotation(camera, args.Side.ToAngle());
        QueueDel(ent);
    }

    /// <summary>
    /// Where a camera goes for a click on a wall, or on the floor beside one. Like every camera it sits on the floor tile
    /// and is turned to the wall, because that is the edge of the tile its sprite is drawn on.
    /// </summary>
    public bool TryFindSpot(Entity<MapGridComponent> grid, EntityCoordinates click, EntityCoordinates user, out Vector2i tile, out Direction side)
    {
        tile = _map.TileIndicesFor(grid, grid.Comp, click);
        side = Direction.South;
        var onWall = IsWall(grid, tile);
        // On a wall it goes on the side the user is on. On the floor, on the wall nearest to the click.
        var near = _map.WorldToLocal(grid, grid.Comp, _transform.ToMapCoordinates(onWall ? user : click).Position);
        var clicked = tile;
        var best = float.MaxValue;
        foreach (var direction in new[] { Direction.South, Direction.East, Direction.North, Direction.West })
        {
            var floor = onWall ? clicked - direction.ToIntVec() : clicked;
            if (!Fits(grid, floor, direction))
                continue;
            var next = onWall ? floor : clicked + direction.ToIntVec();
            var distance = (_map.GridTileToLocal(grid, grid.Comp, next).Position - near).LengthSquared();
            if (distance >= best)
                continue;
            best = distance;
            tile = floor;
            side = direction;
        }

        return best < float.MaxValue;
    }

    private bool Fits(Entity<MapGridComponent> grid, Vector2i floor, Direction side)
        => _map.TryGetTileRef(grid, grid.Comp, floor, out var tile) && !tile.Tile.IsEmpty
           && !IsWall(grid, floor) && IsWall(grid, floor + side.ToIntVec());

    /// <summary>Walls, windows and rocks. Not doors: they open.</summary>
    private bool IsWall(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, grid.Comp, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (TryComp<PhysicsComponent>(uid, out var body) && body is { CanCollide: true, Hard: true }
                && (body.CollisionLayer & (int) CollisionGroup.Impassable) != 0 && !HasComp<DoorComponent>(uid))
                return true;
        }

        return false;
    }

    /// <summary>Hide it or show it again. Outsiders cannot work the thing at all.</summary>
    private void OnVerbs(Entity<InstituteWatchedComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || ent.Comp.Kind != InstituteWatchKind.Camera
            || !_tech.KnowsTech(args.User) || !HasComp<StealthComponent>(ent))
            return;

        var user = args.User;
        var hiding = IsHidden(ent.Owner);
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(hiding ? "institute-camera-show" : "institute-camera-hide"),
            Priority = 4,
            Act = () => SetHidden(ent.Owner, !hiding, user),
        });
    }

    public bool IsHidden(EntityUid uid)
        => TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled;

    /// <summary>One of the Institute's own cameras, which can cloak. A spliced one is somebody else's and cannot.</summary>
    public bool CanHide(EntityUid uid)
        => TryComp<InstituteWatchedComponent>(uid, out var watched) && watched.Kind == InstituteWatchKind.Camera && HasComp<StealthComponent>(uid);

    public void SetHidden(EntityUid uid, bool hidden, EntityUid? user = null)
    {
        if (!TryComp<StealthComponent>(uid, out var stealth))
            return;

        _stealth.SetVisibility(uid, hidden ? Hidden : 1f, stealth);
        _stealth.SetEnabled(uid, hidden, stealth);
        _lights.SetEnabled(uid, !hidden); // its glow would give it away
        if (user != null)
            _popup.PopupEntity(Loc.GetString(hidden ? "institute-camera-hidden" : "institute-camera-shown"), uid, user.Value);
    }

    /// <summary>A multitool on anybody else's camera splices it into Overwatch.</summary>
    private void OnSplice(Entity<SurveillanceCameraComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || HasComp<InstituteWatchedComponent>(ent) || !HasComp<ToolComponent>(args.Used)
            || !_tech.KnowsTech(args.User))
            return;

        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 8f,
            new CameraSpliceDoAfterEvent(), ent, ent, args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });

        if (args.Handled)
            _popup.PopupEntity(Loc.GetString("institute-camera-splicing"), ent, args.User);
    }

    private void OnSpliced(Entity<SurveillanceCameraComponent> ent, ref CameraSpliceDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || HasComp<InstituteWatchedComponent>(ent))
            return;
        args.Handled = true;

        EnsureComp<EyeComponent>(ent);
        var watched = EnsureComp<InstituteWatchedComponent>(ent);
        watched.Kind = InstituteWatchKind.Camera;
        watched.Spliced = true;
        Dirty(ent.Owner, watched);

        _popup.PopupEntity(Loc.GetString("institute-camera-spliced"), ent, args.User);
        _log.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} spliced {ToPrettyString(ent.Owner):camera} into Institute Overwatch");
    }
}
