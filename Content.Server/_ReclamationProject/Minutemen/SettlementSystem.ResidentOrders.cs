using System.Numerics;
using Content.Server.Gatherable;
using Content.Server.Gatherable.Components;
using Content.Server.Mining.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Shared._ReclamationProject.Minutemen;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Actions.Events;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Mind.Components;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Sound.Components;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class SettlementEscortLeaderComponent : Component
{
    public readonly HashSet<EntityUid> Escorts = new();
}

public sealed partial class SettlementSystem
{
    [Dependency] private readonly NPCSteeringSystem _residentSteering = default!;
    [Dependency] private readonly ScribeFieldTurretSystem _fieldSentries = default!;
    [Dependency] private readonly NpcFactionSystem _residentFactions = default!;
    [Dependency] private readonly EntityLookupSystem _residentLookup = default!;
    [Dependency] private readonly SharedMapSystem _residentMap = default!;
    [Dependency] private readonly IGameTiming _residentClock = default!;
    [Dependency] private readonly IPrototypeManager _residentPrototypes = default!;
    [Dependency] private readonly GatherableSystem _residentGathering = default!;
    [Dependency] private readonly TagSystem _residentTags = default!;
    [Dependency] private readonly TurfSystem _residentTurf = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _residentMelee = default!;
    private const int PostedMiningRadius = 4;
    private const float MiningReach = 1.6f;
    private static readonly Vector2i[] MiningSides = { new(0, 1), new(1, 0), new(0, -1), new(-1, 0) };
    private TimeSpan _nextResidentDecision;

    private void InitializeResidents()
    {
        SubscribeLocalEvent<SettlementResidentComponent, MapInitEvent>(OnResidentInit);
        SubscribeLocalEvent<SettlementResidentComponent, DamageChangedEvent>(OnResidentHurt);
        SubscribeLocalEvent<SettlementResidentComponent, AttackedEvent>((uid, _, args) => AlertIfResident(uid, args.User));
        SubscribeLocalEvent<SettlementResidentComponent, DisarmAttemptEvent>((uid, _, args) => AlertIfResident(uid, args.DisarmerUid));
        SubscribeLocalEvent<SettlementResidentComponent, RestraintStartedEvent>(OnResidentRestrained);
        SubscribeLocalEvent<SettlementResidentComponent, PullAttemptEvent>(OnResidentGrabbed);
        SubscribeLocalEvent<SettlementResidentComponent, PullStartedMessage>(OnResidentPullStarted);
        SubscribeLocalEvent<SettlementResidentComponent, PullStoppedMessage>(OnResidentPullStopped);
        SubscribeLocalEvent<SettlementResidentComponent, AttemptShootEvent>(OnResidentAttemptShoot);
        SubscribeLocalEvent<SettlementResidentComponent, AmmoShotEvent>(OnResidentShot);
        SubscribeLocalEvent<SettlementResidentComponent, MobStateChangedEvent>(OnResidentState);
        SubscribeLocalEvent<SettlementResidentComponent, EntityTerminatingEvent>(OnResidentRemoved);
        SubscribeLocalEvent<SettlementResidentComponent, GetVerbsEvent<AlternativeVerb>>(OnResidentOrders);
        SubscribeLocalEvent<SettlementEscortLeaderComponent, DamageChangedEvent>(OnEscortLeaderHurt);
        SubscribeLocalEvent<SettlementBeaconComponent, InteractHandEvent>(OnRescueHandIn);
        SubscribeLocalEvent<SettlementBeaconComponent, GetVerbsEvent<AlternativeVerb>>(OnRescueVerb);
    }

    private void OnResidentInit(Entity<SettlementResidentComponent> ent, ref MapInitEvent args)
    {
        RemComp<SpamEmitSoundComponent>(ent);
        if (!ent.Comp.HomePosition.IsValid(EntityManager))
            ent.Comp.HomePosition = Transform(ent).Coordinates;
    }

    private bool Alive(EntityUid uid) => !TerminatingOrDeleted(uid) &&
        TryComp<MobStateComponent>(uid, out var state) && state.CurrentState == MobState.Alive;

    public bool IsForged(EntityUid user) => HasSettlementJob(user, "Forged");

