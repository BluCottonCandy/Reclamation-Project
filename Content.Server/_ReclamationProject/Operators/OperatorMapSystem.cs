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

/// <summary>Only a verified Operator can see the locations of the other physical dog tags.</summary>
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
        // Follow the physical tag, even in storage or on the ground. Never identify its current holder.
        var query = EntityQueryEnumerator<OperatorMapTagComponent, IdCardComponent>();
        while (query.MoveNext(out var tag, out _, out var id))
        {
            if (tag == card || TerminatingOrDeleted(tag))
                continue;

            var point = _transform.GetMapCoordinates(tag);
            var position = point.Position;
            if (point.MapId != map || !bounds.Contains(position) || _jammer.Jammed(tag))
                continue;

            var name = string.IsNullOrWhiteSpace(id.FullName) ? Name(tag) : id.FullName;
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
