// #Reclamation Project - close combat, the Grapple button (user, 2026-12-25). It does the move that fits right now and its
// name says which one:
//   someone holds you                 = reversal (Director), any time: now you hold them;
//   within 2 seconds of a catch       = arm bar, or leg sweep if you picked a leg. Pressed fast enough, the limb snaps at once;
//   you hold them by an arm           = arm bar (breaks it);      by a leg   = leg sweep;
//   by the head                       = choke out (Director);     by the chest = throw down (Director);
//   you pull someone who's down       = pin (Director), press again to let go;
//   you pull someone standing         = hold them by the body part you picked.
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.CloseCombat;

public sealed partial class CloseCombatSystem
{
    public static readonly TimeSpan SweepDown = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PinEscapeTime = TimeSpan.FromSeconds(10);
    public const float PinRange = 1.3f;

    [Dependency] private readonly PullingSystem _pulling = default!;

    private static readonly SpriteSpecifier GrabIcon =
        new SpriteSpecifier.Rsi(new ResPath("Objects/Misc/handcuffs.rsi"), "handcuff");
    private static readonly SpriteSpecifier ArmIcon = Part("arm");
    private static readonly SpriteSpecifier LegIcon = Part("leg");
    private static readonly SpriteSpecifier HeadIcon = Part("head");
    private static readonly SpriteSpecifier ChestIcon = Part("chest");

    private static SpriteSpecifier Part(string state) => new SpriteSpecifier.Rsi(new ResPath("_ReclamationProject/Interface/Actions/closecombat.rsi"), state);

    private void InitializeGrapple()
    {
        SubscribeLocalEvent<CloseCombatComponent, CloseCombatGrappleEvent>(OnGrapple);
        SubscribeLocalEvent<HostageButtonsComponent, HostageSweepActionEvent>(OnSweepButton);
        SubscribeLocalEvent<GroundPinnedComponent, MoveInputEvent>(OnPinnedMove);
        SubscribeLocalEvent<GroundPinnedComponent, UpdateCanMoveEvent>((_, _, args) => args.Cancel());
        SubscribeLocalEvent<GroundPinningComponent, UpdateCanMoveEvent>((_, _, args) => args.Cancel());
        SubscribeLocalEvent<GroundPinnedComponent, GroundPinEscapeDoAfterEvent>(OnPinEscaped);
        SubscribeLocalEvent<GroundPinnedComponent, ComponentShutdown>((uid, _, _) => RefreshMove(uid));
        SubscribeLocalEvent<GroundPinningComponent, ComponentShutdown>((uid, _, _) => RefreshMove(uid));
    }

    private void RefreshMove(EntityUid uid)
    {
        if (!TerminatingOrDeleted(uid))
            _blocker.UpdateCanMove(uid);
    }

    /// <summary>What Grapple would do now, and to whom.</summary>
    public GrappleMove MoveFor(Entity<CloseCombatComponent> ent, out EntityUid target)
    {
        target = default;
        var comp = ent.Comp;
        if (!_mobState.IsAlive(ent) || HasComp<StunnedComponent>(ent))
            return GrappleMove.None;

        if (comp.Pinning is { } pinned)
        {
            target = pinned;
            return GrappleMove.PinRelease;
        }

        if (comp.Skill.Master && HeldBy(ent) is { } holder)
        {
            target = holder;
            return GrappleMove.Reversal;
        }

        if (HasComp<CyberHostageComponent>(ent) || HasComp<GroundPinnedComponent>(ent))
            return GrappleMove.None;

        if (TryComp<HostageHolderComponent>(ent, out var holding) && TryComp<CyberHostageComponent>(holding.Hostage, out var hold))
        {
            target = holding.Hostage;
            // A running suit shrugs off holds, so the Director goes for its fusion core instead (user, 2026-12-27).
            if (comp.Skill.Master && TooHeavy(target))
                return GrappleMove.CoreRip;
            if (IsArm(hold.Part))
                return hold.LimbBroken ? GrappleMove.None : GrappleMove.ArmBar;
            if (IsLeg(hold.Part))
                return GrappleMove.LegSweep;
            if (!comp.Skill.Master)
                return GrappleMove.None;
            return hold.Part == TargetBodyPart.Head ? GrappleMove.ChokeOut : GrappleMove.ThrowDown;
        }

        if (comp.Opening is { } opening && HasOpening(comp, opening) && !TerminatingOrDeleted(opening)
            && _mobState.IsAlive(opening) && InGrabRange(ent, opening))
        {
            target = opening;
            return IsLeg(PickedPart(ent)) ? GrappleMove.CounterLegSweep : GrappleMove.CounterArmBar;
        }

        if (_hostages.Pulling(ent) is { } pulled && HasComp<MobStateComponent>(pulled) && _mobState.IsAlive(pulled))
        {
            target = pulled;
            if (comp.Skill.Master && TooHeavy(pulled))
                return GrappleMove.CoreRip;
            if (comp.Skill.Master && _standing.IsDown(pulled))
                return GrappleMove.Pin;
            return GrappleMove.Hold;
        }

        return GrappleMove.None;
    }

