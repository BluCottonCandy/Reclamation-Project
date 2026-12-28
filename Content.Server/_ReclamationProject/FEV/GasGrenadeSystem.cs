using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared.Administration.Logs;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Database;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.FEV;

/// <summary>Whatever was poured into this grenade comes out as a cloud.</summary>
[RegisterComponent]
public sealed partial class GasGrenadeComponent : Component
{
    [DataField] public string Solution = "gas";
    [DataField] public float Duration = 10f;
    [DataField] public int SpreadAmount = 30;
    [DataField] public EntProtoId Smoke = "ReclamationInstituteSmoke";
}

/// <summary>#Reclamation Project - a grenade you fill yourself, made for the FEV decay strain (user, 2026-12-27).</summary>
public sealed class GasGrenadeSystem : EntitySystem
{
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SmokeSystem _smoke = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<GasGrenadeComponent, TriggerEvent>(OnTrigger);
    }

    private void OnTrigger(Entity<GasGrenadeComponent> ent, ref TriggerEvent args)
    {
        // The map position, so it also works from inside a bag, a letter or a parcel.
        var at = _transform.GetMapCoordinates(ent);
        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out var holder, out var solution) || solution.Volume <= 0
            || !_map.TryFindGridAt(at, out var gridUid, out var grid))
            return;

        var coords = _map.MapToGrid(gridUid, at);
        if (!_map.TryGetTileRef(gridUid, grid, coords, out var tile) || tile.Tile.IsEmpty)
            return;

        _log.Add(LogType.ChemicalReaction, LogImpact.High,
            $"{ToPrettyString(ent):grenade} set off by {ToPrettyString(args.User):user} let out {SharedSolutionContainerSystem.ToPrettyString(solution)} as gas at {at}");
        var gas = _solutions.SplitSolution(holder.Value, solution.Volume);
        var cloud = Spawn(ent.Comp.Smoke, coords.SnapToGrid());
        _smoke.StartSmoke(cloud, gas, ent.Comp.Duration, ent.Comp.SpreadAmount);
        args.Handled = true;
    }
}
