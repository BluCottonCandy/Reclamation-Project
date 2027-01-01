// #Reclamation Project - augments: pop-out arms, action buttons, and the special effects of single augments.
using System.Linq;
using System.Numerics;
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
    [Dependency] private readonly Content.Shared.Alert.AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly CyberArmLookSystem _armLook = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly Content.Shared.Storage.EntitySystems.SharedStorageSystem _storage = default!;
    [Dependency] private readonly SolutionContainerSystem _solution = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedContentEyeSystem _eye = default!;
    [Dependency] private readonly Robust.Shared.Audio.Systems.SharedAudioSystem _audio = default!;
    [Dependency] private readonly Robust.Shared.Random.IRobustRandom _random = default!;
    [Dependency] private readonly Content.Server.Body.Systems.BodySystem _body = default!;
    [Dependency] private readonly Robust.Shared.Physics.Systems.SharedPhysicsSystem _physicsSys = default!;
    [Dependency] private readonly Content.Shared.Weapons.Ranged.Systems.SharedGunSystem _gun = default!;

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
        SubscribeLocalEvent<CyberHeartRestartChoiceComponent, CyberHeartRestartEvent>(OnHeartRestartChoice);

        SubscribeLocalEvent<CyberOverclockComponent, CyberOverclockEvent>(OnOverclock);
        SubscribeLocalEvent<CyberOverclockedComponent, RefreshMovementSpeedModifiersEvent>(OnOverclockSpeed);
        SubscribeLocalEvent<CyberOverclockedComponent, GetMeleeAttackRateEvent>(OnOverclockAttackRate);

        SubscribeLocalEvent<CyberIatricComponent, CyberIatricLoadEvent>(OnIatricLoad);
        SubscribeLocalEvent<CyberDermalShieldComponent, CyberDermalToggleEvent>(OnDermalToggle);
        SubscribeLocalEvent<CyberSpeedLegsComponent, CyberSpeedLegsToggleEvent>(OnSpeedLegsToggle);
        SubscribeLocalEvent<CyberScanBlockerComponent, CyberScanBlockerToggleEvent>(OnScanBlockerToggle);
        SubscribeLocalEvent<CyberDermalShieldComponent, CyberAugmentToggledEvent>(OnDermalAugToggled);
        SubscribeLocalEvent<CyberBodyComponent, BeforeDamageChangedEvent>(OnDermalBeforeDamage);
        // #Reclamation Project - bullets and laser beams bounce off the dermal shield (user, 2026-12-13)
        SubscribeLocalEvent<CyberBodyComponent, Content.Shared.Projectiles.ProjectileDeflectAttemptEvent>(OnDermalBullet);
        SubscribeLocalEvent<CyberBodyComponent, Content.Shared.Weapons.Ranged.Events.HitScanReflectAttemptEvent>(OnDermalLaser);
        SubscribeLocalEvent<CyberBodyComponent, ThrowHitByEvent>(OnDermalThrown);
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
                {
                    ent.Comp.Granted.Add(action.Value);
                    // #Reclamation Project - the Dermal Shields button lights up when they're on
                    if (TryComp<CyberDermalShieldComponent>(ent, out var dermal))
                        _actions.SetToggled(action, dermal.Enabled);
                    if (TryComp<CyberSpeedLegsComponent>(ent, out var legs))
                        _actions.SetToggled(action, legs.Enabled);
                    if (TryComp<CyberScanBlockerComponent>(ent, out var blocker))
                        _actions.SetToggled(action, blocker.Enabled);
                }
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

    /// <summary>#Reclamation Project - Dermal Shields on/off button.</summary>
    private void OnDermalToggle(Entity<CyberDermalShieldComponent> ent, ref CyberDermalToggleEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        ent.Comp.Enabled = !ent.Comp.Enabled;
        _actions.SetToggled(args.Action, ent.Comp.Enabled);
        _popup.PopupEntity(Loc.GetString(ent.Comp.Enabled ? "cyber-dermal-on" : "cyber-dermal-off")
            + " " + DermalStatus(ent.Comp), args.Performer, args.Performer);
        UpdateDermalAlert(ent, ent.Comp);
    }

    /// <summary>#Reclamation Project - Speed Legs on/off button.</summary>
    private void OnSpeedLegsToggle(Entity<CyberSpeedLegsComponent> ent, ref CyberSpeedLegsToggleEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        ent.Comp.Enabled = !ent.Comp.Enabled;
        _actions.SetToggled(args.Action, ent.Comp.Enabled);
        _popup.PopupEntity(Loc.GetString(ent.Comp.Enabled ? "cyber-speed-legs-on" : "cyber-speed-legs-off"), args.Performer, args.Performer);
        _cyber.Recalculate(args.Performer);
    }

    /// <summary>#Reclamation Project - Scan Blocker on/off button.</summary>
    private void OnScanBlockerToggle(Entity<CyberScanBlockerComponent> ent, ref CyberScanBlockerToggleEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        ent.Comp.Enabled = !ent.Comp.Enabled;
        _actions.SetToggled(args.Action, ent.Comp.Enabled);
        _popup.PopupEntity(Loc.GetString(ent.Comp.Enabled ? "cyber-scan-blocker-on" : "cyber-scan-blocker-off"), args.Performer, args.Performer);
    }

    private void OnDermalAugToggled(Entity<CyberDermalShieldComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (args.Active)
            UpdateDermalAlert(ent, ent.Comp, args.Body);
        else
            _alerts.ClearAlert(args.Body, DermalAlert);
    }

    private const string DermalAlert = "RPDermalShield";

    /// <summary>
    /// #Reclamation Project - the shield's icon in the alerts column on the right, like the relay teleport recharge:
    /// the number on it is hits left, and while it's not full the recharge sweep and the time left show on it
    /// (user, 2026-12-19). Hidden while the shields are switched off.
    /// </summary>
    private void UpdateDermalAlert(EntityUid augment, CyberDermalShieldComponent dermal, EntityUid? body = null)
    {
        if (body == null)
        {
            if (!TryComp<CyberAugmentComponent>(augment, out var aug) || !aug.Active || aug.Body is not { } wearer)
                return;
            body = wearer;
        }

        if (!dermal.Enabled)
        {
            _alerts.ClearAlert(body.Value, DermalAlert);
            return;
        }

        (TimeSpan, TimeSpan)? cooldown = dermal.Charges < dermal.MaxCharges && dermal.NextRecharge > _timing.CurTime
            ? (dermal.NextRecharge - dermal.Recharge, dermal.NextRecharge)
            : null;
        _alerts.ShowAlert(body.Value, DermalAlert, (short) Math.Clamp(dermal.Charges, 0, 6), cooldown);
    }

    /// <summary>
    /// #Reclamation Project - "4/6 hits left. Next one in 23 seconds." The action button's own charge counter and cooldown
    /// sweep would lock the on/off button, so the shield reports itself in popups instead (user, 2026-12-19).
    /// </summary>
    private string DermalStatus(CyberDermalShieldComponent dermal)
    {
        var text = Loc.GetString("cyber-dermal-status", ("left", dermal.Charges), ("max", dermal.MaxCharges));
        if (dermal.Charges >= dermal.MaxCharges)
            return text;

        var seconds = (int) Math.Ceiling(Math.Max(0, (dermal.NextRecharge - _timing.CurTime).TotalSeconds));
        return text + " " + Loc.GetString("cyber-dermal-refill-in", ("seconds", seconds));
    }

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
        _armLook.Load(item, user); // #Reclamation Project - the look they saved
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

        // Dermal Shields: see OnDermalBeforeDamage (they act before armour, so armour-piercing can't skip them).
        // (Human shield / hostages: see HostageSystem.)
    }

    /// <summary>
    /// Dermal Shields stop hits from the front before any armour step runs. Armour-piercing rounds skip armour and
    /// resistances entirely, so a shield checked there would never see them; this one sees every hit.
    /// </summary>
    private void OnDermalBeforeDamage(Entity<CyberBodyComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || args.Origin is not { } origin || origin == ent.Owner || args.Damage.GetTotal() <= 0)
            return;

        if (!IsInFront(ent, origin, out var arcAngle))
            return;

        if (TryDermalBlock(ent, origin, arcAngle))
            args.Cancelled = true;
    }

    private static readonly Robust.Shared.Audio.SoundSpecifier DermalBounceSound =
        new Robust.Shared.Audio.SoundCollectionSpecifier("MetalBulletImpact");

    /// <summary>Bullets currently bouncing off a dermal shield, fired away next tick: bullet, wearer, velocity.</summary>
    private readonly List<(EntityUid Bullet, EntityUid Body, Vector2 Velocity)> _dermalBounces = new();

    /// <summary>
    /// #Reclamation Project - one dermal shield block: true when an active, switched-on shield covers this angle and
    /// has a charge left (the rest of a shotgun blast it already paid for is free). Silent; the bounce shows it.
    /// </summary>
    private bool TryDermalBlock(EntityUid body, EntityUid origin, float arcAngle)
    {
        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (!aug.Active
                || !TryComp<CyberDermalShieldComponent>(uid, out var dermal)
                || !dermal.Enabled
                || arcAngle > dermal.FrontArc)
                continue;

            var now = _timing.CurTime;
            var sameShot = dermal.LastBlockOrigin == origin && now - dermal.LastBlockTime <= dermal.SameShotWindow;
            if (!sameShot)
            {
                if (dermal.Charges <= 0)
                    continue;
                // Hits come back one at a time (user, 2026-12-26). Blocking more doesn't hold up the one on its way.
                if (dermal.Charges >= dermal.MaxCharges)
                    dermal.NextRecharge = now + dermal.Recharge;
                dermal.Charges--;
                dermal.LastBlockOrigin = origin;
                dermal.LastBlockTime = now;
                // #Reclamation Project - warn once when the last hit is used up (user, 2026-12-19)
                if (dermal.Charges <= 0)
                    _popup.PopupEntity(Loc.GetString("cyber-dermal-empty", ("seconds", (int) dermal.Recharge.TotalSeconds)),
                        body, body, PopupType.MediumCaution);
            }

            UpdateDermalAlert(uid, dermal, body);
            return true;
        }

        return false;
    }

    /// <summary>Angle between where the body faces and where something is coming from (direction it travels in).</summary>
    private float IncomingAngle(EntityUid body, Vector2 travel)
    {
        var facing = _transform.GetWorldRotation(body).ToWorldVec();
        return (float) Math.Abs(Angle.ShortestDistance(new Angle(facing), new Angle(-travel)).Degrees);
    }

    /// <summary>A bullet from the front bounces off: it never touches the wearer (no damage, no bleeding, no lodged round).</summary>
    private void OnDermalBullet(Entity<CyberBodyComponent> ent, ref Content.Shared.Projectiles.ProjectileDeflectAttemptEvent args)
    {
        if (args.Deflected || args.CompProj.Shooter == ent.Owner
            || !TryComp<Robust.Shared.Physics.Components.PhysicsComponent>(args.ProjUid, out var physics))
            return;

        var velocity = _physicsSys.GetMapLinearVelocity(args.ProjUid, component: physics);
        if (velocity.LengthSquared() < 0.01f)
            return;

        var origin = args.CompProj.Shooter ?? args.CompProj.Weapon ?? args.ProjUid;
        if (!TryDermalBlock(ent, origin, IncomingAngle(ent, velocity)))
            return;

        // Ricochet: back the way it came but glancing off to one side, so it doesn't fly straight into the shooter.
        var turn = _random.NextFloat(35f, 70f) * (_random.Prob(0.5f) ? 1f : -1f);
        var away = Angle.FromDegrees(turn).RotateVec(-velocity);
        _physicsSys.SetLinearVelocity(args.ProjUid, Vector2.Zero, body: physics);
        _physicsSys.SetCanCollide(args.ProjUid, false, body: physics);
        args.Deflected = true;
        _dermalBounces.Add((args.ProjUid, ent.Owner, away));
        _audio.PlayPvs(DermalBounceSound, ent);
    }

    /// <summary>A laser beam from the front glances off the same way.</summary>
    private void OnDermalLaser(Entity<CyberBodyComponent> ent, ref Content.Shared.Weapons.Ranged.Events.HitScanReflectAttemptEvent args)
    {
        if (args.Reflected || args.Shooter == ent.Owner || args.Direction.LengthSquared() < 0.0001f)
            return;

        var origin = args.Shooter ?? args.SourceItem;
        if (!TryDermalBlock(ent, origin, IncomingAngle(ent, args.Direction)))
            return;

        var turn = _random.NextFloat(35f, 70f) * (_random.Prob(0.5f) ? 1f : -1f);
        args.Direction = Angle.FromDegrees(turn).RotateVec(-args.Direction);
        args.Reflected = true;
        _audio.PlayPvs(DermalBounceSound, ent);
    }

    /// <summary>Thrown things from the front bounce off too: no damage (the block covers the hit) and they don't stick in.</summary>
    private readonly List<(EntityUid Item, EntityUid Body, Vector2 Away)> _dermalThrownBounces = new();

    private void OnDermalThrown(Entity<CyberBodyComponent> ent, ref ThrowHitByEvent args)
    {
        if (args.User == ent.Owner || !TryComp<Robust.Shared.Physics.Components.PhysicsComponent>(args.Thrown, out var physics))
            return;

        var velocity = _physicsSys.GetMapLinearVelocity(args.Thrown, component: physics);
        if (velocity.LengthSquared() < 0.01f)
            return;

        // The thrower is the same "shot" the damage step checks next, so this costs one charge, not two.
        var origin = args.User ?? args.Thrown;
        if (!TryDermalBlock(ent, origin, IncomingAngle(ent, velocity)))
            return;

        // Don't let spears and the like lodge in the wearer.
        if (!HasComp<Content.Shared.Throwing.ThrownItemImmuneComponent>(ent))
        {
            AddComp<Content.Shared.Throwing.ThrownItemImmuneComponent>(ent);
            EnsureComp<Content.Shared._Misfits.Throwing.Components.SpearBlockCleanupComponent>(ent);
        }

        var turn = _random.NextFloat(35f, 70f) * (_random.Prob(0.5f) ? 1f : -1f);
        _dermalThrownBounces.Add((args.Thrown, ent.Owner, Angle.FromDegrees(turn).RotateVec(-Vector2.Normalize(velocity)) * 2f));
        _audio.PlayPvs(DermalBounceSound, ent);
    }

    /// <summary>Fires each bounced bullet away from the wearer, as the wearer's shot so it can't hit them.</summary>
    private void FireDermalBounces()
    {
        foreach (var (bullet, body, velocity) in _dermalBounces)
        {
            if (TerminatingOrDeleted(bullet) || TerminatingOrDeleted(body))
                continue;

            RemComp<Content.Shared._Misfits.Weapons.Ranged.Prediction.PredictedProjectileServerComponent>(bullet);
            if (TryComp<Content.Shared.Projectiles.ProjectileComponent>(bullet, out var projectile))
            {
                projectile.Shooter = body;
                projectile.Weapon = body;
                projectile.IgnoreShooter = true;
                projectile.DamagedEntity = false;
                Dirty(bullet, projectile);
            }

            _transform.SetCoordinates(bullet, Transform(body).Coordinates);
            _transform.AttachToGridOrMap(bullet);
            _physicsSys.SetCanCollide(bullet, true);
            EnsureComp<Robust.Shared.Spawners.TimedDespawnComponent>(bullet).Lifetime = 3f;
            _gun.ShootProjectile(bullet, Vector2.Normalize(velocity), Vector2.Zero, body, body, velocity.Length());
        }

        _dermalBounces.Clear();

        foreach (var (item, body, away) in _dermalThrownBounces)
        {
            if (TerminatingOrDeleted(item) || TerminatingOrDeleted(body) || _container.IsEntityInContainer(item))
                continue;
            _throwing.TryThrow(item, away, 6f, body, pushbackRatio: 0f, recoil: false);
        }

        _dermalThrownBounces.Clear();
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
    public bool IsInFront(EntityUid body, EntityUid other, out float degrees)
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

        // The knockback lands every punch; putting someone on the floor needs the pistons to have reset
        // (user, 2026-12-27).
        var now = _timing.CurTime;
        var canFloor = piston.Knockdown > TimeSpan.Zero && now >= piston.NextKnockdown;
        var floored = false;

        var userPos = _transform.GetWorldPosition(ent);
        foreach (var hit in args.HitEntities)
        {
            if (hit == ent.Owner || !HasComp<MobStateComponent>(hit))
                continue;

            var dir = _transform.GetWorldPosition(hit) - userPos;
            if (dir.LengthSquared() < 0.0001f)
                continue;

            _throwing.TryThrow(hit, dir.Normalized() * piston.ThrowDistance, piston.ThrowSpeed, ent.Owner, recoil: false);
            if (canFloor && _stun.TryKnockdown(hit, piston.Knockdown, true))
                floored = true;
        }

        if (floored)
        {
            piston.NextKnockdown = now + piston.KnockdownCooldown;
        }
        else if (piston.Knockdown > TimeSpan.Zero && !canFloor)
        {
            var left = (int) Math.Ceiling((piston.NextKnockdown - now).TotalSeconds);
            _popup.PopupEntity(Loc.GetString("cyber-piston-fists-resetting", ("seconds", left)), ent, ent);
        }
    }

    #endregion

    #region Death: restart heart

    /// <summary>
    /// Died with a working Advanced Cyber Heart: its Restart Heart button appears on the hotbar, like Undying Will.
    /// Nothing happens by itself; pressing it is the choice to come back. It goes away once you're alive again.
    /// </summary>
    private void OnBodyMobState(Entity<CyberBodyComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
        {
            if (TryComp<CyberHeartRestartChoiceComponent>(ent, out var had))
            {
                _actions.RemoveAction(ent.Owner, had.Action);
                RemCompDeferred<CyberHeartRestartChoiceComponent>(ent);
            }
            return;
        }

        if (GetRestartHeart(ent) == null)
            return;

        var choice = EnsureComp<CyberHeartRestartChoiceComponent>(ent);
        _actions.AddAction(ent, ref choice.Action, "ActionCyberHeartRestart");
        _popup.PopupEntity(Loc.GetString("cyber-heart-choice"), ent, ent, PopupType.Medium);
    }

    /// <summary>The installed, switched-on Advanced Cyber Heart, if there is one (a kill-switched heart can't restart you).</summary>
    private Entity<CyberRestartHeartComponent>? GetRestartHeart(EntityUid body)
    {
        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (aug.Active && TryComp<CyberRestartHeartComponent>(uid, out var heart))
                return (uid, heart);
        }
        return null;
    }

    /// <summary>The player chose to come back: the same revive as Undying Will (blood refilled, bleeding stopped, limbs mended).</summary>
    private void OnHeartRestartChoice(Entity<CyberHeartRestartChoiceComponent> ent, ref CyberHeartRestartEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;
        TryRestartHeart(ent.Owner);
    }

    /// <summary>Restarts a dead body with an Advanced Cyber Heart. True if they came back.</summary>
    public bool TryRestartHeart(EntityUid body)
    {
        if (!_mobState.IsDead(body))
            return false;

        if (GetRestartHeart(body) is not { } heart)
        {
            _popup.PopupEntity(Loc.GetString("cyber-heart-dead"), body, body, PopupType.MediumCaution);
            return false;
        }

        if (_timing.CurTime < heart.Comp.NextRestart)
        {
            var minutes = (int) MathF.Ceiling((float) (heart.Comp.NextRestart - _timing.CurTime).TotalMinutes);
            _popup.PopupEntity(Loc.GetString("cyber-heart-cooldown", ("minutes", minutes)), body, body, PopupType.MediumCaution);
            return false;
        }

        heart.Comp.NextRestart = _timing.CurTime + heart.Comp.Cooldown;
        EntityManager.System<Content.Server._ReclamationProject.Magic.MagicSoulSystem>().Revive(body, heart.Comp.WoundsLeft, magic: false);
        BurstHeal(body, heart.Comp.BurstHeal);
        _popup.PopupEntity(Loc.GetString("cyber-heart-restart"), body, PopupType.LargeCaution);
        return true;
    }

    /// <summary>
    /// The restart's extra jolt: heals this much off the body (spread over every kind of damage it has) and the same
    /// amount again spread over the hurt limbs, so you're well out of crit and can move.
    /// </summary>
    private void BurstHeal(EntityUid body, float amount)
    {
        if (amount <= 0f)
            return;

        if (TryComp<DamageableComponent>(body, out var damageable) && damageable.TotalDamage > 0)
        {
            var share = MathF.Min(1f, amount / damageable.TotalDamage.Float());
            _damage.TryChangeDamage(body, damageable.Damage * -share, ignoreResistances: true, interruptsDoAfters: false, canSever: false);
        }

        // Limb damage only heals through the trauma system's own route.
        var limbs = new List<(EntityUid Part, DamageableComponent Damage)>();
        var limbTotal = 0f;
        foreach (var (part, _) in _body.GetBodyChildren(body))
        {
            if (!TryComp<DamageableComponent>(part, out var partDamage) || partDamage.TotalDamage <= 0)
                continue;
            limbs.Add((part, partDamage));
            limbTotal += partDamage.TotalDamage.Float();
        }
        if (limbTotal <= 0f)
            return;
        var limbShare = MathF.Min(1f, amount / limbTotal);
        var trauma = EntityManager.System<Content.Server._ReclamationProject.Medical.TraumaSystem>();
        foreach (var (part, partDamage) in limbs)
            trauma.HealPart(part, partDamage.Damage * -limbShare);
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
            TryLoadIatric(ent, held, user);
            return;
        }

        // Empty hand: open its inventory.
        _storage.OpenStorageUI(ent, user);
    }

    /// <summary>Puts a vial or injector into the Iatric Monitor's inventory.</summary>
    public bool TryLoadIatric(EntityUid monitor, EntityUid item, EntityUid user)
    {
        if (_storage.Insert(monitor, item, out _, user: user, playSound: false))
        {
            _popup.PopupEntity(Loc.GetString("cyber-iatric-loaded", ("item", Name(item))), user, user);
            return true;
        }

        _popup.PopupEntity(Loc.GetString("cyber-iatric-cant-load"), user, user);
        return false;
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
            ent.Comp.OldMaxZoom = null;
            // Another one still zooms out: leave it, and let that one put it back.
            foreach (var (other, aug) in _cyber.GetAugments(args.Body))
            {
                if (other == ent.Owner || !aug.Active || !TryComp<CyberZoomComponent>(other, out var zoom) || zoom.OldMaxZoom is not { } theirs)
                    continue;
                zoom.OldMaxZoom = System.Numerics.Vector2.Min(old, theirs);
                return;
            }
            _eye.SetMaxZoom(args.Body, old, eye);
        }
    }

    #endregion

    #region Body Expander

    /// <summary>Injector hand: inject the next filled dart into someone you can reach. The dart stays loaded, empty.</summary>
    private void OnInjectorHandInteract(Entity<CyberInjectorHandComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target
            || !HasComp<Content.Server.Body.Components.BloodstreamComponent>(target)
            || !TryComp<Content.Shared.Storage.StorageComponent>(ent, out var storage))
            return;

        // #Reclamation Project - the darts sit in the hand's inventory; the first filled one goes in
        var darts = storage.Container.ContainedEntities;
        for (var i = 0; i < darts.Count; i++)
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

        args.Handled = true; // starts the cooldown; an empty tank doesn't
        if (TryComp<Content.Shared._Misfits.Augments.AugmentCombatStimComponent>(ent, out var stim))
            _audio.PlayPvs(stim.ActivateSound, body);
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

        // #Reclamation Project - bullets that bounced off a dermal shield last tick fly off now.
        if (_dermalBounces.Count > 0 || _dermalThrownBounces.Count > 0)
            FireDermalBounces();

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

        // Hostages are taken on purpose now (the "Take hostage" verb); see HostageSystem.

        // Dermal Shields recharge.
        var shields = EntityQueryEnumerator<CyberDermalShieldComponent, CyberAugmentComponent>();
        while (shields.MoveNext(out var shieldUid, out var shield, out var shieldAug))
        {
            if (shield.Charges >= shield.MaxCharges || now < shield.NextRecharge)
                continue;

            // #Reclamation Project - one hit back, and the next one starts (user, 2026-12-26)
            shield.Charges++;
            shield.NextRecharge = now + shield.Recharge;
            if (shieldAug.Active && shieldAug.Body is { } wearer)
                UpdateDermalAlert(shieldUid, shield, wearer);
        }

        // Advanced kidneys remove radiation.
        // Never on a dead body: healing a corpse under the death line would bring it back without anyone choosing to.
        var scrubbers = EntityQueryEnumerator<CyberRadScrubberComponent, CyberAugmentComponent>();
        while (scrubbers.MoveNext(out _, out var scrub, out var aug))
        {
            if (!aug.Active || aug.Body is not { } body || now < scrub.NextTick || _mobState.IsDead(body))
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
        if (!TryComp<Content.Shared.Storage.StorageComponent>(monitor, out var storage))
            return false;

        // The first vial or injector in its inventory that still has something in it.
        foreach (var vial in storage.Container.ContainedEntities)
        {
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
