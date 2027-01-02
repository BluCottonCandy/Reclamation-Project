using System.Linq;
using Content.Shared.Access.Components;
using Content.Shared.Administration.Managers;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Prototypes;

namespace Content.Shared.Access.Systems;

/// <summary>Vendor authorization follows the current job, never a carried access item.</summary>
public sealed class VendorAccessSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _readers = default!;
    [Dependency] private readonly ISharedAdminManager _admins = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public bool IsAdmin(EntityUid user) => _admins.IsAdmin(user);

    private JobPrototype? GetJob(EntityUid user)
    {
        return _minds.TryGetMind(user, out var mind, out _) &&
               _jobs.MindTryGetJob(mind, out _, out var job) ? job : null;
    }

    public bool IsAllowed(EntityUid user, EntityUid vendor)
    {
        if (!TryComp<AccessReaderComponent>(vendor, out var reader) || !reader.Enabled)
            return true;

        if (!IsAdmin(user))
        {
            var tags = new HashSet<ProtoId<AccessLevelPrototype>>();
            if (GetJob(user) is { } job)
            {
                tags.UnionWith(job.Access);
                foreach (var group in job.AccessGroups)
                {
                    if (_prototypes.TryIndex(group, out var definition))
                        tags.UnionWith(definition.Tags);
                }
            }

            // Keep reader deny rules and multi-tag requirements, without card record keys.
            if (!_readers.IsAllowed(tags, [], vendor, reader))
                return false;
        }

        _readers.LogAccess((vendor, reader), user);
        return true;
    }

    // Equipment tiers are evaluated per listing. Avoid allocating a tag set for each one.
    public bool HasAnyJobAccess(EntityUid user, List<ProtoId<AccessLevelPrototype>> required)
    {
        if (GetJob(user) is not { } job)
            return false;

        if (job.Access.Any(required.Contains))
            return true;

        foreach (var group in job.AccessGroups)
        {
            if (_prototypes.TryIndex(group, out var definition) && definition.Tags.Overlaps(required))
                return true;
        }

        return false;
    }
}
