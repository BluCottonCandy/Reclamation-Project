// #Reclamation Project - augments: pop-out arms, action buttons, and the special effects of single augments.
using System.Linq;
using Content.Server.Body.Systems;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Actions;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberFeaturesSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SolutionContainerSystem _solution = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedContentEyeSystem _eye = default!;
    [Dependency] private readonly Robust.Shared.Audio.Systems.SharedAudioSystem _audio = default!;
    [Dependency] private readonly Robust.Shared.Random.IRobustRandom _random = default!;
    [Dependency] private readonly Content.Server.Body.Systems.BodySystem _body = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CyberActionsComponent, CyberAugmentToggledEvent>(OnActionsToggled);

        SubscribeLocalEvent<CyberPopOutComponent, CyberAugmentToggledEvent>(OnPopOutToggled);
        SubscribeLocalEvent<CyberPopOutComponent, CyberPopOutToggleEvent>(OnPopOutToggle);
        SubscribeLocalEvent<CyberPopOutComponent, CyberPopOutSwitchEvent>(OnPopOutSwitch);
        SubscribeLocalEvent<CyberPopOutComponent, ComponentShutdown>(OnPopOutShutdown);
        SubscribeLocalEvent<CyberPopOutItemComponent, DroppedEvent>(OnPopOutDropped);

        SubscribeLocalEvent<CyberBodyComponent, MeleeHitEvent>(OnBodyMeleeHit);
        SubscribeLocalEvent<CyberBodyComponent, MobStateChangedEvent>(OnBodyMobState);

        SubscribeLocalEvent<CyberOverclockComponent, CyberOverclockEvent>(OnOverclock);
        SubscribeLocalEvent<CyberOverclockedComponent, RefreshMovementSpeedModifiersEvent>(OnOverclockSpeed);
        SubscribeLocalEvent<CyberOverclockedComponent, GetMeleeAttackRateEvent>(OnOverclockAttackRate);

        SubscribeLocalEvent<CyberIatricComponent, CyberIatricLoadEvent>(OnIatricLoad);
        SubscribeLocalEvent<CyberStomachComponent, CyberAugmentToggledEvent>(OnStomachToggled);
        SubscribeLocalEvent<CyberZoomComponent, CyberAugmentToggledEvent>(OnZoomToggled);

        SubscribeLocalEvent<CyberBodyExpanderComponent, AfterInteractEvent>(OnExpanderInteract);
        SubscribeLocalEvent<CyberInjectorHandComponent, AfterInteractEvent>(OnInjectorHandInteract);
        SubscribeLocalEvent<CyberAirReserveComponent, CyberAugmentToggledEvent>(OnAirReserveToggled);
        SubscribeLocalEvent<CyberStimTankComponent, Content.Shared._Misfits.Augments.ActivateCombatStimEvent>(OnStimTank);
        SubscribeLocalEvent<CyberBodyComponent, Content.Server.Emp.EmpPulseEvent>(OnBodyEmp);
        SubscribeLocalEvent<Content.Shared.Weapons.Ranged.Components.GunComponent, Content.Shared.Weapons.Ranged.Events.AmmoShotEvent>(OnGunAmmoShot);
        SubscribeLocalEvent<CyberBodyExpanderComponent, UseInHandEvent>(OnExpanderUse);
        SubscribeLocalEvent<CyberBodyExpanderComponent, CyberBodyExpanderDoAfterEvent>(OnExpanderDoAfter);
    }

    #region Actions

    private void OnActionsToggled(Entity<CyberActionsComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (args.Active)
        {
            foreach (var proto in ent.Comp.Actions)
            {
                EntityUid? action = null;
                if (_actions.AddAction(args.Body, ref action, proto, ent))
                    ent.Comp.Granted.Add(action.Value);
            }

            return;
        }

        foreach (var action in ent.Comp.Granted)
        {
            _actions.RemoveAction(args.Body, action);
        }

        ent.Comp.Granted.Clear();
    }

    #endregion

    #region Pop-out arm items

    private void OnPopOutToggled(Entity<CyberPopOutComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (!args.Active)
            Retract(ent);
    }

    private void OnPopOutToggle(Entity<CyberPopOutComponent> ent, ref CyberPopOutToggleEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (ent.Comp.Deployed is { } deployed)
        {
            // #Reclamation Project - "The rifle folds back into your arm."
            if (TryComp<CyberPopOutTextComponent>(deployed, out var text))
                _popup.PopupEntity(Loc.GetString(text.Retract), args.Performer, args.Performer);
            Retract(ent);
        }
        else
            Deploy(ent, args.Performer);
    }

    private void OnPopOutSwitch(Entity<CyberPopOutComponent> ent, ref CyberPopOutSwitchEvent args)
    {
        if (args.Handled || ent.Comp.Items.Count < 2)
            return;

        args.Handled = true;
        var wasOut = ent.Comp.Deployed != null;
        Retract(ent);
        ent.Comp.Index = (ent.Comp.Index + 1) % ent.Comp.Items.Count;
        if (wasOut)
            Deploy(ent, args.Performer);
        else
            _popup.PopupEntity(Loc.GetString("cyber-popout-switched", ("item", Name(GetOrMake(ent)))), args.Performer, args.Performer);
    }

    public EntityUid GetOrMake(Entity<CyberPopOutComponent> ent)
    {
        if (ent.Comp.Made.TryGetValue(ent.Comp.Index, out var made) && !TerminatingOrDeleted(made))
            return made;

        var container = _container.EnsureContainer<Container>(ent, CyberPopOutComponent.ContainerId);
        made = Spawn(ent.Comp.Items[ent.Comp.Index], Transform(ent).Coordinates);
        EnsureComp<CyberPopOutItemComponent>(made).Augment = ent;
        _container.Insert(made, container, force: true);
        ent.Comp.Made[ent.Comp.Index] = made;
        return made;
    }

    private void Deploy(Entity<CyberPopOutComponent> ent, EntityUid user)
    {
        if (!TryComp<CyberAugmentComponent>(ent, out var aug) || !aug.Active)
            return;

        var item = GetOrMake(ent);
        if (!_hands.TryPickupAnyHand(user, item))
        {
            _popup.PopupEntity(Loc.GetString("cyber-popout-no-hand"), user, user);
            return;
        }

        var unremoveable = EnsureComp<UnremoveableComponent>(item);
        unremoveable.DeleteOnDrop = false;
        ent.Comp.Deployed = item;
        // #Reclamation Project - each arm item has its own line ("Your arm unfolds and a rifle pops out."), else the generic one
        _popup.PopupEntity(TryComp<CyberPopOutTextComponent>(item, out var text)
            ? Loc.GetString(text.Deploy)
            : Loc.GetString("cyber-popout-deploy", ("item", Name(item))), user, user);
    }

    private void Retract(Entity<CyberPopOutComponent> ent)
    {
        if (ent.Comp.Deployed is not { } item)
            return;

        ent.Comp.Deployed = null;
        if (TerminatingOrDeleted(item))
            return;

        RemComp<UnremoveableComponent>(item);
        var container = _container.EnsureContainer<Container>(ent, CyberPopOutComponent.ContainerId);
        _container.Insert(item, container, force: true);
    }

    private void OnPopOutDropped(Entity<CyberPopOutItemComponent> ent, ref DroppedEvent args)
    {
        // Shouldn't be droppable, but if something forces it out of the hand, pull it back in.
        if (ent.Comp.Augment is { } aug && TryComp<CyberPopOutComponent>(aug, out var popOut) && popOut.Deployed == ent.Owner)
            Retract((aug, popOut));
    }

    private void OnPopOutShutdown(Entity<CyberPopOutComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Deployed is { } item && !TerminatingOrDeleted(item))
            QueueDel(item);
    }

    #endregion

    #region Damage taken: Dermal Shields, human shield

    /// <summary>Called by <see cref="CyberwareSystem"/> after armour sets: front blocks (Dermal Shields, human shield).</summary>
    public void HandleDamageModify(Entity<CyberBodyComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Origin is not { } origin || origin == ent.Owner || args.Damage.GetTotal() <= 0)
            return;

        // Advanced Reflex Booster: while boosted, a chance to dodge any hit.
        if (HasComp<Content.Shared._Misfits.Augments.AugmentReflexBoosterActiveComponent>(ent))
        {
            foreach (var (uid, aug) in _cyber.GetAugments(ent))
            {
                if (aug.Active && TryComp<CyberDodgeComponent>(uid, out var dodge) && _random.Prob(dodge.Chance))
                {
                    args.Damage *= 0;
                    _popup.PopupEntity(Loc.GetString("cyber-dodge"), ent, PopupType.Medium);
                    return;
                }
            }
        }

        if (!IsInFront(ent, origin, out var arcAngle))
            return;

        foreach (var (uid, aug) in _cyber.GetAugments(ent))
        {
            if (!aug.Active)
                continue;

            // Human shield: shots and blows from the front hit the person you're holding.
            if (TryComp<CyberHumanShieldComponent>(uid, out var shield)
                && arcAngle <= shield.FrontArc
                && GetHostage(ent) is { } hostage)
            {
                _damage.TryChangeDamage(hostage, args.Damage, origin: origin);
                args.Damage *= 0;
                return;
            }

            if (TryComp<CyberDermalShieldComponent>(uid, out var dermal)
                && arcAngle <= dermal.FrontArc
                && dermal.Charges > 0)
            {
                dermal.Charges--;
                if (dermal.NextRecharge < _timing.CurTime)
                    dermal.NextRecharge = _timing.CurTime + dermal.Recharge;
                args.Damage *= 0;
                _popup.PopupEntity(Loc.GetString("cyber-dermal-block"), ent, PopupType.Medium);
                return;
            }
        }
    }

    /// <summary>The person this body is holding hard (a hard grab or more), if any.</summary>
    public EntityUid? GetHostage(EntityUid holder)
    {
        if (!TryComp<Content.Shared.Movement.Pulling.Components.PullerComponent>(holder, out var puller)
            || puller.Pulling is not { } pulled
            || !TryComp<Content.Shared._Misfits.Grab.GrabIntentComponent>(holder, out var grab)
            || grab.GrabStage < Content.Shared._Misfits.Grab.GrabStage.Hard)
            return null;

        return pulled;
    }

    /// <summary>True when <paramref name="other"/> is in front of <paramref name="body"/>; gives the angle off straight ahead.</summary>
    private bool IsInFront(EntityUid body, EntityUid other, out float degrees)
    {
        degrees = 180f;
        var bodyXform = Transform(body);
        var otherXform = Transform(other);
        if (bodyXform.MapID != otherXform.MapID)
            return false;

        var toOther = _transform.GetWorldPosition(otherXform) - _transform.GetWorldPosition(bodyXform);
        if (toOther.LengthSquared() < 0.0001f)
            return false;

        var facing = _transform.GetWorldRotation(bodyXform).ToWorldVec();
        var angle = Angle.ShortestDistance(new Angle(facing), new Angle(toOther));
        degrees = (float) Math.Abs(angle.Degrees);
        return true;
    }

    #endregion

    #region Melee: Piston Fists

    private void OnBodyMeleeHit(Entity<CyberBodyComponent> ent, ref MeleeHitEvent args)
    {
        // Unarmed only: the "weapon" is the body itself.
        if (!args.IsHit || args.Weapon != ent.Owner || args.HitEntities.Count == 0)
            return;

        CyberPistonFistComponent? piston = null;
        foreach (var (uid, aug) in _cyber.GetAugments(ent))
        {
            if (aug.Active && TryComp(uid, out piston))
                break;
        }

        if (piston == null)
            return;

        var userPos = _transform.GetWorldPosition(ent);
        foreach (var hit in args.HitEntities)
        {
            if (hit == ent.Owner || !HasComp<MobStateComponent>(hit))
                continue;

            var dir = _transform.GetWorldPosition(hit) - userPos;
            if (dir.LengthSquared() < 0.0001f)
                continue;

            _throwing.TryThrow(hit, dir.Normalized() * piston.ThrowDistance, piston.ThrowSpeed, ent.Owner, recoil: false);
            if (piston.Knockdown > TimeSpan.Zero)
                _stun.TryKnockdown(hit, piston.Knockdown, true);
        }
    }

    #endregion

    #region Death: restart heart

    private void OnBodyMobState(Entity<CyberBodyComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        foreach (var (uid, aug) in _cyber.GetAugments(ent))
        {
            if (!aug.Active || !TryComp<CyberRestartHeartComponent>(uid, out var heart))
                continue;

            if (_timing.CurTime < heart.NextRestart)
                return;

            if (!TryComp<DamageableComponent>(ent, out var damageable)
                || !_thresholds.TryGetThresholdForState(ent, MobState.Critical, out var crit))
                return;

            // Heal just enough to be alive (a little under crit). Too much damage = nothing to restart.
            var target = crit.Value - 10;
            var total = damageable.TotalDamage;
            if (total <= target || total <= 0)
                return;

            var ratio = (total - target) / total;
            var heal = -(damageable.Damage * ratio);
            _damage.TryChangeDamage(ent, heal, true, false);
            heart.NextRestart = _timing.CurTime + heart.Cooldown;
            _popup.PopupEntity(Loc.GetString("cyber-heart-restart"), ent, PopupType.LargeCaution);
            return;
        }
    }

    #endregion

    #region Kinetic Overclock

    private void OnOverclock(Entity<CyberOverclockComponent> ent, ref CyberOverclockEvent args)
    {
        if (args.Handled)
            return;

        var body = args.Performer;
        if (!_cyber.HasActive<CyberBrainLinkComponent>(body))
        {
            _popup.PopupEntity(Loc.GetString("cyber-overclock-no-link"), body, body);
            return;
        }

        if (_timing.CurTime < ent.Comp.NextUse)
        {
            _popup.PopupEntity(Loc.GetString("cyber-overclock-cooldown"), body, body);
            return;
        }

        args.Handled = true;
        ent.Comp.NextUse = _timing.CurTime + ent.Comp.Cooldown;
        var on = EnsureComp<CyberOverclockedComponent>(body);
        on.BoostEnd = _timing.CurTime + ent.Comp.Duration;
        on.TiredEnd = on.BoostEnd + ent.Comp.Tired;
        on.Speed = ent.Comp.Speed;
        on.AttackRate = ent.Comp.AttackRate;
        on.TiredSpeed = ent.Comp.TiredSpeed;
        Dirty(body, on);
        _movement.RefreshMovementSpeedModifiers(body);
        _popup.PopupEntity(Loc.GetString("cyber-overclock-on"), body, body, PopupType.Medium);
    }

    private void OnOverclockSpeed(Entity<CyberOverclockedComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var now = _timing.CurTime;
        if (now < ent.Comp.BoostEnd)
            args.ModifySpeed(ent.Comp.Speed, ent.Comp.Speed);
        else if (now < ent.Comp.TiredEnd)
            args.ModifySpeed(ent.Comp.TiredSpeed, ent.Comp.TiredSpeed);
    }

    private void OnOverclockAttackRate(Entity<CyberOverclockedComponent> ent, ref GetMeleeAttackRateEvent args)
    {
        if (_timing.CurTime < ent.Comp.BoostEnd)
            args.Multipliers *= ent.Comp.AttackRate;
    }

    #endregion

    #region Iatric loading

    private void OnIatricLoad(Entity<CyberIatricComponent> ent, ref CyberIatricLoadEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var user = args.Performer;
        if (_hands.GetActiveItem(user) is { } held)
        {
            foreach (var slotId in ent.Comp.Slots)
            {
                if (!_slots.TryGetSlot(ent, slotId, out var slot) || slot.HasItem)
                    continue;

                if (_slots.TryInsert(ent, slot, held, user))
                {
                    _popup.PopupEntity(Loc.GetString("cyber-iatric-loaded", ("item", Name(held))), user, user);
                    return;
                }
            }

            _popup.PopupEntity(Loc.GetString("cyber-iatric-cant-load"), user, user);
            return;
        }

        foreach (var slotId in ent.Comp.Slots)
        {
            if (!_slots.TryGetSlot(ent, slotId, out var slot) || !slot.HasItem)
                continue;

            if (_slots.TryEjectToHands(ent, slot, user, true))
                return;
        }

        _popup.PopupEntity(Loc.GetString("cyber-iatric-empty"), user, user);
    }

    #endregion

    #region Stomach, eyes

    private void OnStomachToggled(Entity<CyberStomachComponent> ent, ref CyberAugmentToggledEvent args)
    {
        var factor = args.Active ? ent.Comp.HungerMultiplier : 1f / ent.Comp.HungerMultiplier;
        _cyber.MultiplyHunger(args.Body, factor);
    }

    private void OnZoomToggled(Entity<CyberZoomComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (!TryComp<Content.Shared.Movement.Components.ContentEyeComponent>(args.Body, out var eye))
            return;

        if (args.Active)
        {
            ent.Comp.OldMaxZoom = eye.MaxZoom;
            _eye.SetMaxZoom(args.Body, System.Numerics.Vector2.Max(eye.MaxZoom, ent.Comp.MaxZoom), eye);
        }
        else if (ent.Comp.OldMaxZoom is { } old)
        {
            _eye.SetMaxZoom(args.Body, old, eye);
            ent.Comp.OldMaxZoom = null;
        }
    }

    #endregion

    #region Body Expander

    /// <summary>Injector hand: inject the next filled dart into someone you can reach. The dart stays loaded, empty.</summary>
    private void OnInjectorHandInteract(Entity<CyberInjectorHandComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target
            || !HasComp<Content.Server.Body.Components.BloodstreamComponent>(target)
            || !TryComp<Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent>(ent, out var ammo))
            return;

        var darts = ammo.Container.ContainedEntities;
        for (var i = darts.Count - 1; i >= 0; i--)
        {
            if (!_solution.TryGetSolution(darts[i], ent.Comp.DartSolution, out var solEnt, out var sol)
                || sol.Volume <= FixedPoint2.Zero)
                continue;

            var dose = _solution.SplitSolution(solEnt.Value, sol.Volume);
            if (!_bloodstream.TryAddToChemicals(target, dose))
                return;

            args.Handled = true;
            _audio.PlayPvs(ent.Comp.InjectSound, ent);
            _popup.PopupEntity(Loc.GetString("cyber-injector-hand-inject", ("target", target), ("amount", dose.Volume)), target, args.User);
            if (target != args.User)
                _popup.PopupEntity(Loc.GetString("cyber-injector-hand-injected"), target, target, PopupType.MediumCaution);
            return;
        }

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("cyber-injector-hand-empty"), ent, args.User);
    }

    /// <summary>Cyber Lungs: more air held, so you last longer without breathing.</summary>
    private void OnAirReserveToggled(Entity<CyberAirReserveComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (!TryComp<Content.Server.Body.Components.RespiratorComponent>(args.Body, out var resp))
            return;

        if (args.Active)
        {
            ent.Comp.Added = ent.Comp.ExtraSeconds;
            resp.MaxSaturation += ent.Comp.Added;
            resp.Saturation += ent.Comp.Added;
        }
        else if (ent.Comp.Added > 0)
        {
            resp.MaxSaturation -= ent.Comp.Added;
            resp.Saturation = Math.Min(resp.Saturation, resp.MaxSaturation);
            ent.Comp.Added = 0;
        }
    }

    /// <summary>Combat Stim: inject whatever is in the tank.</summary>
    private void OnStimTank(Entity<CyberStimTankComponent> ent, ref Content.Shared._Misfits.Augments.ActivateCombatStimEvent args)
    {
        if (!TryComp<CyberAugmentComponent>(ent, out var aug) || !aug.Active || aug.Body is not { } body)
            return;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.Solution, out var tank, out var sol) || sol.Volume <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("cyber-stim-tank-empty"), body, body);
            return;
        }

        var dose = _solution.SplitSolution(tank.Value, sol.Volume);
        if (_bloodstream.TryAddToChemicals(body, dose))
            _popup.PopupEntity(Loc.GetString("cyber-stim-tank-injected", ("amount", dose.Volume)), body, body);
    }

    /// <summary>An EMP knocks the Brain Link out for a while (and Kinetic Overclock with it).</summary>
    private void OnBodyEmp(Entity<CyberBodyComponent> ent, ref Content.Server.Emp.EmpPulseEvent args)
    {
        var now = _timing.CurTime;
        var hit = false;
        foreach (var (uid, aug) in _cyber.GetAugments(ent))
        {
            if (!aug.Active || !TryComp<CyberBrainLinkComponent>(uid, out var link))
                continue;

            aug.OverloadOffUntil = now + link.EmpOff;
            hit = true;
        }

        if (!hit)
            return;

        args.Affected = true;
        _popup.PopupEntity(Loc.GetString("cyber-brainlink-emp"), ent, ent, PopupType.MediumCaution);
        _cyber.Recalculate(ent);
    }

    /// <summary>Advanced Targeting HUD: the damage factor for one shot (rolls for a weak spot).</summary>
    public float WeakSpotFactor(EntityUid shooter)
    {
        if (!HasComp<CyberBodyComponent>(shooter))
            return 1f;

        foreach (var (uid, aug) in _cyber.GetAugments(shooter))
        {
            if (aug.Active && TryComp<CyberWeakSpotComponent>(uid, out var weak) && _random.Prob(weak.Chance))
            {
                _popup.PopupEntity(Loc.GetString("cyber-weak-spot"), shooter, shooter);
                return weak.Multiplier;
            }
        }

        return 1f;
    }

    private void OnGunAmmoShot(Entity<Content.Shared.Weapons.Ranged.Components.GunComponent> ent, ref Content.Shared.Weapons.Ranged.Events.AmmoShotEvent args)
    {
        if (!_container.TryGetContainingContainer(ent.Owner, out var container))
            return;

        var shooter = container.Owner;
        foreach (var shot in args.FiredProjectiles)
        {
            var factor = WeakSpotFactor(shooter);
            if (factor != 1f && TryComp<Content.Shared.Projectiles.ProjectileComponent>(shot, out var projectile))
                projectile.Damage *= factor;
        }
    }

    private void OnExpanderUse(Entity<CyberBodyExpanderComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = StartExpander(ent, args.User, args.User);
    }

    private void OnExpanderInteract(Entity<CyberBodyExpanderComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<MobStateComponent>(target))
            return;

        args.Handled = StartExpander(ent, args.User, target);
    }

    private bool StartExpander(Entity<CyberBodyExpanderComponent> ent, EntityUid user, EntityUid target)
    {
        if (TryComp<CyberBodyComponent>(target, out var body) && body.ExpanderDoses >= CyberBodyComponent.MaxExpanderDoses)
        {
            _popup.PopupEntity(Loc.GetString("cyber-expander-max"), target, user);
            return true;
        }

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.Delay, new CyberBodyExpanderDoAfterEvent(), ent, target, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        return _doAfter.TryStartDoAfter(args);
    }

    private void OnExpanderDoAfter(Entity<CyberBodyExpanderComponent> ent, ref CyberBodyExpanderDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target)
            return;

        args.Handled = true;
        if (!_cyber.TryAddExpanderDose(target))
        {
            _popup.PopupEntity(Loc.GetString("cyber-expander-max"), target, args.User);
            return;
        }

        _popup.PopupEntity(Loc.GetString("cyber-expander-done"), target, target, PopupType.Medium);
        QueueDel(ent);
    }

    #endregion

    public void FilterStomach(EntityUid body, CyberStomachComponent filter)
    {
        foreach (var (stomach, _) in _body.GetBodyOrganComponents<Content.Server.Body.Components.StomachComponent>(body))
        {
            if (!_solution.TryGetSolution(stomach.Owner, Content.Server.Body.Systems.StomachSystem.DefaultSolutionName, out var solEnt, out var sol))
                continue;

            foreach (var reagent in filter.Filter)
            {
                var amount = sol.GetTotalPrototypeQuantity(reagent);
                if (amount <= FixedPoint2.Zero)
                    continue;

                _solution.RemoveReagent(solEnt.Value, reagent, amount);
                if (filter.Convert.TryGetValue(reagent, out var into))
                    _solution.TryAddReagent(solEnt.Value, into, amount, out _);
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        // Cyber Liver: burns off alcohol faster.
        var livers = EntityQueryEnumerator<CyberAlcoholFilterComponent, CyberAugmentComponent>();
        while (livers.MoveNext(out _, out var liver, out var liverCyber))
        {
            if (!liverCyber.Active || liverCyber.Body is not { } drinker || liver.NextTick > now)
                continue;

            liver.NextTick = now + TimeSpan.FromSeconds(1);
            if (!TryComp<Content.Server.Body.Components.BloodstreamComponent>(drinker, out var blood)
                || !_solution.TryGetSolution(drinker, blood.ChemicalSolutionName, out var chem, out var chemSol))
                continue;

            foreach (var reagent in liver.Reagents)
            {
                var amount = FixedPoint2.Min(chemSol.GetTotalPrototypeQuantity(reagent), FixedPoint2.New(liver.PerSecond));
                if (amount > FixedPoint2.Zero)
                    _solution.RemoveReagent(chem.Value, reagent, amount);
            }
        }

        // Cyber Stomach: take raw and irradiated stuff out of the stomach before it's absorbed.
        var stomachs = EntityQueryEnumerator<CyberStomachComponent, CyberAugmentComponent>();
        while (stomachs.MoveNext(out _, out var stomachAug, out var stomachCyber))
        {
            if (!stomachCyber.Active || stomachCyber.Body is not { } eater || stomachAug.NextFilter > now)
                continue;

            stomachAug.NextFilter = now + TimeSpan.FromSeconds(0.5);
            FilterStomach(eater, stomachAug);
        }

        // Human shield: mark whoever an Advanced Muscle Booster is holding hard.
        var held = new HashSet<EntityUid>();
        var shieldAugs = EntityQueryEnumerator<CyberHumanShieldComponent, CyberAugmentComponent>();
        while (shieldAugs.MoveNext(out _, out _, out var aug))
        {
            if (!aug.Active || aug.Body is not { } holder || GetHostage(holder) is not { } hostage)
                continue;

            held.Add(hostage);
            var marker = EnsureComp<CyberHostageComponent>(hostage);
            if (marker.Holder != holder)
            {
                marker.Holder = holder;
                Dirty(hostage, marker);
            }
        }

        var hostages = EntityQueryEnumerator<CyberHostageComponent>();
        while (hostages.MoveNext(out var uid, out _))
        {
            if (!held.Contains(uid))
                RemCompDeferred<CyberHostageComponent>(uid);
        }

        // Dermal Shields recharge.
        var shields = EntityQueryEnumerator<CyberDermalShieldComponent>();
        while (shields.MoveNext(out _, out var shield))
        {
            if (shield.Charges >= shield.MaxCharges || now < shield.NextRecharge)
                continue;

            shield.Charges = shield.MaxCharges;
        }

        // Advanced kidneys remove radiation.
        var scrubbers = EntityQueryEnumerator<CyberRadScrubberComponent, CyberAugmentComponent>();
        while (scrubbers.MoveNext(out _, out var scrub, out var aug))
        {
            if (!aug.Active || aug.Body is not { } body || now < scrub.NextTick)
                continue;

            scrub.NextTick = now + scrub.Interval;
            _damage.TryChangeDamage(body, scrub.Heal, true, false);
        }

        // Overclock ends.
        var overclocked = EntityQueryEnumerator<CyberOverclockedComponent>();
        while (overclocked.MoveNext(out var uid, out var on))
        {
            if (now >= on.TiredEnd)
            {
                RemCompDeferred<CyberOverclockedComponent>(uid);
                _movement.RefreshMovementSpeedModifiers(uid);
            }
            else if (now >= on.BoostEnd && now < on.BoostEnd + TimeSpan.FromSeconds(0.5))
            {
                _movement.RefreshMovementSpeedModifiers(uid);
            }
        }

        // Iatric Monitor.
        var iatric = EntityQueryEnumerator<CyberIatricComponent, CyberAugmentComponent>();
        while (iatric.MoveNext(out var uid, out var monitor, out var aug))
        {
            if (!aug.Active || aug.Body is not { } body || now < monitor.NextInject)
                continue;

            if (!TryComp<DamageableComponent>(body, out var damageable)
                || !_thresholds.TryGetThresholdForState(body, MobState.Critical, out var crit)
                || damageable.TotalDamage < crit.Value * monitor.Threshold
                || _mobState.IsDead(body))
                continue;

            if (TryInjectVial(uid, monitor, body))
            {
                monitor.NextInject = now + monitor.Cooldown;
                _popup.PopupEntity(Loc.GetString("cyber-iatric-inject"), body, body, PopupType.Medium);
            }
        }
    }

    private bool TryInjectVial(EntityUid monitor, CyberIatricComponent comp, EntityUid body)
    {
        foreach (var slotId in comp.Slots)
        {
            if (!_slots.TryGetSlot(monitor, slotId, out var slot) || slot.Item is not { } vial)
                continue;

            if (!TryComp<SolutionContainerManagerComponent>(vial, out var manager))
                continue;

            foreach (var (_, soln) in _solution.EnumerateSolutions((vial, manager)))
            {
                if (soln.Comp.Solution.Volume <= FixedPoint2.Zero)
                    continue;

                var taken = _solution.SplitSolution(soln, soln.Comp.Solution.Volume);
                _bloodstream.TryAddToChemicals(body, taken);
                return true;
            }
        }

        return false;
    }
}