    private TargetBodyPart PickedPart(EntityUid uid) => CompOrNull<TargetingComponent>(uid)?.Target ?? TargetBodyPart.Torso;

    private static bool IsLeg(TargetBodyPart part) =>
        part is TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;

    private static bool IsArm(TargetBodyPart part) =>
        part is TargetBodyPart.LeftArm or TargetBodyPart.RightArm or TargetBodyPart.LeftHand or TargetBodyPart.RightHand;

    private bool InGrabRange(EntityUid a, EntityUid b)
        => _transform.InRange(Transform(a).Coordinates, Transform(b).Coordinates, 2f);

    /// <summary>Who has you: a hostage taker, someone pinning you, or someone pulling you along.</summary>
    private EntityUid? HeldBy(EntityUid uid)
    {
        if (TryComp<CyberHostageComponent>(uid, out var hostage))
            return hostage.Holder;
        if (TryComp<GroundPinnedComponent>(uid, out var pin))
            return pin.By;
        return CompOrNull<PullableComponent>(uid)?.Puller is { } puller && HasComp<MobStateComponent>(puller) ? puller : null;
    }

    private void UpdateGrapple(Entity<CloseCombatComponent> ent)
    {
        var move = MoveFor(ent, out _);
        // The button lights up while a press would snap the limb at once.
        _actions.SetToggled(ent.Comp.GrappleAction, move is GrappleMove.CounterArmBar or GrappleMove.CounterLegSweep && InSnapWindow(ent.Comp));
        ShowMove(ent, move, false);
    }

    private bool InSnapWindow(CloseCombatComponent comp) => _timing.CurTime <= comp.OpeningStart + comp.Skill.SnapWindow;

    private void ShowMove(Entity<CloseCombatComponent> ent, GrappleMove move, bool force)
    {
        if (ent.Comp.GrappleAction is not { } action || !force && ent.Comp.Shown == move)
            return;
        ent.Comp.Shown = move;
        _meta.SetEntityName(action, Loc.GetString("close-combat-move-" + move.ToString().ToLowerInvariant()));
        _actions.SetEnabled(action, move != GrappleMove.None);
        if (!_actions.TryGetActionData(action, out var data))
            return;
        data.Icon = move switch
        {
            GrappleMove.ArmBar or GrappleMove.CounterArmBar => ArmIcon,
            GrappleMove.LegSweep or GrappleMove.CounterLegSweep => LegIcon,
            GrappleMove.ChokeOut => HeadIcon,
            GrappleMove.ThrowDown or GrappleMove.Pin => ChestIcon,
            GrappleMove.CoreRip => HeadIcon,
            _ => GrabIcon,
        };
        Dirty(action, data);
    }

    private void OnGrapple(Entity<CloseCombatComponent> ent, ref CloseCombatGrappleEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = Grapple(ent);
        UpdateGrapple(ent);
    }

    public bool Grapple(Entity<CloseCombatComponent> ent)
    {
        var move = MoveFor(ent, out var target);
        if (move == GrappleMove.None)
            return false;

        // No hands, no grapple. (Being held or cuffed counts for the reversal too.)
        if (move != GrappleMove.Reversal && !_blocker.CanInteract(ent, target))
            return false;

        if (move is GrappleMove.ArmBar or GrappleMove.LegSweep or GrappleMove.CounterArmBar or GrappleMove.CounterLegSweep
                or GrappleMove.ThrowDown && TooHeavy(target))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-too-heavy", ("target", Identity.Entity(target, EntityManager))), ent, ent, PopupType.Medium);
            return true;
        }

