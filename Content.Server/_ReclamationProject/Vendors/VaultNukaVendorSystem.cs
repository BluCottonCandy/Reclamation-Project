using Content.Server.GameTicking;
using Content.Server._MultiZ.Core;
using Content.Shared._MultiZ.Core.Components;
using Content.Shared.VendingMachines;
using Robust.Server.GameObjects;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.Vendors;

/// <summary>Upgrade only working Nuka-Cola dispensers on the Wendover vault level.</summary>
public sealed class VaultNukaVendorSystem : EntitySystem
{
    [Dependency] private readonly MapSystem _maps = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded, after: [typeof(MZSystem)]);
    }

    private void OnMapLoaded(PostGameMapLoad ev)
    {
        if (ev.GameMap.ID != "ReclamationWendover"
            || ev.GameMap.MapsBelow.Count == 0
            || ev.GameMap.MapsBelow[0].ToString() != "/Maps/Reclamation/Wendover-vault-edit.yml"
            || !TryComp<MZMapComponent>(_maps.GetMap(ev.Map), out var surface)
            || surface.MapBelow is not { } vault)
            return;

        var replacements = new List<(EntityUid Machine, EntityCoordinates Position, Angle Rotation)>();
        var query = AllEntityQuery<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.MapUid != vault ||
                MetaData(uid).EntityPrototype?.ID is not ("N14VendingMachineNukaCola" or "N14VendingMachineNukaColaGenerous"))
                continue;

            replacements.Add((uid, transform.Coordinates, transform.LocalRotation));
        }

        foreach (var (machine, position, rotation) in replacements)
        {
            var vendor = SpawnAttachedTo("ReclamationVaultNukaVendor", position);
            _transform.SetLocalRotation(vendor, rotation);
            QueueDel(machine);
        }
    }
}
