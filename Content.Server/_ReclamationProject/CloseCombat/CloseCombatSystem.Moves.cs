// #Reclamation Project - close combat, the right-click moves with empty hands (user, 2026-12-25):
//   they hold something          = disarm: it's ripped out of their hand into yours (guns too);
//   again within 3 seconds       = gun whip with the gun you just took (left-click shoots it);
//   an arm picked, hands empty   = pressure point: that hand can't hold anything for 5 seconds;
//   they stand against a wall    = wall slam;
//   you hold someone by the chest and click another person = throw the one you hold into them.
using System.Numerics;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.CombatMode;
using Content.Shared.Actions.Events;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Audio;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._ReclamationProject.CloseCombat;

public sealed partial class CloseCombatSystem
{
    public static readonly TimeSpan WhipTime = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan StaggerTime = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan WhipDown = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan NumbTime = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SlamStun = TimeSpan.FromSeconds(2);
    public const float ThrowIntoRange = 5f;

    private static readonly SoundSpecifier WhipSound = new SoundPathSpecifier("/Audio/Weapons/smash.ogg");

    private void InitializeMoves()
    {
        SubscribeLocalEvent<CloseCombatComponent, CloseCombatRightClickEvent>(OnRightClick);
        SubscribeLocalEvent<CloseCombatComponent, CloseCombatDisarmDoAfterEvent>(OnDisarmDone);
        SubscribeLocalEvent<CloseCombatComponent, BeforeThrowEvent>(OnBeforeThrow);
        SubscribeLocalEvent<NumbArmsComponent, ComponentShutdown>(OnNumbShutdown);
    }

    private void OnRightClick(Entity<CloseCombatComponent> ent, ref CloseCombatRightClickEvent args)
    {
        var target = args.Target;
        if (args.Handled || !HasComp<MobStateComponent>(target))
            return;

        if (TryComp<HostageHolderComponent>(ent, out var holding))
        {
            args.Handled = TryThrowInto(ent, holding.Hostage, target);
            return;
        }

        if (!args.InReach || !CanAct(ent) || _mobState.IsIncapacitated(target))
            return;

        if (_shared.CanWhip(ent, ent.Comp))
            args.Handled = Whip(ent, target, ent.Comp.WhipGun!.Value);
        else if (HeldItem(target) is { } item)
            args.Handled = Disarm(ent, target, item);
        else if (ent.Comp.Skill.Master)
            args.Handled = PressurePoint(ent, target) || WallSlam(ent, target);
    }

    /// <summary>What they'd lose to a disarm: the thing in their active hand, else in the other one.</summary>
    private EntityUid? HeldItem(EntityUid target)
    {
        foreach (var held in _hands.EnumerateHeld(target))
        {
            if (!HasComp<VirtualItemComponent>(held))
                return held;
        }
        return null;
    }

    /// <summary>Moves something out of their hand into this empty hand of yours (or onto the floor if it can't be held).</summary>
    private bool TakeItem(EntityUid user, EntityUid from, EntityUid item, Hand into)
    {
        if (HasComp<UnremoveableComponent>(item) || HasComp<DirectorMusclesComponent>(from)
            || !_hands.TryDrop(from, item, checkActionBlocker: false))
            return false;
        _hands.TryPickup(user, item, into, checkActionBlocker: false);
        return true;
    }

    #region Disarm and gun whip

    private bool Disarm(Entity<CloseCombatComponent> ent, EntityUid target, EntityUid item)
    {
        if (!TryComp<HandsComponent>(ent, out var hands) || hands.ActiveHand is not { IsEmpty: true }
            || !ent.Comp.Skill.DisarmGuns && HasComp<GunComponent>(item))
            return false;

        var attempt = new DisarmAttemptEvent(target, ent, item);
        RaiseLocalEvent(item, attempt);
        RaiseLocalEvent(target, attempt);
        if (attempt.Cancelled)
            return false;

        var cost = ent.Comp.Skill.DisarmCost;
        if (!HasStamina(ent, cost))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-disarm-tired"), ent, ent, PopupType.MediumCaution);
            return true;
        }