        // Getting hold of the Director mostly fails. One try per grab or catch: it also shakes off your grip.
        if (move is GrappleMove.CounterArmBar or GrappleMove.CounterLegSweep or GrappleMove.Hold && SlipsAway(ent, target))
        {
            ent.Comp.Opening = null;
            _pulling.TryStopPull(target);
            Tell(ent, target, "slip", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
            return true;
        }

        switch (move)
        {
            case GrappleMove.Reversal:
                return Reverse(ent, target);
            case GrappleMove.CounterArmBar:
            case GrappleMove.CounterLegSweep:
                return CounterGrapple(ent, target, move == GrappleMove.CounterLegSweep);
            case GrappleMove.ArmBar:
                _hostages.StartBreakLimb(ent, target);
                return true;
            case GrappleMove.LegSweep:
                _hostages.EndHold(ent, target);
                Sweep(ent, target, null);
                return true;
            case GrappleMove.ChokeOut:
            case GrappleMove.ThrowDown:
                return _hostages.StartKnock(ent, target);
            case GrappleMove.CoreRip:
                return RipCore(ent, target);
            case GrappleMove.Pin:
                return Pin(ent, target);
            case GrappleMove.PinRelease:
                ReleasePin(ent);
                return true;
            default:
                return _hostages.TryTakeHostage(ent, target);
        }
    }

