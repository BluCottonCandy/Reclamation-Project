using Content.Server.Destructible;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Climbing;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.NPC;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Tag;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Utility;
using ClimbableComponent = Content.Shared.Climbing.Components.ClimbableComponent;
using ClimbingComponent = Content.Shared.Climbing.Components.ClimbingComponent;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCSteeringSystem
{
    [Dependency] private readonly GunSystem _guns = default!;
    [Dependency] private readonly SharedDoorSystem _doors = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    /*
     * For any custom path handlers, e.g. destroying walls, opening airlocks, etc.
     * Putting it onto steering seemed easier than trying to make a custom compound task for it.
     * I also considered task interrupts although the problem is handling stuff like pathfinding overlaps
     * Ideally we could do interrupts but that's TODO.
     */

    /*
     * TODO:
     * - Add path cap
     * - Circle cast BFS in LOS to determine targets.
     * - Store last known coordinates of X targets.
     * - Require line of sight for melee
     * - Add new behavior where they move to melee target's last known position (diffing theirs and current)
     *  then do the thing like from dishonored where it gets passed to a search system that opens random stuff.
     *
     * Also need to make sure it picks nearest obstacle path so it starts smashing in front of it.
     */
    private SteeringObstacleStatus TryHandleFlags(EntityUid uid, NPCSteeringComponent component, PathPoly poly)
    {
        DebugTools.Assert(!poly.Data.IsFreeSpace);

        var layer = 0;
        var mask = 0;

        if (TryComp<FixturesComponent>(uid, out var manager))
        {
            (layer, mask) = _physics.GetHardCollision(uid, manager);
        }
        else
        {
            return SteeringObstacleStatus.Failed;
        }

        // TODO: Should cache the fact we're doing this somewhere.
        // See https://github.com/space-wizards/space-station-14/issues/11475
        if ((poly.Data.CollisionLayer & mask) != 0x0 ||
            (poly.Data.CollisionMask & layer) != 0x0)
        {
            var id = component.DoAfterId;

            // Still doing what we were doing before.
            var doAfterStatus = _doAfter.GetStatus(id);

            switch (doAfterStatus)
            {
                case DoAfterStatus.Running:
                    return SteeringObstacleStatus.Continuing;
                case DoAfterStatus.Cancelled:
                    return SteeringObstacleStatus.Failed;
            }

            var obstacleEnts = new List<EntityUid>();

            GetObstacleEntities(poly, mask, layer, obstacleEnts);
            var isDoor = (poly.Data.Flags & PathfindingBreadcrumbFlag.Door) != 0x0;
            var isAccessRequired = (poly.Data.Flags & PathfindingBreadcrumbFlag.Access) != 0x0;
            var isClimbable = (poly.Data.Flags & PathfindingBreadcrumbFlag.Climb) != 0x0;
            if (obstacleEnts.Count == 0)
                return SteeringObstacleStatus.Completed;

            if (isDoor)
            {
                foreach (var ent in obstacleEnts)
                {
                    if (!TryComp<DoorComponent>(ent, out var door) || door.State == DoorState.Open)
                        continue;
                    if (door.State == DoorState.Opening)
                        return SteeringObstacleStatus.Continuing;

                    if (door.BumpOpen && _tags.HasTag(uid, SharedDoorSystem.DoorBumpTag) &&
                        _doors.TryOpen(ent, door, uid, quiet: true))
                        return SteeringObstacleStatus.Continuing;

                    if (!isAccessRequired && !door.BumpOpen && (component.Flags & PathFlags.Interact) != 0)
                    {
                        _interaction.InteractionActivate(uid, ent);
                        if (door.State is DoorState.Open or DoorState.Opening)
                            return SteeringObstacleStatus.Continuing;
                    }

                    if ((component.Flags & PathFlags.Prying) != 0 && _pryingSystem.TryPry(ent, uid, out id, uid))
                    {
                        component.DoAfterId = id;
                        return SteeringObstacleStatus.Continuing;
                    }
                }
            }

            if ((component.Flags & PathFlags.Smashing) != 0)
            {
                foreach (var ent in obstacleEnts)
                {
                    if (_pathfindingSystem.CanSmash(ent))
                        return AttackBlocker(uid, component, ent);
                }
            }
            // Try climbing obstacles only when the entity can actually perform the
            // climb.  Without this guard a stale NavClimb flag prevents smash fallback.
            if ((component.Flags & PathFlags.Climbing) != 0x0 &&
                     isClimbable &&
                     TryComp<ClimbingComponent>(uid, out var climbing))
            {
                if (climbing.IsClimbing)
                {
                    return SteeringObstacleStatus.Completed;
                }
                else if (climbing.NextTransition != null)
                {
                    return SteeringObstacleStatus.Continuing;
                }

                var climbableQuery = GetEntityQuery<ClimbableComponent>();

                // Get the relevant obstacle
                foreach (var ent in obstacleEnts)
                {
                    if (climbableQuery.TryGetComponent(ent, out var table) &&
                        _climb.CanVault(table, uid, uid, out _) &&
                        _climb.TryClimb(uid, uid, ent, out id, table, climbing))
                    {
                        component.DoAfterId = id;
                        return SteeringObstacleStatus.Continuing;
                    }
                }
            }

            return SteeringObstacleStatus.Failed;
        }

        return SteeringObstacleStatus.Completed;
    }

    private void OnBreachDamage(EntityUid uid, DestructibleComponent component, DamageModifyEvent args)
    {
        // A feral ghoul deals 7 slash, but even a wooden wall subtracts 10 per hit.
        // A landed breach strike can chip structural material when the whole hit was absorbed.
        if (args.Origin is { } actor && TryComp<NPCSteeringComponent>(actor, out var steering) &&
            steering.BreachTarget == uid && args.Damage.GetTotal() == 0 &&
            TryComp<DamageableComponent>(uid, out var damageable) && damageable.Damage.DamageDict.ContainsKey("Structural"))
            args.Damage.DamageDict["Structural"] = 1;
    }

    private SteeringObstacleStatus AttackBlocker(EntityUid uid, NPCSteeringComponent steering, EntityUid blocker)
    {
        if (!_melee.TryGetWeapon(uid, out var weapon, out var melee))
        {
            weapon = uid;
            TryComp<MeleeWeaponComponent>(uid, out melee);
        }

        if (melee != null && TryComp<CombatModeComponent>(uid, out var combat))
        {
            if (!_interaction.InRangeUnobstructed(uid, blocker, _melee.GetMeleeReach(uid, melee), useCenterRange: false))
                return SteeringObstacleStatus.Approaching;
            if (melee.NextAttack > _timing.CurTime)
                return SteeringObstacleStatus.Continuing;

            var wasInCombat = _combat.IsInCombatMode(uid, combat);
            _combat.SetInCombatMode(uid, true, combat);
            steering.BreachTarget = blocker;
            try
            {
                var hit = _melee.AttemptLightAttack(uid, weapon, melee, blocker);
                return hit ? SteeringObstacleStatus.Continuing : SteeringObstacleStatus.Failed;
            }
            finally
            {
                steering.BreachTarget = null;
                _combat.SetInCombatMode(uid, wasInCombat, combat);
            }
        }

        if (!_guns.TryGetGun(uid, out var gunUid, out var gun))
            return SteeringObstacleStatus.Failed;
        if (gun.NextFire > _timing.CurTime)
            return SteeringObstacleStatus.Continuing;

        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(gunUid, ref ammo);
        if (ammo.Count == 0 || !_guns.CanShoot(gun))
            return SteeringObstacleStatus.Failed;

        _guns.AttemptShoot(uid, gunUid, gun, Transform(blocker).Coordinates);
        return SteeringObstacleStatus.Continuing;
    }

    private void GetObstacleEntities(PathPoly poly, int mask, int layer, List<EntityUid> ents)
    {
        var candidates = _entSetPool.Get();
        _lookup.GetLocalEntitiesIntersecting(poly.GraphUid, poly.Box.Enlarged(-0.04f), candidates,
            LookupFlags.Dynamic | LookupFlags.Static);
        foreach (var ent in candidates)
        {
            if (_physicsQuery.TryGetComponent(ent, out var body) && body.Hard && body.CanCollide &&
                ((body.CollisionMask & layer) != 0 || (body.CollisionLayer & mask) != 0))
                ents.Add(ent);
        }
        _entSetPool.Return(candidates);
    }

    private enum SteeringObstacleStatus : byte
    {
        Approaching,
        Completed,
        Failed,
        Continuing
    }
}
