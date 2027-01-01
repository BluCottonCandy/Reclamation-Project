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

    // #Reclamation Project - the craftable augment table uses this same component with these set:
    /// <summary>False = the craftable augment table: its own words, Pip-Boy green window.</summary>
    [DataField]
    public bool Institute = true;

    /// <summary>Chance each augment fitted here gets infected (0 = always clean, like the Institute chamber).</summary>
    [DataField]
    public float InfectionChance;

    /// <summary>False = Normal augments only, both fitting and removing.</summary>
    [DataField]
    public bool AllowAdvanced = true;

    /// <summary>Fitting augments with it needs the Cyberneticist trait (taking normal ones out doesn't).</summary>
    [DataField]
    public bool RequireTrait;

    /// <summary>False = the patient can't work it on themselves; someone else has to.</summary>
    [DataField]
    public bool AllowSelf = true;
}

public sealed class CyberAugmentChamberSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedImplanterSystem _implanter = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _subdermal = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly Robust.Server.GameObjects.UserInterfaceSystem _ui = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.Medical.BioMonitor.BioMonitorSystem _bioMonitor = default!;
    [Dependency] private readonly CyberSurgerySystem _surgery = default!;
    [Dependency] private readonly Content.Shared.Storage.EntitySystems.SharedStorageSystem _storage = default!;
    [Dependency] private readonly CyberInfectionSystem _infection = default!;
    [Dependency] private readonly Robust.Shared.Random.IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberAugmentChamberComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        // #Reclamation Project - right-click the patient lying on it > "Install augments".
        SubscribeLocalEvent<BuckleComponent, GetVerbsEvent<AlternativeVerb>>(OnPatientVerbs);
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
            Text = Msg(ent, "verb-open"),
            Priority = 2,
            Act = () =>
            {
                if (!CanOperate(ent, user))
                    return;

                _ui.OpenUi(ent.Owner, CyberChamberUiKey.Key, user);
            },
        });
    }

    private void OnPatientVerbs(Entity<BuckleComponent> patient, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.User == patient.Owner
            || patient.Comp.BuckledTo is not { } strap
            || !TryComp<CyberAugmentChamberComponent>(strap, out var comp))
            return;

        var user = args.User;
        var ent = (strap, comp);
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cyber-chamber-verb-install"),
            Priority = 2,
            Act = () =>
            {
                if (!CanOperate(ent, user))
                    return;

                _ui.OpenUi(strap, CyberChamberUiKey.Key, user);
            },
        });
    }

    /// <summary>#Reclamation Project - the chamber's words, or the augment table's ("cyber-table-...").</summary>
    private string Msg(Entity<CyberAugmentChamberComponent> ent, string key, params (string, object)[] args)
    {
        return Loc.GetString((ent.Comp.Institute ? "cyber-chamber-" : "cyber-table-") + key, args);
    }

    /// <summary>Access for the Institute chamber; the Cyberneticist trait to fit augments on the augment table.</summary>
    private bool CanOperate(Entity<CyberAugmentChamberComponent> ent, EntityUid user, bool installing = false)
    {
        if (!_access.IsAllowed(user, ent))
        {
            _popup.PopupEntity(Loc.GetString("cyber-chamber-no-access"), ent, user);
            return false;
        }

        if (installing && ent.Comp.RequireTrait && !HasComp<CyberneticistComponent>(user))
        {
            _popup.PopupEntity(Loc.GetString("cyber-table-no-trait"), ent, user);
            return false;
        }

        // #Reclamation Project - on the augment table someone else has to do it.
        if (!ent.Comp.AllowSelf && GetPatient(ent) == user)
        {
            _popup.PopupEntity(Loc.GetString("cyber-table-not-yourself"), ent, user);
            return false;
        }

        return true;
    }

    private bool IsAdvanced(EntityUid augment)
    {
        return TryComp<CyberAugmentComponent>(augment, out var aug) && aug.Tier == CyberTier.Advanced;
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
        if (!CanOperate(ent, user))
            return;

        if (GetPatient(ent) is not { } patient)
        {
            _popup.PopupEntity(Msg(ent, "no-patient"), ent, user);
            return;
        }

        if (!HasAugment(patient, augment))
            return;

        if (!ent.Comp.AllowAdvanced && IsAdvanced(augment))
        {
            _popup.PopupEntity(Loc.GetString("cyber-table-no-advanced"), ent, user);
            return;
        }

        // #Reclamation Project - a borrowed ID gets you to the controls, but doesn't teach you how to do this.
        if (!_surgery.MayRemove(user, augment))
        {
            _popup.PopupEntity(Loc.GetString("cyber-remove-no-trait"), ent, user);
            return;
        }

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.Delay, new CyberChamberDoAfterEvent { Remove = GetNetEntity(augment) }, ent, patient, ent)
        {
            BreakOnMove = true,
            NeedHand = false,
        };

        if (_doAfter.TryStartDoAfter(args))
        {
            ent.Comp.Working = true;
            UpdateUi(ent);
            _popup.PopupEntity(Msg(ent, "start-remove"), ent, PopupType.Medium);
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

    private void FinishRemove(Entity<CyberAugmentChamberComponent> ent, EntityUid user, EntityUid patient, EntityUid augment)
    {
        if (!HasAugment(patient, augment))
        {
            UpdateUi(ent);
            return;
        }

        var name = Name(augment);
        var implanter = _surgery.TakeOut(patient, augment, out var broken);
        _surgery.Botch(patient, user);
        // Back into the chamber; if it's full it stays on the floor.
        if (implanter is { } out1)
            _storage.Insert(ent, out1, out _, playSound: false);

        _popup.PopupEntity(Msg(ent, broken ? "removed-broken" : "removed", ("name", name)), ent, PopupType.Medium);
        UpdateUi(ent);
    }

    /// <summary>Sends the window the patient's augment screen and the chamber's contents.</summary>
    public CyberChamberState BuildState(Entity<CyberAugmentChamberComponent> ent)
    {
        var state = new CyberChamberState { Working = ent.Comp.Working, Institute = ent.Comp.Institute };
        var patient = GetPatient(ent);
        if (patient is { } p)
            state.Patient = _bioMonitor.BuildAugmentScreen(p, outsiders: !ent.Comp.Institute);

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

            // #Reclamation Project - whoever works the wasteland table can't tell what an advanced augment is.
            if (!ent.Comp.Institute && HasComp<Content.Shared._ReclamationProject.Institute.Tech.InstituteTechComponent>(item))
                (entry.Name, entry.Prototype) = ("???", null);

            if (patient is { } who && !CanInstall(ent, who, item, out var reason))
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
    private bool CanInstall(Entity<CyberAugmentChamberComponent> ent, EntityUid patient, EntityUid item, out LocId reason)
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

        if (!ent.Comp.AllowAdvanced && aug.Tier == CyberTier.Advanced)
        {
            reason = "cyber-table-no-advanced";
            return false;
        }

        return _cyber.CanFit(patient, augment, aug, out reason);
    }

    /// <summary>Starts installing one picked item, or everything inside when <paramref name="item"/> is null.</summary>
    public void TryStart(Entity<CyberAugmentChamberComponent> ent, EntityUid user, EntityUid? item)
    {
        if (!CanOperate(ent, user, installing: true))
            return;

        if (GetPatient(ent) is not { } patient)
        {
            _popup.PopupEntity(Msg(ent, "no-patient"), ent, user);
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
            _popup.PopupEntity(Msg(ent, "start"), ent, PopupType.Medium);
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
            FinishRemove(ent, args.User, patient, removing);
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
                    RollInfection(ent, patient);
                }

                continue;
            }

            // #Reclamation Project - the augment table only handles Normal augments.
            if (!CanInstall(ent, patient, item, out var tableReason) && tableReason == "cyber-table-no-advanced")
            {
                _popup.PopupEntity(Loc.GetString(tableReason), ent, args.User, PopupType.MediumCaution);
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
                if (!_subdermal.ForceImplant(patient, item, bareImplant))
                {
                    RemComp<CyberCleanInstallComponent>(item);
                    continue;
                }

                installed++;
                RollInfection(ent, patient);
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
            RollInfection(ent, patient);
        }

        _popup.PopupEntity(Msg(ent, "done", ("count", installed)), ent, PopupType.Medium);
        UpdateUi(ent);
    }

    /// <summary>#Reclamation Project - the augment table isn't perfectly clean: a small chance per augment.</summary>
    private void RollInfection(Entity<CyberAugmentChamberComponent> ent, EntityUid patient)
    {
        if (ent.Comp.InfectionChance > 0 && Robust.Shared.Random.RandomExtensions.Prob(_random, ent.Comp.InfectionChance))
            _infection.Infect(patient);
    }
}