    /// <summary>10 Strength and no training: sweep whoever you hold by the leg (user, 2026-12-25).</summary>
    private void OnSweepButton(Entity<HostageButtonsComponent> ent, ref HostageSweepActionEvent args)
    {
        if (args.Handled || !TryComp<HostageHolderComponent>(ent, out var holding) || !_blocker.CanInteract(ent, holding.Hostage))
            return;
        args.Handled = true;
        var target = holding.Hostage;
        if (TooHeavy(target))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-too-heavy", ("target", Identity.Entity(target, EntityManager))), ent, ent, PopupType.Medium);
            return;
        }
        _hostages.EndHold(ent, target);
        Sweep(ent, target, null);
    }

    /// <summary>The follow-up to a catch. In time = the limb snaps right away.</summary>
    private bool CounterGrapple(Entity<CloseCombatComponent> ent, EntityUid target, bool legs)
    {
        var snap = InSnapWindow(ent.Comp);
        var part = PickedPart(ent);
        ent.Comp.Opening = null;

        if (legs)
        {
            Sweep(ent, target, snap ? part : null);
            return true;
        }

        if (!IsArm(part))
            part = TargetBodyPart.RightArm;
        if (snap && _hostages.SnapLimb(target, part))
        {
            _audio.PlayPvs(SnapSound, target);
            DropAll(target);
            Tell(ent, target, "arm-snap", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
            LogSnap(ent, target, "arm");
            return true;
        }

        if (!_hostages.ForceHostage(ent, target, part))
            return false;
        _hostages.StartBreakLimb(ent, target);
        return true;
    }

    /// <summary>Their legs go out from under them, and with good timing one of them snaps.</summary>
    private void Sweep(EntityUid user, EntityUid target, TargetBodyPart? snap)
    {
        if (HasComp<DirectorMusclesComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-too-heavy", ("target", Identity.Entity(target, EntityManager))), user, user, PopupType.Medium);
            return;
        }

        var snapped = snap is { } part && _hostages.SnapLimb(target, part);
        _stun.TryKnockdown(target, SweepDown, true);
        _audio.PlayPvs(snapped ? SnapSound : CatchSound, target);
        Tell(user, target, snapped ? "leg-snap" : "sweep", ("user", Identity.Entity(user, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
        if (snapped)
            LogSnap(user, target, "leg");
    }

    private void LogSnap(EntityUid user, EntityUid target, string limb)
        => _adminLog.Add(LogType.MeleeHit, LogImpact.Medium, $"{ToPrettyString(user):user} snapped the {limb} of {ToPrettyString(target):target} with a counter");

    /// <summary>Whoever holds you: now you hold them, by the arm.</summary>
    private bool Reverse(Entity<CloseCombatComponent> ent, EntityUid holder)
    {
        if (TerminatingOrDeleted(holder) || !_hands.TryGetEmptyHand(ent, out _) && !HasComp<CyberHostageComponent>(ent)
            || TryComp<Content.Shared.Cuffs.Components.CuffableComponent>(ent, out var cuffs) && !cuffs.CanStillInteract
            || !_blocker.CanConsciouslyPerformAction(ent))
            return false;

        if (HasComp<CyberHostageComponent>(ent))
            _hostages.EndHold(holder, ent);
        if (TryComp<CloseCombatComponent>(holder, out var theirs) && theirs.Pinning == ent.Owner)
            ReleasePin((holder, theirs));
        _pulling.TryStopPull(ent);

        var part = PickedPart(ent);
        if (!IsArm(part))
            part = TargetBodyPart.RightArm;
        Tell(ent, holder, "reversal", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(holder, EntityManager)));
        if (_mobState.IsAlive(holder) && InGrabRange(ent, holder))
            _hostages.ForceHostage(ent, holder, part);
        return true;
    }

    /// <summary>Pulls the fusion core out of the suit they're wearing. Three seconds, and then it's a very heavy coat.</summary>
    private bool RipCore(Entity<CloseCombatComponent> ent, EntityUid target)
    {
        if (!_fusion.TryStartRemoveFromWearer(ent, target))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-no-core", ("target", Identity.Entity(target, EntityManager))), ent, ent, PopupType.Medium);
            return true;
        }
        Tell(ent, target, "core-rip", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
        _adminLog.Add(LogType.MeleeHit, LogImpact.High,
            $"{ToPrettyString(ent):user} started pulling the fusion core out of {ToPrettyString(target):target}");
        return true;
    }

    #region Pin

    private bool Pin(Entity<CloseCombatComponent> ent, EntityUid target)
    {
        if (HasComp<GroundPinnedComponent>(target) || HasComp<DirectorMusclesComponent>(target))
            return false;

        _pulling.TryStopPull(target);
        ent.Comp.Pinning = target;
        var pin = EnsureComp<GroundPinnedComponent>(target);
        pin.By = ent;
        pin.NextRefresh = TimeSpan.Zero;
        Dirty(target, pin);
        EnsureComp<GroundPinningComponent>(ent);
        _blocker.UpdateCanMove(target);
        _blocker.UpdateCanMove(ent);
        Tell(ent, target, "pin", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
        return true;
    }

    private void ReleasePin(Entity<CloseCombatComponent> ent)
    {
        if (ent.Comp.Pinning is not { } target)
            return;
        ent.Comp.Pinning = null;
        RemComp<GroundPinningComponent>(ent);
        if (TryComp<GroundPinnedComponent>(target, out var pin) && pin.By == ent.Owner)
            RemComp<GroundPinnedComponent>(target);
    }

    // Trying to move = struggling free.
    private void OnPinnedMove(Entity<GroundPinnedComponent> ent, ref MoveInputEvent args)
    {
        if (!args.HasDirectionalMovement || _mobState.IsIncapacitated(ent))
            return;

        var doAfter = new DoAfterArgs(EntityManager, ent, PinEscapeTime, new GroundPinEscapeDoAfterEvent(), ent, ent.Comp.By)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            NeedHand = false,
            RequireCanInteract = false,
            BlockDuplicate = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };
        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("close-combat-pin-struggle"), ent, ent);
    }

    private void OnPinEscaped(Entity<GroundPinnedComponent> ent, ref GroundPinEscapeDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;
        var by = ent.Comp.By;
        if (TryComp<CloseCombatComponent>(by, out var comp))
            ReleasePin((by, comp));
        else
            RemComp<GroundPinnedComponent>(ent);
        _popup.PopupEntity(Loc.GetString("close-combat-pin-escaped"), ent, ent, PopupType.Medium);
    }

    private void UpdatePins(TimeSpan now)
    {
        var over = new List<Entity<CloseCombatComponent>>();
        var query = EntityQueryEnumerator<GroundPinningComponent, CloseCombatComponent>();
        while (query.MoveNext(out var uid, out _, out var comp))
        {
            if (comp.Pinning is not { } target || TerminatingOrDeleted(target) || !_mobState.IsAlive(target)
                || !TryComp<GroundPinnedComponent>(target, out var pin) || !CanAct(uid)
                || !_transform.InRange(Transform(uid).Coordinates, Transform(target).Coordinates, PinRange + 0.7f))
            {
                over.Add((uid, comp));
                continue;
            }
            if (now < pin.NextRefresh)
                continue;
            pin.NextRefresh = now + TimeSpan.FromSeconds(0.5);
            _stun.TryKnockdown(target, TimeSpan.FromSeconds(1), true);
        }
        foreach (var ent in over)
            ReleasePin(ent);
    }

    #endregion
}
