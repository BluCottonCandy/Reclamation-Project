// #Reclamation Project - holding someone hostage by the limb you're targeting.
// Start: pull someone (the game's hard-grab stages are switched off), right-click them, "Take hostage". Needs 10 Strength or a Muscle Booster.
// While held: they can't hit you, your shots pass over their shoulder, and hits from the front land on them.
// The limb decides what's locked: head = they can only whisper, arm/hand = that hand is pinned,
// leg/foot = struggling free takes twice as long, chest = they cover a wider front.
// Breaking free works like cuffs: a timer. A hostage with the Advanced booster breaks straight out of a holder without it.
// 10 Strength or a Muscle Booster also lets the holder break the held arm or leg.
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Medical;
using Content.Server.Popups;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Utility;
using Content.Shared.Actions;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._ReclamationProject.Hostage;

public sealed partial class HostageSystem : EntitySystem
{
    /// <summary>How long struggling free takes on equal footing (leg holds double it).</summary>
    public static readonly TimeSpan EscapeTime = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan BreakLimbTime = TimeSpan.FromSeconds(3);
    public const int StrengthNeeded = 10;
    public const float FrontArc = 70f;
    public const float ChestFrontArc = 110f;

    [Dependency] private readonly CyberFeaturesSystem _features = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedVirtualItemSystem _virtual = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedTransformSystem _xformSys = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    /// <summary>Where the hostage sits: just in front of the holder, whichever way they face.</summary>
    private static readonly System.Numerics.Vector2 HoldOffset = new(0f, -0.3f);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<Content.Shared.Mobs.Components.MobStateComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<CyberHostageComponent, UpdateCanMoveEvent>(OnUpdateCanMove);
        SubscribeLocalEvent<CyberHostageComponent, MoveInputEvent>(OnHostageMoveInput);
        SubscribeLocalEvent<CyberHostageComponent, HostageEscapeDoAfterEvent>(OnEscapeDone);
        SubscribeLocalEvent<HostageHolderComponent, HostageBreakLimbDoAfterEvent>(OnBreakLimbDone);
        SubscribeLocalEvent<HostageHolderComponent, DamageModifyEvent>(OnHolderDamageModify);
        SubscribeLocalEvent<HostageHolderComponent, ComponentShutdown>(OnHolderShutdown);
        SubscribeLocalEvent<HostageHolderComponent, EntityTerminatingEvent>(OnHolderTerminating);
        SubscribeLocalEvent<PullerComponent, PullStartedMessage>(OnPullChanged);
        SubscribeLocalEvent<PullerComponent, PullStoppedMessage>(OnPullChanged);
        SubscribeLocalEvent<HostageButtonsComponent, HostageTakeActionEvent>(OnTakeAction);
        SubscribeLocalEvent<HostageButtonsComponent, HostageBreakActionEvent>(OnBreakAction);
        SubscribeLocalEvent<HostageButtonsComponent, HostageReleaseActionEvent>(OnReleaseAction);
        InitializeDirectorMuscles();
    }

    #region Who can hold

    /// <summary>A Muscle Booster that works (not shut down by the Director, not broken; being over your augment
    /// limit doesn't stop it). <paramref name="advancedOnly"/> = only the Advanced one counts.</summary>
    public bool HasHoldAugment(EntityUid uid, bool advancedOnly = false)
    {
        foreach (var (aug, comp) in _cyber.GetAugments(uid))
        {
            if (TryComp<CyberHumanShieldComponent>(aug, out var shield) && (shield.Advanced || !advancedOnly)
                && !comp.Broken && !comp.ShutDown && _cyber.CanUse(uid, aug))
                return true;
        }
        return false;
    }

    public bool HasStrength(EntityUid uid) => _special.GetEffective(uid, SpecialStat.Strength) >= StrengthNeeded;

    /// <summary>10 Strength or either Muscle Booster: take a hostage and break the limb you hold them by.</summary>
    public bool CanTakeHostages(EntityUid uid) => HasStrength(uid) || HasHoldAugment(uid)
        || Grapples(uid); // trained to

    /// <summary>Has the Grapple button.</summary>
    private bool Grapples(EntityUid uid) => TryComp<Content.Shared._ReclamationProject.CloseCombat.CloseCombatComponent>(uid, out var fight) && fight.Skill.Grapple;

    #endregion

    #region Verbs

    private void OnGetVerbs(Entity<Content.Shared.Mobs.Components.MobStateComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;

        var user = args.User;
        var target = ent.Owner;

        // The holder's verbs on their hostage.
        if (TryComp<CyberHostageComponent>(target, out var hostage) && hostage.Holder == user)
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("hostage-verb-release"),
                Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/close.svg.192dpi.png")),
                Act = () => Release(user, target, true),
                Priority = 2,
            });

            if (!hostage.LimbBroken && IsBreakable(hostage.Part) && CanTakeHostages(user))
            {
                var leg = hostage.Part is TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg
                    or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;
                args.Verbs.Add(new Verb
                {
                    Text = Loc.GetString(leg ? "hostage-verb-break-leg" : "hostage-verb-break-arm"),
                    Act = () => StartBreakLimb(user, target),
                    Impact = Content.Shared.Database.LogImpact.Medium,
                    Priority = 1,
                });
            }

            AddKnockVerb(user, target, args.Verbs);
            return;
        }

        // "Take hostage": you're pulling them and you have the strength (or the augment).
        if (user == target || HasComp<CyberHostageComponent>(target) || HasComp<HostageHolderComponent>(user)
            || Pulling(user) != target || !CanTakeHostages(user))
            return;

        // #Reclamation Project - say why instead of hiding it: you can only hold someone who's conscious.
        if (!_mobState.IsAlive(target))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("hostage-verb-take"),
                Disabled = true,
                Message = Loc.GetString("hostage-verb-take-not-awake"),
                Priority = 2,
            });
            return;
        }

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("hostage-verb-take"),
            Act = () => TryTakeHostage(user, target),
            Impact = Content.Shared.Database.LogImpact.Medium,
            Priority = 2,
        });
    }

    #endregion

    #region Taking and letting go

    public bool TryTakeHostage(EntityUid holder, EntityUid target)
    {
        if (holder == target || HasComp<CyberHostageComponent>(target) || HasComp<HostageHolderComponent>(holder)
            || Pulling(holder) != target || !CanTakeHostages(holder) || !_mobState.IsAlive(target))
            return false;

        return Hold(holder, target, CompOrNull<TargetingComponent>(holder)?.Target ?? TargetBodyPart.Torso);
    }

    /// <summary>#Reclamation Project - straight into a hold, no pull first: an arm bar after a catch, a reversal, the hook.</summary>
    public bool ForceHostage(EntityUid holder, EntityUid target, TargetBodyPart part)
    {
        if (holder == target || HasComp<CyberHostageComponent>(target) || HasComp<HostageHolderComponent>(holder)
            || HasComp<CyberHostageComponent>(holder) || HasComp<HostageHolderComponent>(target) || !_mobState.IsAlive(target)
            || !HasComp<Content.Shared.Humanoid.HumanoidAppearanceComponent>(target))
            return false;

        if (Pulling(holder) is { } pulled)
            _pulling.TryStopPull(pulled);
        return Hold(holder, target, part);
    }

    private bool Hold(EntityUid holder, EntityUid target, TargetBodyPart part)
    {
        var marker = EnsureComp<CyberHostageComponent>(target);
        marker.Holder = holder;
        marker.Part = part;
        marker.LimbBroken = false;
        Dirty(target, marker);

        var holding = EnsureComp<HostageHolderComponent>(holder);
        holding.Hostage = target;
        Dirty(holder, holding);

        // Held right in front of you instead of dragged behind: attached to you like a carry.
        _pulling.TryStopPull(target);
        _xformSys.AttachToGridOrMap(holder);
        _xformSys.SetCoordinates(target, new EntityCoordinates(holder, HoldOffset));
        _xformSys.SetLocalRotation(target, Angle.Zero);
        if (TryComp<PhysicsComponent>(target, out var body) && body.CanCollide)
        {
            marker.RestoreCollide = true;
            _physics.SetCanCollide(target, false, body: body);
        }

        // Arm or hand held: that hand is pinned.
        if (HandSide(part) is { } side)
            PinHand(holder, target, side);

        _blocker.UpdateCanMove(target);

        var limb = Loc.GetString(PartLoc(part));
        _popup.PopupEntity(Loc.GetString("hostage-taken-holder", ("target", target), ("limb", limb)), target, holder, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("hostage-taken-target", ("holder", holder), ("limb", limb)), target, target, PopupType.LargeCaution);
        _popup.PopupEntity(Loc.GetString("hostage-taken-others", ("holder", holder), ("target", target)), target,
            Robust.Shared.Player.Filter.PvsExcept(target).RemoveWhereAttachedEntity(e => e == holder), true, PopupType.MediumCaution);
        RefreshButtons(holder);
        return true;
    }

    /// <summary>Ends the hold. <paramref name="letGo"/> also drops the grab.</summary>
    public void Release(EntityUid holder, EntityUid hostage, bool letGo)
    {
        End(holder, hostage);
        if (!letGo && !TerminatingOrDeleted(hostage))
            _pulling.TryStartPull(holder, hostage);
        _popup.PopupEntity(Loc.GetString("hostage-released"), hostage, holder);
    }

    /// <summary>#Reclamation Project - ends the hold without a message (sweeps, throws, reversals say their own).</summary>
    public void EndHold(EntityUid holder, EntityUid hostage) => End(holder, hostage);

    private void End(EntityUid holder, EntityUid hostage)
    {
        if (TryComp<HostageHolderComponent>(holder, out var holding) && holding.Hostage == hostage)
            RemComp<HostageHolderComponent>(holder); // its shutdown unpins the hand

        if (TryComp<CyberHostageComponent>(hostage, out var marker) && marker.Holder == holder)
        {
            var restore = marker.RestoreCollide;
            RemComp<CyberHostageComponent>(hostage);
            if (!TerminatingOrDeleted(hostage))
            {
                if (Transform(hostage).ParentUid == holder)
                    _xformSys.AttachToGridOrMap(hostage);
                if (restore)
                    _physics.SetCanCollide(hostage, true);
                _blocker.UpdateCanMove(hostage);
            }
        }

        RefreshButtons(holder);
    }

    // The holder is being deleted: put the hostage down first, or they'd be deleted with them.
    private void OnHolderTerminating(Entity<HostageHolderComponent> ent, ref EntityTerminatingEvent args)
    {
        End(ent, ent.Comp.Hostage);
    }

    private void OnHolderShutdown(Entity<HostageHolderComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.PinnedHandItem is { } item && !TerminatingOrDeleted(item))
            QueueDel(item);
    }

    private void PinHand(EntityUid holder, EntityUid hostage, HandLocation side)
    {
        if (!TryComp<HandsComponent>(hostage, out var hands))
            return;

        foreach (var hand in _hands.EnumerateHands(hostage, hands))
        {
            if (hand.Location != side)
                continue;

            if (hand.HeldEntity != null && !_hands.TryDrop(hostage, hand, checkActionBlocker: false, handsComp: hands))
                return;

            if (!_virtual.TrySpawnVirtualItem(holder, hostage, out var pinned))
                return;

            EnsureComp<UnremoveableComponent>(pinned.Value); // they can't just drop your grip
            _hands.DoPickup(hostage, hand, pinned.Value, hands);
            Comp<HostageHolderComponent>(holder).PinnedHandItem = pinned;
            return;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // The hold ends when the pull does, or when the holder goes down.
        var query = EntityQueryEnumerator<HostageHolderComponent>();
        var ended = new List<(EntityUid, EntityUid)>();
        while (query.MoveNext(out var holder, out var holding))
        {
            var hostage = holding.Hostage;
            if (TerminatingOrDeleted(hostage) || Transform(hostage).ParentUid != holder
                || _mobState.IsIncapacitated(holder) || !_blocker.CanInteract(holder, null))
            {
                ended.Add((holder, hostage));
                continue;
            }

            // Keep them right in front of you.
            var xform = Transform(hostage);
            if ((xform.LocalPosition - HoldOffset).LengthSquared() > 0.0001f)
                _xformSys.SetLocalPosition(hostage, HoldOffset, xform);
            if (xform.LocalRotation != Angle.Zero)
                _xformSys.SetLocalRotation(hostage, Angle.Zero, xform);
        }

        foreach (var (holder, hostage) in ended)
        {
            End(holder, hostage);
            if (!TerminatingOrDeleted(hostage))
                _popup.PopupEntity(Loc.GetString("hostage-hold-broken"), hostage, hostage, PopupType.Medium);
        }
    }

    #endregion

    #region Being held

    // They can't walk off on their own while held (being dragged still moves them).
    private void OnUpdateCanMove(Entity<CyberHostageComponent> ent, ref UpdateCanMoveEvent args)
    {
        args.Cancel();
    }

    // Trying to move = struggling: starts the break-free timer, like breaking out of cuffs.
    private void OnHostageMoveInput(Entity<CyberHostageComponent> ent, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement)
            TryStartEscape(ent);
    }

    public void TryStartEscape(Entity<CyberHostageComponent> ent)
    {
        var hostage = ent.Owner;
        var holder = ent.Comp.Holder;
        if (_mobState.IsIncapacitated(hostage))
            return;

        // The Advanced booster wins: a hostage with it breaks straight out of a holder without it.
        // Everyone else has to struggle free, like breaking out of cuffs.
        if (HasHoldAugment(hostage, true) && !HasHoldAugment(holder, true))
        {
            Escape(holder, hostage);
            return;
        }

        var time = EscapeTime;
        if (ent.Comp.Part is TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot)
            time *= 2; // legs locked: you can't kick free

        var doAfter = new DoAfterArgs(EntityManager, hostage, time, new HostageEscapeDoAfterEvent(), hostage, holder)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            NeedHand = false,
            RequireCanInteract = false,
            BlockDuplicate = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
        {
            _popup.PopupEntity(Loc.GetString("hostage-struggle-start"), hostage, hostage);
            _popup.PopupEntity(Loc.GetString("hostage-struggle-holder", ("target", hostage)), hostage, holder, PopupType.MediumCaution);
        }
    }

    private void OnEscapeDone(Entity<CyberHostageComponent> ent, ref HostageEscapeDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;
        Escape(ent.Comp.Holder, ent);
    }

    private void Escape(EntityUid holder, EntityUid hostage)
    {
        End(holder, hostage);
        _popup.PopupEntity(Loc.GetString("hostage-escaped"), hostage, hostage, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("hostage-escaped-holder", ("target", hostage)), hostage, holder, PopupType.MediumCaution);
    }

    #endregion

    #region Breaking the held limb (10 Strength)

    public void StartBreakLimb(EntityUid holder, EntityUid hostage)
    {
        var doAfter = new DoAfterArgs(EntityManager, holder, BreakLimbTime, new HostageBreakLimbDoAfterEvent(), holder, hostage)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
            BlockDuplicate = true,
        };
        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("hostage-break-start", ("holder", holder)), hostage, hostage, PopupType.LargeCaution);
    }

    private void OnBreakLimbDone(Entity<HostageHolderComponent> ent, ref HostageBreakLimbDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } hostage)
            return;
        args.Handled = BreakHeldLimb(ent, hostage);
    }

    /// <summary>#Reclamation Project - snaps this arm or leg right now, hold or no hold. False if they don't have it.</summary>
    public bool SnapLimb(EntityUid target, TargetBodyPart where)
    {
        if (!IsBreakable(where))
            return false;

        var (type, symmetry) = _body.ConvertTargetBodyPart(where);
        foreach (var (part, comp) in _body.GetBodyChildrenOfType(target, type))
        {
            if (comp.Symmetry != symmetry)
                continue;
            _trauma.Fracture(part);
            return true;
        }
        return false;
    }

    /// <summary>Snaps the arm or leg the hostage is held by. Needs 10 Strength; once per hold.</summary>
    public bool BreakHeldLimb(EntityUid holder, EntityUid hostage)
    {
        if (!TryComp<CyberHostageComponent>(hostage, out var marker) || marker.Holder != holder
            || marker.LimbBroken || !IsBreakable(marker.Part) || !CanTakeHostages(holder))
            return false;

        var (type, symmetry) = _body.ConvertTargetBodyPart(marker.Part);
        foreach (var (part, comp) in _body.GetBodyChildrenOfType(hostage, type))
        {
            if (comp.Symmetry != symmetry)
                continue;

            _trauma.Fracture(part);
            marker.LimbBroken = true;
            Dirty(hostage, marker);
            var limb = Loc.GetString(PartLoc(marker.Part));
            _popup.PopupEntity(Loc.GetString("hostage-break-done", ("target", hostage), ("limb", limb)), hostage, holder, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("hostage-break-victim", ("limb", limb)), hostage, hostage, PopupType.LargeCaution);
            RefreshButtons(holder);
            return true;
        }
        return false;
    }

    #endregion

    #region Human shield

    // Shots and blows from the front land on the hostage instead.
    private void OnHolderDamageModify(Entity<HostageHolderComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Origin is not { } origin || origin == ent.Owner || origin == ent.Comp.Hostage
            || args.Damage.GetTotal() <= 0
            || !TryComp<CyberHostageComponent>(ent.Comp.Hostage, out var marker) || marker.Holder != ent.Owner
            || !_features.IsInFront(ent, origin, out var angle))
            return;

        var arc = marker.Part is TargetBodyPart.Torso or TargetBodyPart.Groin ? ChestFrontArc : FrontArc;
        if (angle > arc)
            return;

        _damage.TryChangeDamage(ent.Comp.Hostage, args.Damage, origin: origin);
        args.Damage *= 0;
    }

    #endregion

    #region Hotbar buttons

    // Take hostage: while you pull someone and can take hostages. Break / Release: while you hold one.
    private void OnPullChanged(Entity<PullerComponent> ent, ref PullStartedMessage args)
    {
        if (args.PullerUid == ent.Owner)
            RefreshButtons(ent);
    }

    private void OnPullChanged(Entity<PullerComponent> ent, ref PullStoppedMessage args)
    {
        if (args.PullerUid == ent.Owner)
            RefreshButtons(ent);
    }

    public void RefreshButtons(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        bool take = false, breakLimb = false, release = false, knockOut = false, knockDown = false, sweep = false;
        CyberHostageComponent? marker = null;
        if (TryComp<HostageHolderComponent>(uid, out var holding))
        {
            release = true;
            breakLimb = TryComp(holding.Hostage, out marker) && marker.Holder == uid
                && !marker.LimbBroken && IsBreakable(marker.Part) && CanTakeHostages(uid);
            var knock = KnockFor(uid, holding.Hostage);
            knockOut = knock == HostageKnock.Out;
            knockDown = knock == HostageKnock.Down;
            // 10 Strength is enough to sweep a held leg (user, 2026-12-25). With close combat the Grapple button does it.
            sweep = marker != null && HasStrength(uid) && !Grapples(uid) && marker.Part is TargetBodyPart.LeftLeg
                or TargetBodyPart.RightLeg or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;
        }
        else if (Pulling(uid) is { } target && HasComp<Content.Shared.Mobs.Components.MobStateComponent>(target)
                 && !HasComp<CyberHostageComponent>(target) && CanTakeHostages(uid))
        {
            take = true;
        }

        // #Reclamation Project - close combat has one Grapple button for all of these. Only a held leg keeps "Break limb",
        // because Grapple sweeps it instead.
        if (Grapples(uid))
        {
            take = knockOut = knockDown = false;
            breakLimb = breakLimb && marker != null && marker.Part is TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg
                or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;
        }

        var any = take || breakLimb || release || knockOut || knockDown || sweep;
        if (!any && !HasComp<HostageButtonsComponent>(uid))
            return;

        var buttons = EnsureComp<HostageButtonsComponent>(uid);
        SetButton(uid, ref buttons.TakeAction, take, "RPActionHostageTake");
        SetButton(uid, ref buttons.BreakAction, breakLimb, "RPActionHostageBreak");
        SetButton(uid, ref buttons.ReleaseAction, release, "RPActionHostageRelease");
        SetButton(uid, ref buttons.KnockOutAction, knockOut, "RPActionHostageKnockOut");
        SetButton(uid, ref buttons.KnockDownAction, knockDown, "RPActionHostageKnockDown");
        SetButton(uid, ref buttons.SweepAction, sweep, "RPActionHostageSweep");
        if (!any)
            RemComp<HostageButtonsComponent>(uid);
    }

    private void SetButton(EntityUid uid, ref EntityUid? action, bool want, string proto)
    {
        if (want && action == null)
        {
            _actions.AddAction(uid, ref action, proto);
        }
        else if (!want && action is { } old)
        {
            _actions.RemoveAction(uid, old);
            if (!TerminatingOrDeleted(old))
                QueueDel(old);
            action = null;
        }
    }

    private void OnTakeAction(Entity<HostageButtonsComponent> ent, ref HostageTakeActionEvent args)
    {
        if (args.Handled || Pulling(ent) is not { } target)
            return;

        if (!_mobState.IsAlive(target))
        {
            _popup.PopupEntity(Loc.GetString("hostage-verb-take-not-awake"), ent, ent);
            return;
        }

        args.Handled = TryTakeHostage(ent, target);
    }

    private void OnBreakAction(Entity<HostageButtonsComponent> ent, ref HostageBreakActionEvent args)
    {
        if (args.Handled || !TryComp<HostageHolderComponent>(ent, out var holding))
            return;
        args.Handled = true;
        StartBreakLimb(ent, holding.Hostage);
    }

    private void OnReleaseAction(Entity<HostageButtonsComponent> ent, ref HostageReleaseActionEvent args)
    {
        if (args.Handled || !TryComp<HostageHolderComponent>(ent, out var holding))
            return;
        args.Handled = true;
        Release(ent, holding.Hostage, true);
    }

    #endregion

    #region Helpers

    /// <summary>Who this person is pulling (holding), if anyone.</summary>
    public EntityUid? Pulling(EntityUid holder) =>
        CompOrNull<Content.Shared.Movement.Pulling.Components.PullerComponent>(holder)?.Pulling;

    private static bool IsBreakable(TargetBodyPart part) =>
        part is TargetBodyPart.LeftArm or TargetBodyPart.RightArm or TargetBodyPart.LeftHand or TargetBodyPart.RightHand
            or TargetBodyPart.LeftLeg or TargetBodyPart.RightLeg or TargetBodyPart.LeftFoot or TargetBodyPart.RightFoot;

    private static HandLocation? HandSide(TargetBodyPart part) => part switch
    {
        TargetBodyPart.LeftArm or TargetBodyPart.LeftHand => HandLocation.Left,
        TargetBodyPart.RightArm or TargetBodyPart.RightHand => HandLocation.Right,
        _ => null,
    };

    private static string PartLoc(TargetBodyPart part) => part switch
    {
        TargetBodyPart.Head => "hostage-limb-head",
        TargetBodyPart.LeftArm or TargetBodyPart.LeftHand => "hostage-limb-left-arm",
        TargetBodyPart.RightArm or TargetBodyPart.RightHand => "hostage-limb-right-arm",
        TargetBodyPart.LeftLeg or TargetBodyPart.LeftFoot => "hostage-limb-left-leg",
        TargetBodyPart.RightLeg or TargetBodyPart.RightFoot => "hostage-limb-right-leg",
        _ => "hostage-limb-chest",
    };

    #endregion
}
