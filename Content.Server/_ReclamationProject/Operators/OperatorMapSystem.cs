using Content.Server.Access.Components;
using Content.Server._ReclamationProject.Institute.Jammer;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Operators;
using Content.Shared.Access.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.PDA;
using Content.Shared.Roles.Jobs;
using Content.Shared.Tag;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.Operators;

[RegisterComponent]
public sealed partial class OperatorMapTagComponent : Component;

/// <summary>Only a carried Pip-Boy with the carrier's rank ID can receive or share an Operator position.</summary>
public sealed class OperatorMapSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly InstituteJammerSystem _jammer = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public void AppendBlips(EntityUid loader, EntityUid card, EntityUid viewer,
        WastelandMapBoundUserInterfaceState state, List<WastelandMapTrackedBlip> blips)
    {
        if (!TryCarrier(loader, card, out var owner) || owner != viewer)
            return;

        var map = Transform(viewer).MapID;
        var bounds = new Box2(state.BoundsLeft, state.BoundsBottom, state.BoundsRight, state.BoundsTop);
        // Query only issued dog tags, including those inside devices. Never scan every PDA or ID.
        var query = EntityQueryEnumerator<OperatorMapTagComponent, IdCardComponent, TransformComponent>();
        while (query.MoveNext(out var tag, out _, out var id, out var transform))
        {
            if (tag == card || transform.MapID != map ||
                !TryCarrier(transform.ParentUid, tag, out var carrier) || carrier == viewer)
                continue;

            var position = _transform.GetMapCoordinates(carrier).Position;
            if (!bounds.Contains(position))
                continue;

            var name = string.IsNullOrWhiteSpace(id.FullName) ? Name(carrier) : id.FullName;
            var label = string.IsNullOrWhiteSpace(id.LocalizedJobTitle) ? name : $"{name} ({id.LocalizedJobTitle})";
            blips.Add(new WastelandMapTrackedBlip(position.X, position.Y, label, WastelandMapTrackedBlipKind.Operator));
        }
    }

    private bool TryCarrier(EntityUid device, EntityUid card, out EntityUid carrier)
    {
        carrier = default;
        if (!TryComp<PdaComponent>(device, out var pda) || pda.ContainedId != card ||
            !_tags.HasTag(device, "MisfitsPipBoy") ||
            !TryComp<PresetIdCardComponent>(card, out var preset) || preset.JobName is not { } rank ||
            !OperatorJobs.Contains(rank.Id) || _jammer.Jammed(device))
            return false;

        var current = device;
        while (_containers.TryGetContainingContainer((current, null, null), out var container))
        {
            current = container.Owner;
            if (!HasComp<MindContainerComponent>(current))
                continue;

            carrier = current;
            return _minds.TryGetMind(current, out var mind, out _) &&
                   _jobs.MindTryGetJob(mind, out _, out var job) && job.ID == rank.Id;
        }

        return false;
    }
}
