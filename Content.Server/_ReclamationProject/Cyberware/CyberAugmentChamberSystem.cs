using Robust.Shared.Containers;
using System.Linq;
// #Reclamation Project - augments: the Augment chamber. Strap the patient in, put augments, implanters
// and Body Expanders in its storage, then right-click > "Open augment chamber": a window shows the patient's
// augment screen and what's in the chamber, with an Install button for each (or Install all). No infection risk.
// Each augment the patient has gets a Remove button too: it comes out loaded in its implanter, into the chamber
// (a broken one is lost). Body Expander doses can't be taken back out.
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Access.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Serialization;

namespace Content.Server._ReclamationProject.Cyberware;

[RegisterComponent]
public sealed partial class CyberAugmentChamberComponent : Component
{
    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(10);

    /// <summary>An install is running right now.</summary>
    [ViewVariables]
    public bool Working;
}

public sealed class CyberAugmentChamberSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedImplanterSystem _implanter = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _subdermal = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly Robust.Server.GameObjects.UserInterfaceSystem _ui = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.Medical.BioMonitor.BioMonitorSystem _bioMonitor = default!;
    [Dependency] private readonly CyberSurgerySystem _surgery = default!;
    [Dependency] private readonly Content.Shared.Storage.EntitySystems.SharedStorageSystem _storage = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberAugmentChamberComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<CyberAugmentChamberComponent, CyberChamberDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<CyberAugmentChamberComponent, CyberChamberInstallMessage>(OnInstallMessage);
        SubscribeLocalEvent<CyberAugmentChamberComponent, CyberChamberRemoveMessage>(OnRemoveMessage);
        SubscribeLocalEvent<CyberAugmentChamberComponent, BoundUIOpenedEvent>((uid, comp, _) => UpdateUi((uid, comp)));
        SubscribeLocalEvent<CyberAugmentChamberComponent, EntInsertedIntoContainerMessage>((uid, comp, _) => UpdateUi((uid, comp)));
        SubscribeLocalEvent<CyberAugmentChamberComponent, EntRemovedFromContainerMessage>((uid, comp, _) => UpdateUi((uid, comp)));
        SubscribeLocalEvent<CyberAugmentChamberComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<CyberAugmentChamberComponent, UnstrappedEvent>(OnUnstrapped);
    }

    private EntityUid? GetPatient(EntityUid chamber)
    {
        if (!TryComp<StrapComponent>(chamber, out var strap))
            return null;

        foreach (var buckled in strap.BuckledEntities)
            return buckled;

        return null;
    }

    private void OnVerbs(Entity<CyberAugmentChamberComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cyber-chamber-verb-open"),
            Priority = 2,
            Act = () =>
            {
                if (!_access.IsAllowed(user, ent))
                {
                    _popup.PopupEntity(Loc.GetString("cyber-chamber-no-access"), ent, user);
                    return;
                }

                _ui.OpenUi(ent.Owner, CyberChamberUiKey.Key, user);
            },
        });
    }

    private void OnStrapped(Entity<CyberAugmentChamberComponent> ent, ref StrappedEvent args) => UpdateUi(ent);

    private void OnUnstrapped(Entity<CyberAugmentChamberComponent> ent, ref UnstrappedEvent args) => UpdateUi(ent);

    private void OnInstallMessage(Entity<CyberAugmentChamberComponent> ent, ref CyberChamberInstallMessage args)
    {
        EntityUid? item = null;
        if (args.Item is { } net)
        {
            if (!TryGetEntity(net, out var picked)
                || !TryComp<StorageComponent>(ent, out var storage)
                || !storage.Container.Contains(picked.Value))
                return;
            item = picked;
        }

        TryStart(ent, args.Actor, item);
    }

    private void OnRemoveMessage(Entity<CyberAugmentChamberComponent> ent, ref CyberChamberRemoveMessage args)
    {
        if (!TryGetEntity(args.Augment, out var augment))
            return;

        TryStartRemove(ent, args.Actor, augment.Value);
    }

    /// <summary>Starts taking one augment out of the strapped-in patient.</summary>
    public void TryStartRemove(Entity<CyberAugmentChamberComponent> ent, EntityUid user, EntityUid augment)
    {
        if (!_access.IsAllowed(user, ent))
        {
            _popup.PopupEntity(Loc.GetString("cyber-chamber-no-access"), ent, user);
            return;
        }

        if (GetPatient(ent) is not { } patient)
        {
            _popup.PopupEntity(Loc.GetString("cyber-chamber-no-patient"), ent, user);
            return;
        }

        if (!HasAugment(patient, augment))
            return;

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.Delay, new CyberChamberDoAfterEvent { Remove = GetNetEntity(augment) }, ent, patient, ent)
        {
            BreakOnMove = true,
            NeedHand = false,
        };

        if (_doAfter.TryStartDoAfter(args))
        {
            ent.Comp.Working = true;
            UpdateUi(ent);
            _popup.PopupEntity(Loc.GetString("cyber-chamber-start-remove"), ent, PopupType.Medium);
        }
    }

    private bool HasAugment(EntityUid patient, EntityUid augment)
    {
        foreach (var (uid, _) in _cyber.GetAugments(patient))
        {
            if (uid == augment)
                return true;
        }

        return false;
    }

    private void FinishRemove(Entity<CyberAugmentChamberComponent> ent, EntityUid patient, EntityUid augment)
    {
        if (!HasAugment(patient, augment))
        {
            UpdateUi(ent);
            return;
        }

        var name = Name(augment);
        var implanter = _surgery.TakeOut(patient, augment, out var broken);
        // Back into the chamber; if it's full it stays on the floor.
        if (implanter is { } out1)
            _storage.Insert(ent, out1, out _, playSound: false);

        _popup.PopupEntity(Loc.GetString(broken ? "cyber-chamber-removed-broken" : "cyber-chamber-removed", ("name", name)), ent, PopupType.Medium);
        UpdateUi(ent);
    }

    /// <summary>Sends the window the patient's augment screen and the chamber's contents.</summary>
    public CyberChamberState BuildState(Entity<CyberAugmentChamberComponent> ent)
    {
        var state = new CyberChamberState { Working = ent.Comp.Working };
        var patient = GetPatient(ent);
        if (patient is { } p)
            state.Patient = _bioMonitor.BuildAugmentScreen(p);

        if (!TryComp<StorageComponent>(ent, out var storage))
            return state;

        foreach (var item in storage.Container.ContainedEntities)
        {
            if (!IsInstallable(item))
                continue;

            var entry = new CyberChamberItem
            {
                Item = GetNetEntity(item),
                Name = Name(item),
                Prototype = MetaData(item).EntityPrototype?.ID,
                CanInstall = patient != null,
            };

            if (patient is { } who && !CanInstall(who, item, out var reason))
            {
                entry.CanInstall = false;
                entry.Reason = Loc.GetString(reason);
            }

            state.Items.Add(entry);
        }

        return state;
    }

    private void UpdateUi(Entity<CyberAugmentChamberComponent> ent)
    {
        if (_ui.IsUiOpen(ent.Owner, CyberChamberUiKey.Key))
            _ui.SetUiState(ent.Owner, CyberChamberUiKey.Key, BuildState(ent));
    }

    private bool IsInstallable(EntityUid item)
    {
        return HasComp<CyberBodyExpanderComponent>(item)
            || HasComp<CyberAugmentComponent>(item)
            || TryComp<ImplanterComponent>(item, out var implanter)
               && implanter.ImplanterSlot.ContainerSlot?.ContainedEntity is { } inside
               && HasComp<SubdermalImplantComponent>(inside);
    }

    /// <summary>Would this item go into the patient right now? (Body Expanders are checked when they're used.)</summary>
    private bool CanInstall(EntityUid patient, EntityUid item, out LocId reason)
    {
        reason = default;
        var augment = item;
        if (TryComp<ImplanterComponent>(item, out var implanter))
        {
            if (implanter.ImplanterSlot.ContainerSlot?.ContainedEntity is not { } inside)
                return false;
            augment = inside;
        }

        if (!TryComp<CyberAugmentComponent>(augment, out var aug))
            return true;

        return _cyber.CanFit(patient, augment, aug, out reason);
    }

    /// <summary>Starts installing one picked item, or everything inside when <paramref name="item"/> is null.</summary>
    public void TryStart(Entity<CyberAugmentChamberComponent> ent, EntityUid user, EntityUid? item)
    {
        if (!_access.IsAllowed(user, ent))
        {
            _popup.PopupEntity(Loc.GetString("cyber-chamber-no-access"), ent, user);
            return;
        }

        if (GetPatient(ent) is not { } patient)
        {
            _popup.PopupEntity(Loc.GetString("cyber-chamber-no-patient"), ent, user);
            return;
        }

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.Delay, new CyberChamberDoAfterEvent { Picked = GetNetEntity(item) }, ent, patient, ent)
        // (the picked item rides on the event: an item inside the chamber's storage fails the do-after's range check as 'used')
        {
            BreakOnMove = true,
            NeedHand = false,
        };

        if (_doAfter.TryStartDoAfter(args))
        {
            ent.Comp.Working = true;
            UpdateUi(ent);
            _popup.PopupEntity(Loc.GetString("cyber-chamber-start"), ent, PopupType.Medium);
        }
    }

    private void OnDoAfter(Entity<CyberAugmentChamberComponent> ent, ref CyberChamberDoAfterEvent args)
    {
        ent.Comp.Working = false;
        if (args.Handled || args.Cancelled || args.Target is not { } patient)
        {
            UpdateUi(ent);
            return;
        }

        args.Handled = true;
        if (GetPatient(ent) != patient)
        {
            UpdateUi(ent);
            return;
        }

        if (GetEntity(args.Remove) is { } removing)
        {
            FinishRemove(ent, patient, removing);
            return;
        }

        if (!TryComp<StorageComponent>(ent, out var storage))
            return;

        // The picked item, or everything when "Install all" was used (Picked = null).
        var picked = GetEntity(args.Picked);
        if (picked is { } p && !storage.Container.Contains(p))
            return; // someone took it out meanwhile

        var installed = 0;
        var toInstall = picked is { } one ? new List<EntityUid> { one } : new List<EntityUid>(storage.Container.ContainedEntities);
        foreach (var item in toInstall)
        {
            if (HasComp<CyberBodyExpanderComponent>(item))
            {
                if (_cyber.TryAddExpanderDose(patient))
                {
                    QueueDel(item);
                    installed++;
                }

                continue;
            }

            // #Reclamation Project - a bare augment (not in an implanter) goes straight in, with the same fit checks.
            if (TryComp<CyberAugmentComponent>(item, out var bare) && TryComp<SubdermalImplantComponent>(item, out var bareImplant))
            {
                if (!_cyber.CanFit(patient, item, bare, out var reason))
                {
                    _popup.PopupEntity(Loc.GetString(reason), ent, args.User, PopupType.MediumCaution);
                    continue;
                }

                EnsureComp<CyberCleanInstallComponent>(item);
                // Take it out of the chamber's storage first: a straight container-to-container insert fails quietly.
                _containers.Remove(item, storage.Container, force: true);
                _subdermal.ForceImplant(patient, item, bareImplant);
                if (!_containers.IsEntityInContainer(item) || !HasComp<ImplantedComponent>(patient))
                    continue;

                installed++;
                continue;
            }

            if (!TryComp<ImplanterComponent>(item, out var implanter)
                || implanter.ImplanterSlot.ContainerSlot?.ContainedEntity is not { } implant)
                continue;

            EnsureComp<CyberCleanInstallComponent>(implant);
            _implanter.Implant(args.User, patient, item, implanter);
            if (implanter.ImplanterSlot.ContainerSlot?.ContainedEntity == implant)
            {
                // Didn't go in (slot full, unique...): keep it as it was.
                RemComp<CyberCleanInstallComponent>(implant);
                continue;
            }

            installed++;
        }

        _popup.PopupEntity(Loc.GetString("cyber-chamber-done", ("count", installed)), ent, PopupType.Medium);
        UpdateUi(ent);
    }
}
