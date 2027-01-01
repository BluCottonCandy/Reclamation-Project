// #Reclamation Project - hand to hand fighting (user, 2026-12-25). What each button does:
//   Catch (on/off): while on you catch hits from the front by yourself. Empty hand: grab the fist or take the weapon;
//     melee weapon in hand: parry. The Director also pushes aside a gun fired from touching distance.
//     Every catch costs stamina, and stamina doesn't come back while Catch is on.
//   Left-click after a catch: counter (riposte with a weapon). Right-click: disarm, gun whip, pressure point, wall slam.
//   Grapple: one button for every hold, see CloseCombatSystem.Grapple.cs.
using System.Numerics;
using Content.Server._ReclamationProject.Cyberware;
using Content.Server._ReclamationProject.Hostage;
using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._Misfits.PowerArmor;
using Content.Shared._ReclamationProject.PowerArmor;
using Content.Shared._Shitmed.Targeting;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.CloseCombat;

public sealed partial class CloseCombatSystem : EntitySystem
{
    /// <summary>After a catch: how long you can counter or grapple.</summary>
    public static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(2);
    /// <summary>A caught attacker can't swing again for this long.</summary>
    public static readonly TimeSpan CaughtDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan PunchDown = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ComboGap = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan StareTime = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan StareAgain = TimeSpan.FromMinutes(2);
    public const float CounterMultiplier = 1.5f;
    public const float FinisherMultiplier = 2f;
    public const float PunchThrow = 2f;
    public const float ComboThrow = 4f;
    public const float FrontArc = 90f;
    public const float GunReach = 1.6f;
    public const int ParriesToSnap = 3;
    /// <summary>Damage a Director's punch puts straight into a power armour plate.</summary>
    public const float ArmorPunch = 25f;

    /// <summary>
    /// How often the weaker version (combat reflexes, Coursers) fails on the Director: catches, gun whips, taking hold and
    /// the move after a catch (user, 2026-12-26). Disarms and leg sweeps never work on their muscles at all.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float DirectorSlipChance = 0.75f;

