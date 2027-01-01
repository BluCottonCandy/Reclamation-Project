using System.Linq;
using Content.Server.Emp;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.PowerCell;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.StealthBoy;
using Content.Shared._ReclamationProject.Institute.Cloak;
using Content.Shared._ReclamationProject.Institute.Jammer;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Actions;
using Content.Shared.Administration.Logs;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.PowerCell.Components;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute.Cloak;

/// <summary>
/// #Reclamation Project - the invisibility chip in Institute tablets (user, 2026-12-29). Fully invisible, standing still or
/// moving, for 15 minutes on a medium power cell. Shooting or hitting somebody makes you flicker for a moment. It stops when
/// it is switched off, when the tablet leaves you, when the chip or the cell comes out, when the cell is empty, on an EMP
/// and on death. It is not a Stealth Boy, so it has none of the bad effects of one.
/// </summary>
public sealed class InstituteCloakSystem : EntitySystem
{
    [Dependency] private readonly ActionContainerSystem _actionContainer = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly BatterySystem _battery = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PowerCellSystem _cells = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly ToggleableClothingSystem _clothing = default!;

    private static readonly TimeSpan FlickerStep = TimeSpan.FromSeconds(0.15);
    private const float FlickerVisibility = 0.7f;
    private const int WarnSeconds = 60;
    private TimeSpan _nextStatus;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteCloakComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<InstituteCloakComponent, InstituteCloakActionEvent>(OnAction);
        SubscribeLocalEvent<InstituteCloakComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<InstituteCloakComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<InstituteCloakComponent, PowerCellChangedEvent>(OnCellChanged);
        SubscribeLocalEvent<InstituteCloakComponent, EmpPulseEvent>(OnEmp);
        SubscribeLocalEvent<InstituteCloakComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<InstituteCloakComponent, BoundUIOpenedEvent>(OnTabletOpened);
        SubscribeLocalEvent<InstituteCloakedComponent, SelfBeforeGunShotEvent>(OnShoot);
        SubscribeLocalEvent<InstituteCloakedComponent, MeleeAttackEvent>(OnMelee);
    }

    #region The button

    public bool HasChip(Entity<InstituteCloakComponent> ent)
        => ent.Comp.IntegratedSuit || _slots.TryGetSlot(ent, ent.Comp.Slot, out var slot) && slot.HasItem;

    private void OnGetActions(Entity<InstituteCloakComponent> ent, ref GetItemActionsEvent args)
    {
        // Outsiders get no button: the tablet may be made to look like a dog tag.
        if (ent.Comp.IntegratedSuit
            ? args.SlotFlags == SlotFlags.OUTERCLOTHING
            : HasChip(ent) && _tech.KnowsTech(args.User))
            args.AddAction(ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnInserted(Entity<InstituteCloakComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        // Already in somebody's hands or on them: they get the button right away.
        if (ent.Comp.IntegratedSuit || args.Container.ID != ent.Comp.Slot || Transform(ent).ParentUid is var user && (!HasComp<ActionsComponent>(user) || !_tech.KnowsTech(user)))
            return;
        if (_actionContainer.EnsureAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action))
            _actions.GrantActions(Transform(ent).ParentUid, new[] { ent.Comp.ActionEntity!.Value }, ent);
    }

    private void OnRemoved(Entity<InstituteCloakComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (ent.Comp.IntegratedSuit || args.Container.ID != ent.Comp.Slot)
            return;
        Stop(ent, "institute-cloak-no-chip");
        if (ent.Comp.ActionEntity is { } action && !TerminatingOrDeleted(ent))
            _actions.RemoveProvidedAction(Transform(ent).ParentUid, ent, action);
    }

    private void OnAction(Entity<InstituteCloakComponent> ent, ref InstituteCloakActionEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        if (TryComp<InstituteCloakedComponent>(args.Performer, out var active) && active.Tablet != ent.Owner)
            return;

        SetOn(ent, args.Performer, active == null);
    }

    #endregion

    /// <summary>Hides somebody, or shows them again. False if it can't: no chip, no power, or they are hidden some other way.</summary>
    public bool SetOn(Entity<InstituteCloakComponent> ent, EntityUid user, bool on)
    {
        if (TryComp<InstituteCloakedComponent>(user, out var cloaked) == on)
            return true;

        if (!on)
        {
            End((user, cloaked!), "institute-cloak-off");
            return true;
        }

        if (_mobs.IsDead(user))
            return false;

        if (ent.Comp.IntegratedSuit)
        {
            if (!SuitReady(ent.Owner, user))
            {
                _popup.PopupEntity(Loc.GetString("operator-cloak-helmet"), user, user);
                return false;
            }
        }
        else if (!HasChip(ent) || !_tech.KnowsTech(user) || Holder(ent) != user)
            return false;

        if (HasComp<StealthComponent>(user))
        {
            _popup.PopupEntity(Loc.GetString("institute-cloak-already"), user, user);
            return false;
        }

        if (!_cells.HasCharge(ent, ent.Comp.Watts, user: user))
            return false;

        cloaked = AddComp<InstituteCloakedComponent>(user);
        cloaked.Tablet = ent;
        cloaked.NextDrain = _timing.CurTime + TimeSpan.FromSeconds(1);
        var stealth = EnsureComp<StealthComponent>(user);
        _stealth.SetEnabled(user, true, stealth);
        _stealth.SetVisibility(user, -1f, stealth);
        _actions.SetToggled(ent.Comp.ActionEntity, true);
        // Only they hear it.
        _audio.PlayEntity(ent.Comp.Sound, user, user);
        _popup.PopupEntity(Loc.GetString("institute-cloak-on"), user, user);
        _adminLog.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(user):player} went invisible with the chip in {ToPrettyString(ent)}");
        return true;
    }

    /// <summary>Whoever this tablet hides is seen again.</summary>
    private void Stop(EntityUid tablet, string why)
    {
        var query = EntityQueryEnumerator<InstituteCloakedComponent>();
        while (query.MoveNext(out var user, out var comp))
        {
            if (comp.Tablet != tablet)
                continue;
            End((user, comp), why);
            return;
        }
    }

    private void End(Entity<InstituteCloakedComponent> user, string why)
    {
        var tablet = user.Comp.Tablet;
        RemComp<InstituteCloakedComponent>(user);
        // A Stealth Boy they used on top of it keeps going.
        if (!HasComp<StealthBoyActiveComponent>(user))
            RemComp<StealthComponent>(user);

        if (TryComp<InstituteCloakComponent>(tablet, out var comp))
        {
            _actions.SetToggled(comp.ActionEntity, false);
            _audio.PlayEntity(comp.Sound, user, user);
        }
        _popup.PopupEntity(Loc.GetString(why), user, user, why == "institute-cloak-off" ? PopupType.Small : PopupType.MediumCaution);
        _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(user):player} is no longer invisible from {ToPrettyString(tablet)}");
    }

    private bool SuitReady(EntityUid suit, EntityUid user)
        => Transform(suit).ParentUid == user &&
           _inventory.InSlotWithFlags(suit, SlotFlags.OUTERCLOTHING) &&
           _clothing.GetAttachedToggleStatus(suit) == ToggleableClothingAttachedStatus.AllToggled;

    /// <summary>Whoever carries this, however deep in their bags.</summary>
    private EntityUid Holder(EntityUid uid)
    {
        for (var at = Transform(uid).ParentUid; at.IsValid(); at = Transform(at).ParentUid)
        {
            if (HasComp<MobStateComponent>(at))
                return at;
        }
        return EntityUid.Invalid;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now >= _nextStatus)
        {
            _nextStatus = now + TimeSpan.FromSeconds(1);
            var tablets = EntityQueryEnumerator<InstituteCloakComponent>();
            while (tablets.MoveNext(out var tablet, out var tabletCloak))
                SendStatus((tablet, tabletCloak));
        }

        var query = EntityQueryEnumerator<InstituteCloakedComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(comp.Tablet) || !TryComp<InstituteCloakComponent>(comp.Tablet, out var cloak))
            {
                End((uid, comp), "institute-cloak-off");
                continue;
            }

            if (cloak.IntegratedSuit ? !SuitReady(comp.Tablet, uid) : Holder(comp.Tablet) != uid)
            {
                End((uid, comp), cloak.IntegratedSuit ? "institute-cloak-off" : "institute-cloak-no-tablet");
                continue;
            }

            if (!TryComp<StealthComponent>(uid, out var stealth) || _mobs.IsDead(uid))
            {
                End((uid, comp), "institute-cloak-off");
                continue;
            }

            Flicker((uid, comp), stealth, now);

            if (now < comp.NextDrain)
                continue;
            comp.NextDrain += TimeSpan.FromSeconds(1);
            if (!_cells.TryGetBatteryFromSlot(comp.Tablet, out var cell, out var battery) || !_battery.TryUseCharge(cell.Value, cloak.Watts, battery))
            {
                End((uid, comp), "institute-cloak-dead");
                continue;
            }

            if (comp.Warned || RemainingSeconds((comp.Tablet, cloak), cell.Value, battery.CurrentCharge) > WarnSeconds)
                continue;
            comp.Warned = true;
            _popup.PopupEntity(Loc.GetString("institute-cloak-low"), uid, uid, PopupType.MediumCaution);
        }
    }

    #region The tablet's "Stealth" tab

    private void OnTabletOpened(Entity<InstituteCloakComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (PdaUiKey.Key.Equals(args.UiKey))
            SendStatus(ent);
    }

    private float JammerWatts(EntityUid tablet)
        => TryComp<InstituteJammerComponent>(tablet, out var jammer) && jammer.On ? jammer.Settings[jammer.Setting].Watts : 0f;

    /// <summary>What the tab shows right now.</summary>
    public InstituteCloakStatusMessage Status(Entity<InstituteCloakComponent> ent)
    {
        var on = TryComp<InstituteCloakedComponent>(Holder(ent), out var cloaked) && cloaked.Tablet == ent.Owner;
        float? charge = null;
        var left = 0;
        if (_cells.TryGetBatteryFromSlot(ent, out var cell, out var battery))
        {
            charge = battery.MaxCharge > 0 ? battery.CurrentCharge / battery.MaxCharge : 0f;
            left = (int) RemainingSeconds(ent, cell.Value, battery.CurrentCharge);
        }
        return new InstituteCloakStatusMessage(HasChip(ent), on, charge, left, JammerWatts(ent) > 0);
    }

    /// <summary>Nobody but an Institute member with the tablet open is told: it may be made to look like a dog tag.</summary>
    private void SendStatus(Entity<InstituteCloakComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, PdaUiKey.Key))
            return;
        var status = Status(ent);
        foreach (var user in _ui.GetActors(ent.Owner, PdaUiKey.Key).ToArray())
        {
            if (_tech.KnowsTech(user))
                _ui.ServerSendUiMessage(ent.Owner, PdaUiKey.Key, status, user);
        }
    }

    #endregion

    #region Flickering

    private void OnShoot(Entity<InstituteCloakedComponent> ent, ref SelfBeforeGunShotEvent args) => StartFlicker(ent);

    private void OnMelee(Entity<InstituteCloakedComponent> ent, ref MeleeAttackEvent args) => StartFlicker(ent);

    private void StartFlicker(Entity<InstituteCloakedComponent> ent)
    {
        if (TryComp<InstituteCloakComponent>(ent.Comp.Tablet, out var cloak))
            ent.Comp.FlickerUntil = _timing.CurTime + cloak.FlickerTime;
    }

    private void Flicker(Entity<InstituteCloakedComponent> ent, StealthComponent stealth, TimeSpan now)
    {
        var flickering = now < ent.Comp.FlickerUntil;
        if (!flickering && !ent.Comp.Showing || flickering && now < ent.Comp.NextFlicker)
            return;

        ent.Comp.NextFlicker = now + FlickerStep;
        ent.Comp.Showing = flickering && !ent.Comp.Showing;
        _stealth.SetVisibility(ent, ent.Comp.Showing ? FlickerVisibility : -1f, stealth);
    }

    #endregion

    private void OnCellChanged(Entity<InstituteCloakComponent> ent, ref PowerCellChangedEvent args)
    {
        if (args.Ejected)
            Stop(ent, "institute-cloak-dead");
    }

    private void OnEmp(Entity<InstituteCloakComponent> ent, ref EmpPulseEvent args)
    {
        if (!HasChip(ent))
            return;
        args.Affected = true;
        Stop(ent, "institute-cloak-emp");
    }

    /// <summary>How long this much charge keeps somebody hidden. A signal jammer that is on drinks from the same cell.</summary>
    private float RemainingSeconds(Entity<InstituteCloakComponent> ent, EntityUid cell, float charge)
    {
        var drain = ent.Comp.Watts + JammerWatts(ent);
        if (ent.Comp.IntegratedSuit && TryComp<BatterySelfRechargerComponent>(cell, out var reactor) &&
            reactor.AutoRecharge && !reactor.AutoRechargePause)
            drain -= reactor.AutoRechargeRate;

        return drain > 0 ? charge / drain : 0;
    }

    private void OnExamined(Entity<InstituteCloakComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !HasChip(ent) || (!ent.Comp.IntegratedSuit && !_tech.KnowsTech(args.Examiner)))
            return;
        var seconds = _cells.TryGetBatteryFromSlot(ent, out var cell, out var battery)
            ? (int) RemainingSeconds(ent, cell.Value, battery.CurrentCharge)
            : 0;
        args.PushMarkup(Loc.GetString("institute-cloak-examine", ("minutes", seconds / 60), ("seconds", seconds % 60)));
    }
}
