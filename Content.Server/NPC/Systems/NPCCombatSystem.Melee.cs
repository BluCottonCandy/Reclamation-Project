using System.Numerics;
using Content.Shared.Damage;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.CombatMode;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    [Dependency] private readonly IRobustRandom _rng = default!;
    [Dependency] private readonly NPCRetaliationSystem _retaliation = default!;
    private const float TargetMeleeLostRange = 14f;

    private void InitializeMelee()
    {
        SubscribeLocalEvent<CryptidHitboxComponent, BeforeDamageChangedEvent>(OnSilverCrucifix);
        SubscribeLocalEvent<NPCMeleeCombatComponent, ComponentStartup>(OnMeleeStartup);
        SubscribeLocalEvent<NPCMeleeCombatComponent, ComponentShutdown>(OnMeleeShutdown);
    }

    private void OnSilverCrucifix(EntityUid uid, CryptidHitboxComponent hitbox, ref BeforeDamageChangedEvent args)
    {
        if (args.Origin is { } attacker && args.Damage.AnyPositive() &&
            EntityManager.System<CryptidHitboxSystem>().AreAllies(attacker, uid))
        {
            args.Cancelled = true;
            return;
        }

        if (args.Cancelled || args.Origin is not { } wielder || args.DamageSource is not { } source ||
            TerminatingOrDeleted(source) || TerminatingOrDeleted(wielder) ||
            MetaData(source).EntityPrototype?.ID != "CryptidSilverCrucifix" ||
            !args.Damage.DamageDict.TryGetValue("Blunt", out var blunt) || blunt != 40)
            return;

        hitbox.RepelledBy[wielder] = _timing.CurTime + TimeSpan.FromSeconds(3);
        TurnFromSilver(uid, wielder);
    }

    private bool AvoidsSilver(EntityUid uid, EntityUid target)
    {
        // Both ranged and melee AI must abandon an ally even if the target was cached.
        if (HasComp<CryptidHitboxComponent>(uid) &&
            EntityManager.System<CryptidHitboxSystem>().AreAllies(uid, target))
            return true;

        if (!TryComp<CryptidHitboxComponent>(uid, out var hitbox) ||
            !hitbox.RepelledBy.TryGetValue(target, out var until))
            return false;

        if (_timing.CurTime >= until || TerminatingOrDeleted(target))
        {
            hitbox.RepelledBy.Remove(target);
            return false;
        }

        TurnFromSilver(uid, target);
        return true;
    }

    private void TurnFromSilver(EntityUid uid, EntityUid wielder)
    {
        _steering.Unregister(uid, force: true);
        var xform = Transform(uid);
        var away = _transform.GetWorldPosition(xform) - _transform.GetWorldPosition(Transform(wielder));
        if (away.LengthSquared() < 0.0001f)
            away = Vector2.UnitY;
        _rotate.TryRotateTo(uid, away.ToWorldAngle(), 1f, Angle.Zero, double.MaxValue, xform);
    }

    private void OnMeleeShutdown(EntityUid uid, NPCMeleeCombatComponent component, ComponentShutdown args)
    {
        if (TryComp<CombatModeComponent>(uid, out var combatMode))
        {
            _combat.SetInCombatMode(uid, false, combatMode);
        }

        // Combat has actually ended; unlike a transient HTN movement-plan cleanup this
        // must stop steering even if an obstacle action is still active.
        _steering.Unregister(uid, force: true);
    }

    private void OnMeleeStartup(EntityUid uid, NPCMeleeCombatComponent component, ComponentStartup args)
    {
        if (TryComp<CombatModeComponent>(uid, out var combatMode))
        {
            _combat.SetInCombatMode(uid, true, combatMode);
        }
    }

    private void UpdateMelee(float frameTime)
    {
        var combatQuery = GetEntityQuery<CombatModeComponent>();
        var xformQuery = GetEntityQuery<TransformComponent>();
        var physicsQuery = GetEntityQuery<PhysicsComponent>();
        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<NPCMeleeCombatComponent, ActiveNPCComponent>();

        while (query.MoveNext(out var uid, out var comp, out _))
        {
            if (!combatQuery.TryGetComponent(uid, out var combat) || !combat.IsInCombatMode)
            {
                RemComp<NPCMeleeCombatComponent>(uid);
                continue;
            }

            Attack(uid, comp, curTime, physicsQuery, xformQuery);
        }
    }

    private void Attack(EntityUid uid, NPCMeleeCombatComponent component, TimeSpan curTime, EntityQuery<PhysicsComponent> physicsQuery, EntityQuery<TransformComponent> xformQuery)
    {
        if (AvoidsSilver(uid, component.Target))
        {
            component.Status = CombatStatus.TargetUnreachable;
            return;
        }
        component.Status = CombatStatus.Normal;

        if (!_melee.TryGetWeapon(uid, out var weaponUid, out var weapon))
        {
            component.Status = CombatStatus.NoWeapon;
            return;
        }

        if (!xformQuery.TryGetComponent(uid, out var xform) ||
            !xformQuery.TryGetComponent(component.Target, out var targetXform))
        {
            component.Status = CombatStatus.TargetUnreachable;
            return;
        }

        if (!xform.Coordinates.TryDistance(EntityManager, targetXform.Coordinates, out var distance))
        {
            component.Status = CombatStatus.TargetUnreachable;
            return;
        }

        if (distance > _retaliation.GetTargetRange(uid, component.Target, TargetMeleeLostRange))
        {
            component.Status = CombatStatus.TargetUnreachable;
            return;
        }

        if (TryComp<NPCSteeringComponent>(uid, out var steering) &&
            steering.Status == SteeringStatus.NoPath)
        {
            component.Status = CombatStatus.TargetUnreachable;
            return;
        }

        // TODO: When I get parallel operators move this as NPC combat shouldn't be handling this.
        _steering.Register(uid, new EntityCoordinates(component.Target, Vector2.Zero), steering);

        var blackboard = Comp<HTNComponent>(uid).Blackboard;
        var wideAttack = blackboard.TryGetValue<bool>("MeleeWideAttack", out var useWideAttack, EntityManager) && useWideAttack;
        var attackRange = weapon.Range * (wideAttack ? weapon.HeavyRangeModifier : 1f);
        if (distance > attackRange)
        {
            component.Status = CombatStatus.TargetOutOfRange;
            return;
        }

        if (weapon.NextAttack > curTime || !Enabled)
            return;

        if (wideAttack)
        {
            _melee.AttemptWideAttack(uid, weaponUid, weapon, component.Target);
        }
        else if (_random.Prob(component.MissChance) &&
            physicsQuery.TryGetComponent(component.Target, out var targetPhysics) &&
            targetPhysics.LinearVelocity.LengthSquared() != 0f)
        {
            _melee.AttemptLightAttackMiss(uid, weaponUid, weapon, targetXform.Coordinates.Offset(_random.NextVector2(0.5f)));
        }
        else
        {
            _melee.AttemptLightAttack(uid, weaponUid, weapon, component.Target);
        }

        if (Comp<HTNComponent>(uid).Blackboard.TryGetValue<float>("AttackDelayDeviation", out var dev, EntityManager))
            weapon.NextAttack += TimeSpan.FromSeconds(_rng.NextFloat(-dev, dev));
    }
}