        if (ent.Comp.Skill.DisarmTime <= TimeSpan.Zero)
            return TakeAway(ent, target, item);

        // Slow: they see it coming and can step away.
        var doAfter = new DoAfterArgs(EntityManager, ent, ent.Comp.Skill.DisarmTime, new CloseCombatDisarmDoAfterEvent(), ent, target, item)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnHandChange = true,
        };
        if (_doAfter.TryStartDoAfter(doAfter))
        {
            var what = Name(item);
            _popup.PopupEntity(Loc.GetString("close-combat-disarm-start-user", ("target", Identity.Entity(target, EntityManager)), ("weapon", what)),
                ent, ent, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("close-combat-disarm-start-target", ("user", Identity.Entity(ent, EntityManager)), ("weapon", what)),
                target, target, PopupType.MediumCaution);
        }
        return true;
    }

    private void OnDisarmDone(Entity<CloseCombatComponent> ent, ref CloseCombatDisarmDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target || args.Used is not { } item
            || TerminatingOrDeleted(item) || !_hands.IsHolding(target, item) || !HasStamina(ent, ent.Comp.Skill.DisarmCost))
            return;
        args.Handled = true;
        TakeAway(ent, target, item);
    }

    private bool TakeAway(Entity<CloseCombatComponent> ent, EntityUid target, EntityUid item)
    {
        if (!TryComp<HandsComponent>(ent, out var hands) || hands.ActiveHand is not { IsEmpty: true } hand)
            return false;

        var cost = ent.Comp.Skill.DisarmCost;
        var me = Identity.Entity(ent, EntityManager);
        var them = Identity.Entity(target, EntityManager);
        var name = Name(item);
        if (!TakeItem(ent, target, item, hand))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-disarm-fail", ("target", them), ("weapon", name)), ent, ent, PopupType.Medium);
            return true;
        }

        if (cost > 0)
            _stamina.TakeStaminaDamage(ent, cost, visual: false);
        _audio.PlayPvs(CatchSound, ent);
        Tell(ent, target, "disarm", ("user", me), ("target", them), ("weapon", name));
        _adminLog.Add(LogType.DisarmedAction, LogImpact.Medium,
            $"{ToPrettyString(ent):user} took {ToPrettyString(item):tool} out of the hands of {ToPrettyString(target):target}");

        if (!HasComp<GunComponent>(item) || !_hands.IsHolding(ent.Owner, item))
            return true;

        ent.Comp.WhipGun = item;
        ent.Comp.WhipUntil = _timing.CurTime + WhipTime;
        Dirty(ent);
        // The Director is already aiming: a two-handed gun is in both hands at once.
        if (ent.Comp.Skill.Master && TryComp<WieldableComponent>(item, out var wield) && !wield.Wielded)
            _wieldable.TryWield(item, wield, ent);
        return true;
    }

    private bool Whip(Entity<CloseCombatComponent> ent, EntityUid target, EntityUid gun)
    {
        var caught = new MeleeCatchAttemptEvent(ent, gun);
        RaiseLocalEvent(target, ref caught);
        if (caught.Caught)
            return true;

        if (SlipsAway(ent, target))
        {
            Tell(ent, target, "whip-miss", ("user", Identity.Entity(ent, EntityManager)),
                ("target", Identity.Entity(target, EntityManager)), ("weapon", Name(gun)));
            return true;
        }

        var isLong = HasComp<WieldableComponent>(gun);
        var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = FixedPoint2.New(isLong ? 18 : 12) } };
        _damage.TryChangeDamage(target, damage, origin: ent);
        _audio.PlayPvs(WhipSound, target);

        // A long gun is a slower swing.
        if (isLong && TryComp<MeleeWeaponComponent>(ent, out var melee))
        {
            melee.NextAttack += TimeSpan.FromSeconds(0.6);
            Dirty(ent, melee);
        }

        var down = isLong && ent.Comp.Skill.Master && _stun.TryKnockdown(target, WhipDown, true);
        if (!down)
            _stun.TrySlowdown(target, StaggerTime, true, 0.5f, 0.5f);
        Momentum(ent);
        Tell(ent, target, down ? "whip-down" : "whip", ("user", Identity.Entity(ent, EntityManager)),
            ("target", Identity.Entity(target, EntityManager)), ("weapon", Name(gun)));
        _adminLog.Add(LogType.MeleeHit, LogImpact.Medium,
            $"{ToPrettyString(ent):user} whipped {ToPrettyString(target):target} with {ToPrettyString(gun):tool}");
        return true;
    }

    #endregion

    #region Pressure point and wall slam

    private bool PressurePoint(Entity<CloseCombatComponent> ent, EntityUid target)
    {
        var side = CompOrNull<TargetingComponent>(ent)?.Target switch
        {
            TargetBodyPart.LeftArm or TargetBodyPart.LeftHand => HandLocation.Left,
            TargetBodyPart.RightArm or TargetBodyPart.RightHand => HandLocation.Right,
            _ => HandLocation.Middle,
        };
        if (side == HandLocation.Middle || _timing.CurTime < ent.Comp.NextPressurePoint || !NumbHand(ent, target, side))
            return false;

        ent.Comp.NextPressurePoint = _timing.CurTime + TimeSpan.FromSeconds(1);
        _damage.TryChangeDamage(target, new DamageSpecifier { DamageDict = { ["Blunt"] = 2 } }, origin: ent);
        Momentum(ent);
        _audio.PlayPvs(CatchSound, target);
        Tell(ent, target, "numb", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
        return true;
    }

    private bool NumbHand(EntityUid user, EntityUid target, HandLocation side)
    {
        foreach (var hand in _hands.EnumerateHands(target).ToArray())
        {
            if (hand.Location != side)
                continue;
            if (hand.HeldEntity != null && !_hands.TryDrop(target, hand, checkActionBlocker: false)
                || !_virtual.TrySpawnVirtualItem(user, target, out var block))
                return false;
            EnsureComp<UnremoveableComponent>(block.Value);
            _hands.DoPickup(target, hand, block.Value);
            EnsureComp<NumbArmsComponent>(target).Blocks[block.Value] = _timing.CurTime + NumbTime;
            return true;
        }
        return false;
    }

    private void OnNumbShutdown(Entity<NumbArmsComponent> ent, ref ComponentShutdown args)
    {
        foreach (var block in ent.Comp.Blocks.Keys)
        {
            if (!TerminatingOrDeleted(block))
                QueueDel(block);
        }
    }

    private bool WallSlam(Entity<CloseCombatComponent> ent, EntityUid target)
    {
        if (HasComp<DirectorMusclesComponent>(target))
            return false;

        var from = _transform.GetMapCoordinates(target);
        var dir = from.Position - _transform.GetWorldPosition(ent);
        if (dir.LengthSquared() < 0.0001f)
            return false;

        var wall = _physics.IntersectRay(from.MapId, new CollisionRay(from.Position, Vector2.Normalize(dir),
                (int) CollisionGroup.Impassable), 1f, target, false)
            .Any(hit => TryComp<PhysicsComponent>(hit.HitEntity, out var body) && body.BodyType == BodyType.Static);
        if (!wall)
            return false;

        _damage.TryChangeDamage(target, new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } }, origin: ent);
        _stun.TryParalyze(target, SlamStun, true);
        Momentum(ent);
        _audio.PlayPvs(WhipSound, target);
        Tell(ent, target, "slam", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(target, EntityManager)));
        return true;
    }

    #endregion

    #region Throwing people and weapons

    /// <summary>Throws the person you hold by the chest into someone else: both go down.</summary>
    public bool TryThrowInto(Entity<CloseCombatComponent> ent, EntityUid held, EntityUid target)
    {
        if (!ent.Comp.Skill.Master || held == target || target == ent.Owner
            || !TryComp<CyberHostageComponent>(held, out var hold) || hold.Holder != ent.Owner
            || hold.Part is not (TargetBodyPart.Torso or TargetBodyPart.Groin)
            || !_interaction.InRangeUnobstructed(ent.Owner, target, ThrowIntoRange))
            return false;

        if (InPowerArmor(held))
        {
            _popup.PopupEntity(Loc.GetString("close-combat-too-heavy", ("target", Identity.Entity(held, EntityManager))), ent, ent, PopupType.Medium);
            return true;
        }

        _hostages.EndHold(ent, held);
        var thrown = EnsureComp<ThrownIntoComponent>(held);
        thrown.Target = target;
        thrown.Thrower = ent;
        thrown.End = _timing.CurTime + TimeSpan.FromSeconds(1.5);
        var dir = _transform.GetWorldPosition(target) - _transform.GetWorldPosition(held);
        _throwing.TryThrow(held, dir, 10f, ent, recoil: false);
        _stun.TryKnockdown(held, KnockTogether, true);
        Tell(ent, held, "throw", ("user", Identity.Entity(ent, EntityManager)), ("target", Identity.Entity(held, EntityManager)),
            ("other", Identity.Entity(target, EntityManager)));
        _adminLog.Add(LogType.MeleeHit, LogImpact.Medium,
            $"{ToPrettyString(ent):user} threw {ToPrettyString(held):target} into {ToPrettyString(target):other}");
        return true;
    }

    public static readonly TimeSpan KnockTogether = TimeSpan.FromSeconds(3);

    // A melee weapon with an edge or a point sticks in whoever it hits, for this throw only.
    private void OnBeforeThrow(Entity<CloseCombatComponent> ent, ref BeforeThrowEvent args)
    {
        var item = args.ItemUid;
        if (args.Cancelled || !ent.Comp.Skill.Master || HasComp<EmbeddableProjectileComponent>(item) || HasComp<GunComponent>(item)
            || !TryComp<MeleeWeaponComponent>(item, out var melee)
            || !melee.Damage.DamageDict.Any(d => d.Key is "Slash" or "Piercing" && d.Value > 0))
            return;

        EnsureComp<EmbeddableProjectileComponent>(item);
        EnsureComp<StickingThrowComponent>(item).CheckAt = _timing.CurTime + TimeSpan.FromSeconds(1.5);
    }

    #endregion

    private void UpdateMoves(TimeSpan now)
    {
        var numb = EntityQueryEnumerator<NumbArmsComponent>();
        while (numb.MoveNext(out var uid, out var comp))
        {
            foreach (var (block, end) in comp.Blocks.ToArray())
            {
                if (now < end)
                    continue;
                comp.Blocks.Remove(block);
                if (!TerminatingOrDeleted(block))
                    QueueDel(block);
            }
            if (comp.Blocks.Count == 0)
                RemCompDeferred<NumbArmsComponent>(uid);
        }

        var thrown = EntityQueryEnumerator<ThrownIntoComponent>();
        while (thrown.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(comp.Target) || now >= comp.End)
            {
                RemCompDeferred<ThrownIntoComponent>(uid);
                continue;
            }
            if (!_transform.InRange(Transform(uid).Coordinates, Transform(comp.Target).Coordinates, 1f))
                continue;

            RemCompDeferred<ThrownIntoComponent>(uid);
            _stun.TryKnockdown(uid, KnockTogether, true);
            _stun.TryKnockdown(comp.Target, KnockTogether, true);
            _audio.PlayPvs(WhipSound, uid);
            _popup.PopupEntity(Loc.GetString("close-combat-thrown-into-you"), comp.Target, comp.Target, PopupType.LargeCaution);
        }

        var sticking = EntityQueryEnumerator<StickingThrowComponent, EmbeddableProjectileComponent>();
        while (sticking.MoveNext(out var uid, out var comp, out var embed))
        {
            if (now < comp.CheckAt || embed.Target != null || HasComp<ThrownItemComponent>(uid))
                continue;
            RemCompDeferred<EmbeddableProjectileComponent>(uid);
            RemCompDeferred<StickingThrowComponent>(uid);
        }
    }
}