    private bool HasSettlementJob(EntityUid user, string department) =>
        TryComp<MindContainerComponent>(user, out var mind) &&
        EntityManager.System<SharedJobSystem>().MindTryGetJob(mind.Mind, out _, out var job) &&
        _residentPrototypes.Index<DepartmentPrototype>(department).Roles.Contains(job.ID);

    private bool IsMinutemen(EntityUid uid) => _fieldSentries.IsAlly(uid, FieldSentryFaction.Minutemen);

    private bool CanFight(SettlementResidentComponent resident, EntityUid attacker) =>
        Alive(attacker) && !HasComp<SettlementResidentComponent>(attacker) && !IsMinutemen(attacker) &&
        (!resident.Branded || !IsForged(attacker));

    public bool BrandingInProgress(SettlementResidentComponent resident) =>
        resident.BrandingAttempt is {} attempt && _delays.GetStatus(attempt) == DoAfterStatus.Running;

    public void HoldResidentForBrandProcedure(Entity<SettlementResidentComponent> ent, DoAfterId? attempt)
    {
        ent.Comp.BrandingAttempt = attempt;
        ent.Comp.WanderDestination = null;
        _residentSteering.Unregister(ent, force: true);
        RemComp<NPCRangedCombatComponent>(ent);
    }

    private void OnResidentAttemptShoot(Entity<SettlementResidentComponent> ent, ref AttemptShootEvent args)
    {
        if (!TryComp<NPCRangedCombatComponent>(ent, out var gun) || !CanFight(ent.Comp, gun.Target) || BrandingInProgress(ent.Comp))
            args.Cancelled = true;
    }

    private void OnResidentShot(EntityUid uid, SettlementResidentComponent resident, AmmoShotEvent args)
    {
        foreach (var projectile in args.FiredProjectiles)
            EnsureComp<FieldSentryRoundComponent>(projectile).Defends = FieldSentryFaction.Minutemen;
    }

    public void AlertIfResident(EntityUid uid, EntityUid attacker)
    {
        if (!TryComp<SettlementResidentComponent>(uid, out var resident) || !CanFight(resident, attacker))
            return;
        if (resident.Home is {} home && TryComp<SettlementBeaconComponent>(home, out var beacon) && Working(home))
            SignalResidentDistress(home, beacon);
        resident.Attacker = attacker;
        resident.AggroUntil = _residentClock.CurTime + TimeSpan.FromSeconds(20);
        var residents = EntityQueryEnumerator<SettlementResidentComponent, MobStateComponent>();
        while (residents.MoveNext(out var ally, out var neighbor, out var state))
        {
            if (ally == uid || state.CurrentState != MobState.Alive || neighbor.Branded && IsForged(attacker))
                continue;
            var sameCamp = resident.Home != null && resident.Home == neighbor.Home;
            if (sameCamp ? !Near(ally, uid, HomeRadius * 2) : !Near(ally, uid, HomeRadius))
                continue;
            neighbor.Attacker = attacker;
            neighbor.AggroUntil = resident.AggroUntil;
        }
    }