    private static readonly SoundSpecifier CatchSound = new SoundPathSpecifier("/Audio/Effects/thudswoosh.ogg");
    private static readonly SoundSpecifier ParrySound = new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg");
    private static readonly SoundSpecifier SnapSound = new SoundPathSpecifier("/Audio/Effects/snap.ogg");

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly CyberFeaturesSystem _features = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly Content.Server._ReclamationProject.PowerArmor.FusionCorePoweredSystem _fusion = default!;
    [Dependency] private readonly Content.Shared._ReclamationProject.PowerArmor.ModularArmorDamageSystem _plates = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly HostageSystem _hostages = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PhysicsSystem _physics = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedCloseCombatSystem _shared = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedVirtualItemSystem _virtual = default!;
    [Dependency] private readonly StaminaSystem _stamina = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly WieldableSystem _wieldable = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberCloseCombatComponent, CyberAugmentToggledEvent>(OnAugmentToggled);
        SubscribeLocalEvent<InnateCloseCombatComponent, MapInitEvent>((uid, _, _) => RefreshSkill(uid));
        SubscribeLocalEvent<InnateCloseCombatComponent, ComponentShutdown>(OnInnateShutdown);
        SubscribeLocalEvent<CloseCombatComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CloseCombatComponent, CloseCombatCatchToggleEvent>(OnCatchToggle);
        SubscribeLocalEvent<CloseCombatComponent, MeleeCatchAttemptEvent>(OnMeleeCatch);
        SubscribeLocalEvent<CloseCombatComponent, ProjectileDeflectAttemptEvent>(OnBullet);
        SubscribeLocalEvent<CloseCombatComponent, HitScanReflectAttemptEvent>(OnBeam);
        SubscribeLocalEvent<CloseCombatComponent, MeleeStrikeEvent>(OnStrike);
        SubscribeLocalEvent<CloseCombatComponent, MeleeStruckEvent>(OnStruck);
        InitializeMoves();
        InitializeGrapple();
    }

    #region Who has it

    private void OnAugmentToggled(Entity<CyberCloseCombatComponent> ent, ref CyberAugmentToggledEvent args)
    {
        if (!TerminatingOrDeleted(args.Body))
            RefreshSkill(args.Body);
    }

    private void OnInnateShutdown(Entity<InnateCloseCombatComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            RefreshSkill(ent);
    }

    /// <summary>The Director's beats all, then whoever can catch, then the cheapest catch.</summary>
    private static float Rank(CloseCombatSkill skill)
        => (skill.Master ? 2000f : 0f) + (skill.Catch ? 1000f - skill.CatchCost : 0f);

    /// <summary>Gives the body the best skill it knows or its working augments have, or takes it away.</summary>
    public void RefreshSkill(EntityUid body)
    {
        var best = TryComp<InnateCloseCombatComponent>(body, out var innate) && innate.LifeStage <= ComponentLifeStage.Running
            ? innate.Skill
            : null;
        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (aug.Active && TryComp<CyberCloseCombatComponent>(uid, out var source)
                && (best == null || Rank(source.Skill) > Rank(best)))
                best = source.Skill;
        }

        if (best == null)
        {
            RemComp<CloseCombatComponent>(body);
            return;
        }

        var comp = EnsureComp<CloseCombatComponent>(body);
        comp.Skill = best;
        if (!best.Catch && comp.Catching)
            SetCatching((body, comp), false);
        SetButton(body, ref comp.CatchAction, best.Catch, "RPActionCatch");
        SetButton(body, ref comp.GrappleAction, best.Grapple, "RPActionGrapple");
        ShowMove((body, comp), GrappleMove.None, true);
        Dirty(body, comp);
        _hostages.RefreshButtons(body);
    }

    private void SetButton(EntityUid body, ref EntityUid? action, bool want, string proto)
    {
        if (want && action == null)
            _actions.AddAction(body, ref action, proto);
        else if (!want && action is { } old)
        {
            _actions.RemoveAction(body, old);
            if (!TerminatingOrDeleted(old))
                QueueDel(old);
            action = null;
        }
    }

    private void OnShutdown(Entity<CloseCombatComponent> ent, ref ComponentShutdown args)
    {
        ReleasePin(ent);
        if (TerminatingOrDeleted(ent))
            return;
        _actions.RemoveAction(ent, ent.Comp.CatchAction);
        _actions.RemoveAction(ent, ent.Comp.GrappleAction);
    }

    #endregion

    #region Catch

    private void OnCatchToggle(Entity<CloseCombatComponent> ent, ref CloseCombatCatchToggleEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;

        if (!ent.Comp.Catching && !HasStamina(ent, ent.Comp.Skill.CatchCost))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-tired"), ent, ent, PopupType.MediumCaution);
            return;
        }
        SetCatching(ent, !ent.Comp.Catching);
        _popup.PopupEntity(Loc.GetString(ent.Comp.Catching ? "close-combat-catch-on" : "close-combat-catch-off"), ent, ent);
    }

    public void SetCatching(Entity<CloseCombatComponent> ent, bool on)
    {
        ent.Comp.Catching = on;
        ent.Comp.StaringAt = null;
        _actions.SetToggled(ent.Comp.CatchAction, on);
        Dirty(ent);
    }

    /// <summary>Stamina left after paying this is more than nothing (paying never knocks you out).</summary>
    private bool HasStamina(EntityUid uid, float cost)
        => !TryComp<StaminaComponent>(uid, out var stamina)
           || !stamina.Critical && stamina.CritThreshold - stamina.StaminaDamage > cost;

    /// <summary>Everything but the hands: on, awake, ready, facing them.</summary>
    private bool ReadyToCatch(Entity<CloseCombatComponent> ent, EntityUid attacker)
        => ent.Comp.Catching && attacker != ent.Owner && _timing.CurTime >= ent.Comp.NextCatch
           && !HasComp<HostageHolderComponent>(ent) && CanAct(ent)
           && _features.IsInFront(ent, attacker, out var angle) && angle <= FrontArc;

    /// <summary>Awake, on their feet, not stunned and not held.</summary>
    private bool CanAct(EntityUid uid)
        => _mobState.IsAlive(uid) && _blocker.CanInteract(uid, null) && !_standing.IsDown(uid)
           && !HasComp<StunnedComponent>(uid) && !HasComp<CyberHostageComponent>(uid) && !HasComp<GroundPinnedComponent>(uid);

    /// <summary>Pays for a catch. Too tired: Catch switches itself off.</summary>
    private bool PayCatch(Entity<CloseCombatComponent> ent)
    {
        if (!HasStamina(ent, ent.Comp.Skill.CatchCost))
        {
            SetCatching(ent, false);
            _popup.PopupEntity(Loc.GetString("close-combat-tired"), ent, ent, PopupType.MediumCaution);
            return false;
        }
        _stamina.TakeStaminaDamage(ent, ent.Comp.Skill.CatchCost, visual: false);
        ent.Comp.NextCatch = _timing.CurTime + ent.Comp.Skill.CatchGap;
        return true;
    }

    private void OnMeleeCatch(Entity<CloseCombatComponent> ent, ref MeleeCatchAttemptEvent args)
    {
        if (args.Caught || !HasComp<MobStateComponent>(args.Attacker) || !ReadyToCatch(ent, args.Attacker))
            return;

        var attacker = args.Attacker;
        var weapon = args.Weapon;
        var parryWith = ParryWeapon(ent);
        _hands.TryGetEmptyHand(ent, out var empty);
        if (parryWith == null && empty == null || !PayCatch(ent))
            return;

        var me = Identity.Entity(ent, EntityManager);
        var them = Identity.Entity(attacker, EntityManager);
        if (SlipsAway(ent, attacker))
        {
            // They tried (and paid for it), the Director is just faster: the hit lands.
            Tell(ent, attacker, "too-fast", ("user", me), ("target", them));
            return;
        }

        args.Caught = true;
        var unarmed = IsUnarmed(attacker, weapon);

        // Hold up their next swing.
        if (TryComp<MeleeWeaponComponent>(weapon, out var swung))
        {
            var next = _timing.CurTime + CaughtDelay;
            if (swung.NextAttack < next)
            {
                swung.NextAttack = next;
                Dirty(weapon, swung);
            }
        }

        if (parryWith != null)
        {
            _audio.PlayPvs(ParrySound, ent);
            Tell(ent, attacker, "parry", ("user", me), ("target", them));
            if (!unarmed)
                CountParry(ent, attacker, weapon);
        }
        else if (unarmed)
        {
            _audio.PlayPvs(CatchSound, ent);
            // Claws and the like: there's no fist to hold on to.
            Tell(ent, attacker, HasComp<HumanoidAppearanceComponent>(attacker) ? "fist" : "knock-aside", ("user", me), ("target", them));
        }
        else
        {
            _audio.PlayPvs(CatchSound, ent);
            var name = Name(weapon);
            var took = TakeItem(ent, attacker, weapon, empty!);
            Tell(ent, attacker, took ? "weapon-taken" : "weapon-caught", ("user", me), ("target", them), ("weapon", name));
        }

        _adminLog.Add(LogType.MeleeHit, LogImpact.Low, $"{ToPrettyString(ent):user} caught a melee attack by {ToPrettyString(attacker):target}");

        if (!HasComp<HumanoidAppearanceComponent>(attacker))
            return;
        ent.Comp.Opening = attacker;
        ent.Comp.OpeningStart = _timing.CurTime;
        ent.Comp.OpeningEnd = _timing.CurTime + OpeningTime;
        UpdateGrapple(ent);
    }

    /// <summary>The weaker version used on the Director (or anyone with the full version) mostly fails.</summary>
    private bool SlipsAway(Entity<CloseCombatComponent> ent, EntityUid target)
        => !ent.Comp.Skill.Master
           && (DirectorRace.Is(target, EntityManager) || TryComp<CloseCombatComponent>(target, out var theirs) && theirs.Skill.Master)
           && _random.Prob(DirectorSlipChance);

    /// <summary>A melee weapon in your hands that can parry (the one in your active hand first). Guns don't count.</summary>
    private EntityUid? ParryWeapon(EntityUid uid)
    {
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (TryComp<MeleeWeaponComponent>(held, out var melee) && !melee.MustBeEquippedToUse
                && !HasComp<GunComponent>(held) && !HasComp<VirtualItemComponent>(held))
                return held;
        }
        return null;
    }

    /// <summary>Their own body, or something worn on their hands (boxing gloves, power fists).</summary>
    private bool IsUnarmed(EntityUid user, EntityUid weapon)
        => user == weapon || _inventory.TryGetSlotEntity(user, "gloves", out var gloves) && gloves == weapon;

    /// <summary>The third parry of the same weapon snaps it. Not super sledges, energy weapons or arms with augments.</summary>
    private void CountParry(Entity<CloseCombatComponent> ent, EntityUid attacker, EntityUid weapon)
    {
        if (!ent.Comp.Skill.Master || !CanSnap(weapon))
            return;

        var count = ent.Comp.Parries.GetValueOrDefault(weapon) + 1;
        ent.Comp.Parries[weapon] = count;
        if (count < ParriesToSnap)
            return;

        ent.Comp.Parries.Remove(weapon);
        _audio.PlayPvs(SnapSound, attacker);
        Tell(ent, attacker, "weapon-snap", ("user", Identity.Entity(ent, EntityManager)),
            ("target", Identity.Entity(attacker, EntityManager)), ("weapon", Name(weapon)));
        _adminLog.Add(LogType.MeleeHit, LogImpact.Medium,
            $"{ToPrettyString(ent):user} snapped {ToPrettyString(weapon):tool}, held by {ToPrettyString(attacker):target}");
        QueueDel(weapon);
    }

    private bool CanSnap(EntityUid weapon)
        => !HasComp<ParryProofComponent>(weapon) && !HasComp<UnremoveableComponent>(weapon) && !HasComp<GunComponent>(weapon)
           && !HasComp<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(weapon)
           && !HasComp<Content.Server.Power.Components.BatteryComponent>(weapon);

    /// <summary>Barrel grab: a gun fired from touching distance is pushed aside. A shotgun blast is one shot.</summary>
    private bool TryPushGunAside(Entity<CloseCombatComponent> ent, EntityUid? shooter)
    {
        if (shooter is not { } by || !ent.Comp.Skill.Master || !HasComp<MobStateComponent>(by))
            return false;

        var now = _timing.CurTime;
        if (ent.Comp.LastShooter == by && now - ent.Comp.LastShot <= TimeSpan.FromSeconds(0.1))
            return true;

        if (!ReadyToCatch(ent, by) || !_transform.InRange(Transform(ent).Coordinates, Transform(by).Coordinates, GunReach)
            || !_hands.TryGetEmptyHand(ent, out _) && ParryWeapon(ent) == null || !PayCatch(ent))
            return false;

        ent.Comp.LastShooter = by;
        ent.Comp.LastShot = now;
        _audio.PlayPvs(CatchSound, ent);
        Tell(ent, by, "gun-aside", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(by, EntityManager)));
        return true;
    }

    private void OnBullet(Entity<CloseCombatComponent> ent, ref ProjectileDeflectAttemptEvent args)
    {
        if (args.Deflected || !TryPushGunAside(ent, args.CompProj.Shooter))
            return;

        args.Deflected = true; // the shot goes wide
        QueueDel(args.ProjUid);
    }

    private void OnBeam(Entity<CloseCombatComponent> ent, ref HitScanReflectAttemptEvent args)
    {
        if (args.Reflected || args.Direction.LengthSquared() < 0.0001f || !TryPushGunAside(ent, args.Shooter))
            return;

        args.Direction = Angle.FromDegrees(70).RotateVec(args.Direction);
        args.Reflected = true;
    }

    #endregion

    #region Counters, combos, Momentum

    private bool HasOpening(CloseCombatComponent comp, EntityUid target)
        => comp.Opening == target && _timing.CurTime < comp.OpeningEnd;

    private void OnStrike(Entity<CloseCombatComponent> ent, ref MeleeStrikeEvent args)
    {
        var comp = ent.Comp;
        comp.SwingIsCounter = HasOpening(comp, args.Target);
        comp.SwingIsFinisher = comp.Skill.Master && args.Heavy && !IsUnarmed(ent, args.Weapon) && !HasComp<GunComponent>(args.Weapon)
            && HasComp<MobStateComponent>(args.Target)
            && (HasComp<SlowedDownComponent>(args.Target) || HasComp<KnockedDownComponent>(args.Target));

        if (comp.SwingIsCounter)
            args.Multiplier *= CounterMultiplier;
        if (comp.SwingIsFinisher)
            args.Multiplier *= FinisherMultiplier;
    }

    private void OnStruck(Entity<CloseCombatComponent> ent, ref MeleeStruckEvent args)
    {
        var comp = ent.Comp;
        var target = args.Target;
        var counter = comp.SwingIsCounter;
        var finisher = comp.SwingIsFinisher;
        comp.SwingIsCounter = comp.SwingIsFinisher = false;
        if (!HasComp<MobStateComponent>(target) || _mobState.IsDead(target))
            return;

        Momentum(ent);
        var unarmed = IsUnarmed(ent, args.Weapon);
        var me = Identity.Entity(ent, EntityManager);
        var them = Identity.Entity(target, EntityManager);

        if (counter)
        {
            comp.Opening = null;
            UpdateGrapple(ent);
            Tell(ent, target, unarmed ? "counter" : "riposte", ("user", me), ("target", them));
            if (comp.Skill.Master && unarmed)
                DropAll(target);
        }
        else if (finisher)
            Tell(ent, target, "finisher", ("user", me), ("target", them));

        if (!comp.Skill.Master || !unarmed)
            return;

        // Every punch knocks them back and down; the third in a row on the same person sends them flying.
        var now = _timing.CurTime;
        comp.ComboCount = comp.ComboTarget == target && now < comp.ComboEnd ? comp.ComboCount + 1 : 1;
        comp.ComboTarget = target;
        comp.ComboEnd = now + ComboGap;
        var distance = PunchThrow;
        if (comp.ComboCount >= 3)
        {
            comp.ComboCount = 0;
            distance = ComboThrow;
            Tell(ent, target, "combo", ("user", me), ("target", them));
        }
        if (InPowerArmor(target))
            PunchArmor(ent, target);
        if (!TooHeavy(target))
        {
            KnockAway(ent, target, distance);
            _stun.TryKnockdown(target, PunchDown, true);
        }
    }

    /// <summary>A hit you landed gives stamina back.</summary>
    private void Momentum(Entity<CloseCombatComponent> ent)
    {
        if (ent.Comp.Skill.HitStamina > 0 && TryComp<StaminaComponent>(ent, out var stamina) && stamina.StaminaDamage > 0)
            _stamina.TakeStaminaDamage(ent, -ent.Comp.Skill.HitStamina, stamina, visual: false);
    }

    private void KnockAway(EntityUid user, EntityUid target, float distance)
    {
        var dir = _transform.GetWorldPosition(target) - _transform.GetWorldPosition(user);
        if (dir.LengthSquared() > 0.0001f)
            _throwing.TryThrow(target, Vector2.Normalize(dir) * distance, 6f, user, recoil: false);
    }

    private void DropAll(EntityUid target)
    {
        if (HasComp<DirectorMusclesComponent>(target))
            return;
        foreach (var held in _hands.EnumerateHeld(target).ToArray())
            _hands.TryDrop(target, held, checkActionBlocker: false);
    }

    #endregion

    #region Every tick

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        var query = EntityQueryEnumerator<CloseCombatComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextUpdate)
                continue;
            comp.NextUpdate = now + TimeSpan.FromSeconds(0.1);
            var ent = (uid, comp);

            if (comp.Opening != null && now >= comp.OpeningEnd)
                comp.Opening = null;
            UpdateGrapple(ent);

            if (!comp.Catching)
                continue;
            // No rest while your guard is up.
            if (TryComp<StaminaComponent>(uid, out var stamina) && !stamina.Critical && stamina.StaminaDamage > 0
                && stamina.NextUpdate < now + TimeSpan.FromSeconds(0.5))
            {
                stamina.NextUpdate = now + TimeSpan.FromSeconds(1.5);
                Dirty(uid, stamina);
            }
            UpdateStare(ent);
        }

        UpdateMoves(now);
        UpdatePins(now);
    }

    /// <summary>Stare down: face someone up close for 3 seconds with Catch on. Only a message.</summary>
    private void UpdateStare(Entity<CloseCombatComponent> ent)
    {
        var now = _timing.CurTime;
        EntityUid? facing = null;
        var best = 12f;
        if (ent.Comp.Skill.Master && CanAct(ent))
        {
            var others = EntityQueryEnumerator<ActorComponent, HumanoidAppearanceComponent, TransformComponent>();
            while (others.MoveNext(out var other, out _, out _, out var xform))
            {
                if (other == ent.Owner || !_transform.InRange(xform.Coordinates, Transform(ent).Coordinates, 5f)
                    || !_mobState.IsAlive(other) || !_features.IsInFront(ent, other, out var angle) || angle >= best
                    || !_interaction.InRangeUnobstructed(ent.Owner, other, 5f))
                    continue;
                best = angle;
                facing = other;
            }
        }

        if (facing != ent.Comp.StaringAt)
        {
            ent.Comp.StaringAt = facing;
            ent.Comp.StareStart = now;
            return;
        }
        if (facing is not { } target || now - ent.Comp.StareStart < StareTime
            || ent.Comp.Stared.TryGetValue(target, out var last) && now - last < StareAgain)
            return;
        ent.Comp.Stared[target] = now;
        _popup.PopupEntity(Loc.GetString("close-combat-stare"), target, target, PopupType.LargeCaution);
    }

    #endregion

    /// <summary>One line for you, one for them, one for everyone who sees it: close-combat-KEY-user / -target / -others.</summary>
    private void Tell(EntityUid user, EntityUid target, string key, params (string, object)[] args)
    {
        _popup.PopupEntity(Loc.GetString($"close-combat-{key}-user", args), user, user, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString($"close-combat-{key}-target", args), target, target, PopupType.LargeCaution);
        _popup.PopupEntity(Loc.GetString($"close-combat-{key}-others", args), user,
            Filter.PvsExcept(user).RemoveWhereAttachedEntity(e => e == target), true, PopupType.Medium);
    }

    private EntityUid? PowerArmor(EntityUid uid)
        => _inventory.TryGetSlotEntity(uid, "outerClothing", out var worn) && HasComp<N14PowerArmorComponent>(worn.Value)
            ? worn.Value : null;

    private bool InPowerArmor(EntityUid uid) => PowerArmor(uid) != null;

    /// <summary>
    /// Power armour with its servos running: too strong to bend, sweep or throw (user, 2026-12-27).
    /// A suit that is switched off, out of charge, has no power pack or is broken is just a heavy costume.
    /// </summary>
    private bool TooHeavy(EntityUid uid)
    {
        if (PowerArmor(uid) is not { } suit)
            return false;
        if (HasComp<PowerArmorBrokenComponent>(uid))
            return false;
        return SuitPower(uid, suit) is { Powered: true };
    }

    /// <summary>The suit's power systems: a pack on the back, or the one built into the frame.</summary>
    private FusionCorePoweredComponent? SuitPower(EntityUid wearer, EntityUid suit)
    {
        if (_inventory.TryGetSlotEntity(wearer, "back", out var back) && TryComp<FusionCorePoweredComponent>(back, out var pack))
            return pack;
        return _fusion.GetSuitPowerSystems(suit)?.Comp;
    }

    /// <summary>The Director's bare fists dent the suit itself, not the person rattling around inside it.</summary>
    private void PunchArmor(EntityUid user, EntityUid target)
    {
        if (PowerArmor(target) is not { } suit)
            return;

        var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = ArmorPunch } };
        // The plate over whatever they are aiming at, or any whole one.
        var aimed = CompOrNull<TargetingComponent>(user)?.Target;
        var plate = HasComp<ModularPowerArmorComponent>(suit) ? _plates.ImpactPlate(suit, aimed) : suit;
        if (plate == null)
            return;
        _damage.TryChangeDamage(plate.Value, damage, ignoreResistances: true, doPartDamage: false, origin: user);
        _audio.PlayPvs(WhipSound, target);
        Tell(user, target, "armor-dent", ("user", Identity.Entity(user, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
    }
}
