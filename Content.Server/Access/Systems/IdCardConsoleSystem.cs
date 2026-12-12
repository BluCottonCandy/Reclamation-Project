using Content.Server.StationRecords.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Roles;
using Content.Shared.StationRecords;
using Content.Shared.StatusIcon;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using System.Linq;
using static Content.Shared.Access.Components.IdCardConsoleComponent;
using Content.Shared.Access;

namespace Content.Server.Access.Systems;

[UsedImplicitly]
public sealed class IdCardConsoleSystem : SharedIdCardConsoleSystem
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly StationRecordsSystem _record = default!;
    [Dependency] private readonly UserInterfaceSystem _userInterface = default!;
    [Dependency] private readonly AccessReaderSystem _accessReader = default!;
    [Dependency] private readonly AccessSystem _access = default!;
    [Dependency] private readonly IdCardSystem _idCard = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLogger = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<IdCardConsoleComponent, WriteToTargetIdMessage>(OnWriteToTargetIdMessage);

        // one day, maybe bound user interfaces can be shared too.
        SubscribeLocalEvent<IdCardConsoleComponent, ComponentStartup>(UpdateUserInterface);
        SubscribeLocalEvent<IdCardConsoleComponent, EntInsertedIntoContainerMessage>(UpdateUserInterface);
        SubscribeLocalEvent<IdCardConsoleComponent, EntRemovedFromContainerMessage>(UpdateUserInterface);
    }

    private void OnWriteToTargetIdMessage(EntityUid uid, IdCardConsoleComponent component, WriteToTargetIdMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        TryWriteToTargetId(uid, component, args, player);

        UpdateUserInterface(uid, component, args);
    }

    private void UpdateUserInterface(EntityUid uid, IdCardConsoleComponent component, EntityEventArgs args)
    {
        if (!component.Initialized)
            return;

        var privilegedIdName = string.Empty;
        List<ProtoId<AccessLevelPrototype>>? possibleAccess = null;
        if (component.PrivilegedIdSlot.Item is { Valid: true } item)
        {
            privilegedIdName = EntityManager.GetComponent<MetaDataComponent>(item).EntityName;
            possibleAccess = _accessReader.FindAccessTags(item).ToList();
        }

        IdCardConsoleBoundUserInterfaceState newState;
        // this could be prettier
        // #Reclamation Project - a saved bunker turns IDs into decorations by stripping IdCard/Access,
        // and one left in this slot crashed the whole room load. Treat it as "no card inserted".
        if (component.TargetIdSlot.Item is not { Valid: true } targetId
            || !TryComp<IdCardComponent>(targetId, out var targetIdComponent)
            || !TryComp<AccessComponent>(targetId, out var targetAccessComponent))
        {
            newState = new IdCardConsoleBoundUserInterfaceState(
                component.PrivilegedIdSlot.HasItem,
                PrivilegedIdIsAuthorized(uid, component),
                false,
                null,
                null,
                null,
                possibleAccess,
                string.Empty,
                privilegedIdName,
                string.Empty);
        }
        else
        {
            var jobProto = new ProtoId<AccessLevelPrototype>(string.Empty);
            if (TryComp<StationRecordKeyStorageComponent>(targetId, out var keyStorage)
                && keyStorage.Key is {} key
                && _record.TryGetRecord<GeneralStationRecord>(key, out var record))
            {
                jobProto = record.JobPrototype;
            }

            newState = new IdCardConsoleBoundUserInterfaceState(
                component.PrivilegedIdSlot.HasItem,
                PrivilegedIdIsAuthorized(uid, component),
                true,
                targetIdComponent.FullName,
                targetIdComponent.LocalizedJobTitle,
                targetAccessComponent.Tags.ToList(),
                possibleAccess,
                jobProto,
                privilegedIdName,
                Name(targetId),
                GetNetEntity(targetId));
        }

        _userInterface.SetUiState(uid, IdCardConsoleUiKey.Key, newState);
    }

    /// <summary>
    /// Called whenever an access button is pressed, adding or removing that access from the target ID card.
    /// Writes data passed from the UI into the ID stored in <see cref="IdCardConsoleComponent.TargetIdSlot"/>, if present.
    /// </summary>
    private void TryWriteToTargetId(EntityUid uid, IdCardConsoleComponent component, WriteToTargetIdMessage edit, EntityUid player)
    {
        if (component.TargetIdSlot.Item is not {} targetId || GetNetEntity(targetId) != edit.Target ||
            component.PrivilegedIdSlot.Item is not {} privilegedId || !PrivilegedIdIsAuthorized(uid, component) ||
            !HasComp<IdCardComponent>(targetId) || _access.TryGetTags(targetId) is not {} existing)
            return;

        var editable = _accessReader.FindAccessTags(privilegedId).Intersect(component.AccessLevels).ToHashSet();
        if (!editable.IsSupersetOf(edit.Grant) || !editable.IsSupersetOf(edit.Revoke) || edit.Grant.Intersect(edit.Revoke).Any())
            return;

        var tags = existing.ToHashSet();
        var added = edit.Grant.Distinct().Where(tag => !tags.Contains(tag)).ToList();
        var removed = edit.Revoke.Distinct().Where(tags.Contains).ToList();
        if (added.Count > 0 || removed.Count > 0)
        {
            tags.ExceptWith(removed);
            tags.UnionWith(added);
            _access.TrySetTags(targetId, tags);
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(player):player} modified {ToPrettyString(targetId):entity} access: added [{string.Join(", ", added)}], removed [{string.Join(", ", removed)}]");
        }

        var fullName = edit.FullName;
        var jobTitle = edit.JobTitle;
        if (fullName == null && jobTitle == null && edit.Job == null)
            return;

        if (fullName != null)
        {
            if (fullName.Length > MaxFullNameLength)
                fullName = fullName[..MaxFullNameLength];
            _idCard.TryChangeFullName(targetId, fullName, player: player);
        }
        if (jobTitle != null)
        {
            if (jobTitle.Length > MaxJobTitleLength)
                jobTitle = jobTitle[..MaxJobTitleLength];
            _idCard.TryChangeJobTitle(targetId, jobTitle, player: player);
        }
        JobPrototype? job = null;
        if (edit.Job is {} jobId && _prototype.TryIndex(jobId, out job) && _prototype.TryIndex(job.Icon, out var jobIcon))
        {
            _idCard.TryChangeJobIcon(targetId, jobIcon, player: player);
            _idCard.TryChangeJobDepartment(targetId, job);
        }

        UpdateStationRecord(targetId, fullName, jobTitle, job);
    }

    /// <summary>
    /// Returns true if there is an ID in <see cref="IdCardConsoleComponent.PrivilegedIdSlot"/> and said ID satisfies the requirements of <see cref="AccessReaderComponent"/>.
    /// </summary>
    /// <remarks>
    /// Other code relies on the fact this returns false if privileged Id is null. Don't break that invariant.
    /// </remarks>
    private bool PrivilegedIdIsAuthorized(EntityUid uid, IdCardConsoleComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return true;

        if (component.PrivilegedIdSlot.Item is not { } privilegedId)
            return false;

        if (!TryComp<AccessReaderComponent>(uid, out var reader))
            return true;

        return _accessReader.IsAllowed(privilegedId, uid, reader);
    }

    private void UpdateStationRecord(EntityUid targetId, string? newFullName, string? newJobTitle, JobPrototype? newJobProto)
    {
        if (!TryComp<StationRecordKeyStorageComponent>(targetId, out var keyStorage)
            || keyStorage.Key is not { } key
            || !_record.TryGetRecord<GeneralStationRecord>(key, out var record))
        {
            return;
        }

        if (newFullName != null)
            record.Name = newFullName;
        if (newJobTitle != null)
            record.JobTitle = newJobTitle;

        if (newJobProto != null)
        {
            record.JobPrototype = newJobProto.ID;
            record.JobIcon = newJobProto.Icon;
        }

        _record.Synchronize(key);
    }
}