    private void OnResidentHurt(Entity<SettlementResidentComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased && args.Origin is {} attacker)
            AlertIfResident(ent, attacker);
    }

    private void OnResidentRestrained(Entity<SettlementResidentComponent> ent, ref RestraintStartedEvent args)
        => AlertIfResident(ent, args.User);

    private void OnResidentGrabbed(EntityUid uid, SettlementResidentComponent resident, PullAttemptEvent args)
    {
        if (args.PulledUid != uid || !Alive(uid) ||
            HasSettlementJob(args.PullerUid, resident.Branded ? "Forged" : "Minutemen"))
            return;
        args.Cancelled = true;
        if (!CanFight(resident, args.PullerUid))
            return;
        AlertIfResident(uid, args.PullerUid);
        if (_residentClock.CurTime < resident.NextPunch)
            return;
        resident.NextPunch = _residentClock.CurTime + TimeSpan.FromSeconds(2);
        _damage.TryChangeDamage(args.PullerUid, new DamageSpecifier { DamageDict = { ["Blunt"] = 5 } }, origin: uid);
        _popup.PopupEntity(Loc.GetString("mm-settler-break-free"), uid, args.PullerUid);
    }

    private void OnResidentPullStarted(EntityUid uid, SettlementResidentComponent resident, PullStartedMessage args)
    {
        if (args.PulledUid != uid)
            return;
        resident.WanderDestination = null;
        _residentSteering.Unregister(uid, force: true);
        RemComp<NPCRangedCombatComponent>(uid);
    }

    private void OnResidentPullStopped(EntityUid uid, SettlementResidentComponent resident, PullStoppedMessage args)
    {
        if (args.PulledUid == uid && resident.Branded && resident.Leader == null && !TerminatingOrDeleted(uid))
            resident.Post = Transform(uid).Coordinates;
    }

    private void OnResidentState(Entity<SettlementResidentComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
        {
            RemComp<NPCRangedCombatComponent>(ent);
            _residentSteering.Unregister(ent, force: true);
        }
        // A vacant slot may have been filled while this resident was dead. Revival still works.
        if (args.OldMobState != MobState.Dead || ent.Comp.Home is not {} home)
            return;
        var others = 0;
        var residents = AllEntityQuery<SettlementResidentComponent, MobStateComponent>();
        while (residents.MoveNext(out var id, out var other, out var state))
            if (id != ent.Owner && other.Home == home && state.CurrentState != MobState.Dead)
                others++;
        if (others >= ResidentLimit)
            ent.Comp.Home = null;
    }

    private void OnResidentRemoved(Entity<SettlementResidentComponent> ent, ref EntityTerminatingEvent args)
        => SetResidentLeader(ent, null);

    public void ChangeResidentBrand(EntityUid uid, bool branded, bool freedWithKnife)
    {
        var resident = Comp<SettlementResidentComponent>(uid);
        if (resident.Branded != branded)
        {
            resident.FreedWithKnife = !branded && freedWithKnife;
            _pulling.TryStopPull(uid);
        }
        SetResidentLeader((uid, resident), null);
        resident.Branded = branded;
        resident.BrandingAttempt = null;
        resident.Post = Transform(uid).Coordinates;
        resident.Attacker = null;
        resident.WanderDestination = null;
        RemComp<NPCRangedCombatComponent>(uid);
        _residentSteering.Unregister(uid, force: true);
    }

    private void SetResidentLeader(Entity<SettlementResidentComponent> ent, EntityUid? leader)
    {
        if (ent.Comp.Leader is {} old && TryComp<SettlementEscortLeaderComponent>(old, out var previous))
            previous.Escorts.Remove(ent);
        ent.Comp.Leader = leader;
        if (leader is {} next)
            EnsureComp<SettlementEscortLeaderComponent>(next).Escorts.Add(ent);
    }

    private void OnResidentOrders(Entity<SettlementResidentComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !ent.Comp.Branded || !Alive(ent) || !IsForged(user))
            return;
        if (ent.Comp.Leader != user)
            args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("mm-settler-follow"), Act = () => OrderResident(ent, user, true) });
        if (ent.Comp.Leader != null)
            args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("mm-settler-stay"), Act = () => OrderResident(ent, user, false) });
    }

    private void OrderResident(Entity<SettlementResidentComponent> ent, EntityUid user, bool follow)
    {
        if (!Alive(ent) || !Alive(user) || !IsForged(user) || !ent.Comp.Branded || !_interaction.InRangeUnobstructed(user, ent.Owner))
            return;
        ent.Comp.Post = Transform(ent).Coordinates;
        SetResidentLeader(ent, follow ? user : null);
        _residentSteering.Unregister(ent, force: true);
    }

    private void OnEscortLeaderHurt(Entity<SettlementEscortLeaderComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not {} attacker || !Alive(attacker) || IsForged(attacker) || IsMinutemen(attacker))
            return;
        foreach (var escort in ent.Comp.Escorts)
        {
            if (!Alive(escort) || !Near(escort, ent, 10) || !TryComp<SettlementResidentComponent>(escort, out var resident) || !CanFight(resident, attacker))
                continue;
            resident.Attacker = attacker;
            resident.AggroUntil = _residentClock.CurTime + TimeSpan.FromSeconds(20);
        }
    }

    private void UpdateResidentDecisions()
    {
        if (_residentClock.CurTime < _nextResidentDecision)
            return;
        _nextResidentDecision = _residentClock.CurTime + TimeSpan.FromSeconds(1);
        var residents = EntityQueryEnumerator<SettlementResidentComponent, MobStateComponent>();
        while (residents.MoveNext(out var uid, out var resident, out var state))
        {
            if (state.CurrentState == MobState.Alive && HasComp<ActiveNPCComponent>(uid))
                GuideResident(uid, resident);
            else if (HasComp<NPCRangedCombatComponent>(uid))
                RemComp<NPCRangedCombatComponent>(uid);
        }
    }

    private void GuideResident(EntityUid uid, SettlementResidentComponent resident)
    {
        if (_pulling.IsPulled(uid))
            return;
        if (resident.BrandingAttempt is {} attempt)
        {
            var status = _delays.GetStatus(attempt);
            if (status == DoAfterStatus.Running)
                return;
            if (status is DoAfterStatus.Cancelled or DoAfterStatus.Invalid)
                resident.BrandingAttempt = null;
        }
        var anchor = resident.HomePosition;
        var limit = HomeRadius;
        EntityUid? leader = null;
        if (resident.Branded)
        {
            anchor = resident.Post;
            limit = PostedMiningRadius;
            if (resident.Leader is {} commander)
            {
                if (Alive(commander) && IsForged(commander))
                {
                    anchor = new EntityCoordinates(commander, Vector2.Zero);
                    leader = commander;
                    limit = 6;
                }
                else
                {
                    SetResidentLeader((uid, resident), null);
                    resident.Post = anchor = Transform(uid).Coordinates;
                }
            }
        }
        else if (resident.Home is {} home && HasComp<SettlementBeaconComponent>(home))
            resident.HomePosition = anchor = Transform(home).Coordinates;
        if (!anchor.IsValid(EntityManager))
            return;
        var here = _xform.GetMapCoordinates(uid);
        var origin = _xform.ToMapCoordinates(anchor);
        if (!here.InRange(origin, limit))
        {
            RemComp<NPCRangedCombatComponent>(uid);
            if (here.MapId == origin.MapId)
                _residentSteering.Register(uid, anchor).Range = leader == null ? 0.9f : 2f;
            else if ((leader ?? (!resident.Branded ? resident.Home : null)) is {} destination &&
                     (leader != null || HasComp<SettlementBeaconComponent>(destination)))
            {
                if (EntityManager.System<MilitiaResponderSystem>().FindArrivalPosition(destination, 3) is {} arrival)
                    _xform.SetCoordinates(uid, arrival);
            }
            else
                _xform.SetCoordinates(uid, anchor);
            return;
        }

        var target = resident.Attacker;
        if (target is not {} attacker || !CanFight(resident, attacker) || resident.AggroUntil <= _residentClock.CurTime ||
            !Near(uid, attacker, 12) && !_xform.GetMapCoordinates(attacker).InRange(origin, limit))
            target = resident.Attacker = null;
        if (leader is {} owner && target == null)
        {
            foreach (var hostile in _residentFactions.GetNearbyHostiles(owner, 8))
            {
                if (!CanFight(resident, hostile) ||
                    !Near(uid, hostile, 8) || !_interaction.InRangeUnobstructed(uid, hostile, 8))
                    continue;
                target = hostile;
                break;
            }
        }
        if (target is {} enemy)
        {
            if (!Near(uid, enemy, 12))
            {
                RemComp<NPCRangedCombatComponent>(uid);
                _residentSteering.Register(uid, new EntityCoordinates(enemy, Vector2.Zero)).Range = 5f;
                return;
            }
            var ranged = EnsureComp<NPCRangedCombatComponent>(uid);
            if (ranged.Target != enemy)
            {
                ranged.Target = enemy;
                ranged.TargetInLOS = false;
                ranged.LOSAccumulator = 0;
            }
            if ((!resident.Branded || leader != null) && !Near(uid, enemy, 5) &&
                _xform.GetMapCoordinates(enemy).InRange(origin, limit - 1))
                _residentSteering.Register(uid, new EntityCoordinates(enemy, Vector2.Zero)).Range = 4f;
            else
                _residentSteering.Unregister(uid, force: true);
            return;
        }
        RemComp<NPCRangedCombatComponent>(uid);
        if (resident.Branded && MineNearby(uid, origin, leader != null ? 5 : PostedMiningRadius))
            return;
        if (resident.Branded && !here.InRange(origin, leader != null ? 3f : 0.85f))
            _residentSteering.Register(uid, anchor).Range = leader != null ? 2f : 0.65f;
        else if (!resident.Branded && WanderNearHome(uid, resident, anchor))
            return;
        else
            _residentSteering.Unregister(uid, force: true);
    }

    private bool WanderNearHome(EntityUid uid, SettlementResidentComponent resident, EntityCoordinates home)
    {
        if (_residentClock.CurTime >= resident.NextWalk)
        {
            resident.WanderDestination = null;
            resident.NextWalk = _residentClock.CurTime + TimeSpan.FromSeconds(_random.Next(10, 26));
            if (Transform(uid).GridUid is {} grid && TryComp<MapGridComponent>(grid, out var map))
            {
                var center = _residentMap.TileIndicesFor(grid, map, home);
                var index = center + new Vector2i(_random.Next(-6, 7), _random.Next(-6, 7));
                var tile = _residentMap.GetTileRef(grid, map, index);
                if (!tile.Tile.IsEmpty)
                {
                    var open = true;
                    foreach (var thing in _residentLookup.GetLocalEntitiesIntersecting(tile, -0.05f, LookupFlags.Uncontained))
                        if (TryComp<PhysicsComponent>(thing, out var body) && body.CanCollide && body.Hard)
                            open = false;
                    if (open)
                        resident.WanderDestination = _residentMap.GridTileToLocal(grid, map, index);
                }
            }
        }
        if (resident.WanderDestination is not {} dest || _xform.GetMapCoordinates(uid).InRange(_xform.ToMapCoordinates(dest), 0.8f))
            return false;
        _residentSteering.Register(uid, dest).Range = 0.6f;
        return true;
    }

    private bool MineNearby(EntityUid uid, MapCoordinates post, int radius)
    {
        var here = _xform.GetMapCoordinates(uid);
        EntityCoordinates? approach = null;
        var bestDistance = float.PositiveInfinity;
        foreach (var vein in _residentLookup.GetEntitiesInRange<OreVeinComponent>(post, radius, LookupFlags.Static))
        {
            // Wild plants also use OreVein. An unprospected rock is still mineable even if it rolled no ore.
            if (TerminatingOrDeleted(vein) || EntityManager.IsQueuedForDeletion(vein) ||
                !_residentTags.HasTag(vein.Owner, "Wall"))
                continue;
            var rock = _xform.GetMapCoordinates(vein);
            if (!rock.InRange(post, radius))
                continue;
            if (here.InRange(rock, MiningReach) && _interaction.InRangeUnobstructed(uid, vein.Owner, MiningReach))
            {
                _residentSteering.Unregister(uid, force: true);
                var xform = Transform(uid);
                var aim = Vector2.Transform(rock.Position, _xform.GetInvWorldMatrix(xform));
                if (aim.LengthSquared() > 0.001f)
                    _residentMelee.DoLunge(uid, uid, Angle.Zero, xform.LocalRotation.RotateVec(aim).Normalized(), null, predicted: false);
                if (TryComp<GatherableComponent>(vein, out var gatherable))
                    _residentGathering.Gather(vein.Owner, uid, gatherable);
                else
                    _damage.TryChangeDamage(vein, new DamageSpecifier { DamageDict = { ["Structural"] = 15 } }, origin: uid);
                return true;
            }

            // Steer to an exposed face. The rock's own tile is a solid pathfinding target.
            var veinTransform = Transform(vein);
            if (veinTransform.GridUid is not {} grid || !TryComp<MapGridComponent>(grid, out var map))
                continue;
            var center = _residentMap.TileIndicesFor(grid, map, veinTransform.Coordinates);
            foreach (var offset in MiningSides)
            {
                var tile = _residentMap.GetTileRef(grid, map, center + offset);
                var spot = _residentMap.GridTileToLocal(grid, map, tile.GridIndices);
                var coords = _xform.ToMapCoordinates(spot);
                var distance = Vector2.DistanceSquared(here.Position, coords.Position);
                if (distance >= bestDistance || !coords.InRange(post, radius) || tile.Tile.IsEmpty ||
                    _residentTurf.IsTileBlocked(tile, CollisionGroup.MobMask) ||
                    !_interaction.InRangeUnobstructed(uid, spot, radius * 2 + 1))
                    continue;
                bestDistance = distance;
                approach = spot;
            }
        }
        if (approach is not {} destination)
            return false;
        _residentSteering.Register(uid, destination).Range = 0.35f;
        return true;
    }
}
