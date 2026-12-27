using System.Linq;
using System.Numerics;
using Content.Server.GameTicking;
using Content.Server._Misfits.Movement;
using Content.Server.Movement.Components;
using Content.Server.Movement.Systems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.CCVar;
using Content.Shared._Misfits.Weapons.Ranged.Prediction;
using Content.Shared.Damage.Components;
using Content.Shared.GameTicking;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.Weapons.Ranged.Prediction;

public sealed class GunPredictionSystem : SharedGunPredictionSystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly GunSystem _gun = default!;
    [Dependency] private readonly LagCompensationSystem _lagCompensation = default!;
    [Dependency] private readonly ServerMisfitsLagCompensationSystem _lagTicks = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SharedProjectileSystem _projectile = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private readonly Dictionary<(Guid, int), EntityUid> _predicted = new();
    private readonly List<(PredictedProjectileHitEvent Event, ICommonSession Player)> _predictedHits = [];
    private bool _preventCollision;
    private bool _logHits;
    private float _coordinateDeviation;
    private float _lowestCoordinateDeviation;
    private float _aabbEnlargement;

    private EntityQuery<FixturesComponent> _fixturesQuery;
    private EntityQuery<LagCompensationComponent> _lagCompensationQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<ProjectileComponent> _projectileQuery;
    private EntityQuery<PredictedProjectileServerComponent> _predictedProjectileServerQuery;
    private EntityQuery<TransformComponent> _transformQuery;

    public override void Initialize()
    {
        base.Initialize();

        // #Reclamation Project - reported hits count before the bullet moves on, into the wall behind the target.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));

        _fixturesQuery = GetEntityQuery<FixturesComponent>();
        _lagCompensationQuery = GetEntityQuery<LagCompensationComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _projectileQuery = GetEntityQuery<ProjectileComponent>();
        _predictedProjectileServerQuery = GetEntityQuery<PredictedProjectileServerComponent>();
        _transformQuery = GetEntityQuery<TransformComponent>();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        SubscribeNetworkEvent<RequestShootEvent>(OnShootRequest);
        SubscribeNetworkEvent<PredictedProjectileHitEvent>(OnPredictedProjectileHit);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnSendLinearVelocityAll);

        SubscribeLocalEvent<PredictedProjectileServerComponent, MapInitEvent>(OnPredictedMapInit);
        SubscribeLocalEvent<PredictedProjectileServerComponent, ComponentRemove>(OnPredictedRemove);
        SubscribeLocalEvent<PredictedProjectileServerComponent, EntityTerminatingEvent>(OnPredictedRemove);
        SubscribeLocalEvent<PredictedProjectileServerComponent, PreventCollideEvent>(OnPredictedPreventCollide);

        Subs.CVar(_config, CVars.MaxLinVelocity, OnSendLinearVelocityAll);
        Subs.CVar(_config, PerformanceCVars.GunPredictionPreventCollision, v => _preventCollision = v, true);
        Subs.CVar(_config, PerformanceCVars.GunPredictionLogHits, v => _logHits = v, true);
        Subs.CVar(_config, PerformanceCVars.GunPredictionCoordinateDeviation, v => _coordinateDeviation = v, true);
        Subs.CVar(_config, PerformanceCVars.GunPredictionLowestCoordinateDeviation, v => _lowestCoordinateDeviation = v, true);
        Subs.CVar(_config, PerformanceCVars.GunPredictionAabbEnlargement, v => _aabbEnlargement = v, true);

        _player.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _predicted.Clear();
        OnSendLinearVelocityAll(ev);
    }

    private void OnShootRequest(RequestShootEvent ev, EntitySessionEventArgs args)
    {
        // #Reclamation Project - first, or lasers are judged by where the target was at the shooter's previous shot.
        if (ev.LastRealTick is { } tick)
            _lagTicks.SetLastRealTick(args.SenderSession.UserId, tick - 1);

        _gun.ShootRequested(ev.Gun, ev.Coordinates, ev.Target, ev.Shot, args.SenderSession);
    }

    private void OnPredictedMapInit(Entity<PredictedProjectileServerComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Shooter == null)
            return;

        _predicted[(ent.Comp.Shooter.UserId.UserId, ent.Comp.ClientId)] = ent;
    }

    public void RegisterPredictedProjectile(EntityUid uid, PredictedProjectileServerComponent comp)
    {
        if (comp.Shooter == null)
            return;

        comp.Origin = _transform.GetMapCoordinates(uid);
        _predicted[(comp.Shooter.UserId.UserId, comp.ClientId)] = uid;
    }

    private void OnPredictedRemove<T>(Entity<PredictedProjectileServerComponent> ent, ref T args)
    {
        if (ent.Comp.Shooter == null)
            return;

        _predicted.Remove((ent.Comp.Shooter.UserId.UserId, ent.Comp.ClientId));
    }

    private void OnPredictedProjectileHit(PredictedProjectileHitEvent ev, EntitySessionEventArgs args)
    {
        _predictedHits.Add((ev, args.SenderSession));
    }

    private void OnSendLinearVelocityAll<T>(T ev)
    {
        if (_net.IsClient)
            return;

        RaiseNetworkEvent(new MaxLinearVelocityMsg(_config.GetCVar(CVars.MaxLinVelocity)));
    }

    private void OnPredictedPreventCollide(Entity<PredictedProjectileServerComponent> ent, ref PreventCollideEvent args)
    {
        if (!_preventCollision || args.Cancelled)
            return;

        var other = args.OtherEntity;
        if (!_lagCompensationQuery.TryComp(other, out var otherLagComp) ||
            !_fixturesQuery.TryComp(other, out var otherFixtures) ||
            !_transformQuery.TryComp(other, out var otherTransform) ||
            !_physicsQuery.TryComp(ent, out var entPhysics))
        {
            return;
        }

        if (!Collides((ent, ent, entPhysics),
                (other, otherLagComp, otherFixtures, args.OtherBody, otherTransform),
                null))
        {
            args.Cancelled = true;
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e)
    {
        if (e.NewStatus != SessionStatus.Connected && e.NewStatus != SessionStatus.InGame)
            return;

        RaiseNetworkEvent(new MaxLinearVelocityMsg(_config.GetCVar(CVars.MaxLinVelocity)), e.Session.Channel);
    }

    private bool Collides(
        Entity<PredictedProjectileServerComponent, PhysicsComponent> projectile,
        Entity<LagCompensationComponent, FixturesComponent, PhysicsComponent, TransformComponent> other,
        MapCoordinates? clientCoordinates,
        GameTick? seenTick = null)
    {
        var projectileCoordinates = _transform.GetMapCoordinates(projectile);
        var projectilePosition = projectileCoordinates.Position;

        MapCoordinates otherMapCoordinates;
        MapCoordinates lowestCoordinate;
        // A valid view tick supersedes both ping estimates. Only scan history once.
        if (seenTick is { } seen && seen <= _timing.CurTick)
        {
            otherMapCoordinates = _transform.ToMapCoordinates(_lagCompensation.GetCoordinatesAngle(other, seen - 1, other.Comp4).Coordinates);
            lowestCoordinate = otherMapCoordinates;
        }
        else
        {
            lowestCoordinate = default;
            var otherCoordinates = EntityCoordinates.Invalid;
            var ping = projectile.Comp1.Shooter?.Ping ?? 0;
            var sentTicks = Math.Max(1, (uint) Math.Ceiling(ping * 1.5 / 1000f * _timing.TickRate));
            var pingTicks = Math.Max(1, (uint) Math.Ceiling(ping / 1000f * _timing.TickRate));
            var sentTick = _timing.CurTick - sentTicks;
            var lowestTick = sentTick - pingTicks;

            foreach (var pos in other.Comp1.Positions)
            {
                otherCoordinates = pos.Coordinates;
                if (pos.Tick >= sentTick)
                    break;

                if (lowestCoordinate == default && pos.Tick >= lowestTick)
                    lowestCoordinate = _transform.ToMapCoordinates(pos.Coordinates);
            }

            otherMapCoordinates = otherCoordinates == default
                ? _transform.GetMapCoordinates(other)
                : _transform.ToMapCoordinates(otherCoordinates);
        }

        if (clientCoordinates != null &&
            (clientCoordinates.Value.InRange(otherMapCoordinates, _coordinateDeviation) ||
             clientCoordinates.Value.InRange(lowestCoordinate, _lowestCoordinateDeviation)))
        {
            otherMapCoordinates = clientCoordinates.Value;
        }

        var transform = new Transform(otherMapCoordinates.Position, 0);
        var bounds = new Box2(transform.Position, transform.Position);

        foreach (var fixture in other.Comp2.Fixtures.Values)
        {
            if ((fixture.CollisionLayer & projectile.Comp2.CollisionMask) == 0)
                continue;

            for (var i = 0; i < fixture.Shape.ChildCount; i++)
            {
                var aabb = fixture.Shape.ComputeAABB(transform, i);
                bounds = bounds.Union(aabb);
            }
        }

        bounds = bounds.Enlarged(_aabbEnlargement);
        if (bounds.Contains(projectilePosition))
            return true;

        var projectileVelocity = _physics.GetLinearVelocity(projectile, projectile.Comp2.LocalCenter);
        // #Reclamation Project - a fast bullet flies 2 tiles or more between two updates, so check its whole path instead
        // of a point or two: up to 2 updates ahead, and back to where it was fired (or a little, if something turned it).
        var step = projectileVelocity / _timing.TickRate;
        var flown = projectilePosition - projectile.Comp1.Origin.Position;
        var straight = projectile.Comp1.Origin.MapId == projectileCoordinates.MapId && step != Vector2.Zero &&
                       (flown == Vector2.Zero || Vector2.Dot(flown.Normalized(), step.Normalized()) > 0.99f);
        var start = straight ? projectile.Comp1.Origin.Position : projectilePosition - step * 2f;
        var end = projectilePosition + step * 2f;
        if (!SharedGunSystem.TryIntersectSegmentBox(start, end, bounds, out var fraction))
            return false;

        // It hasn't flown the part ahead yet: nothing solid may be in the way there.
        var ahead = start + (end - start) * fraction - projectilePosition;
        if (ahead == Vector2.Zero || Vector2.Dot(ahead, step) <= 0f)
            return true;

        var ray = new CollisionRay(projectilePosition, ahead.Normalized(), projectile.Comp2.CollisionMask);
        return !_physics.IntersectRayWithPredicate(projectileCoordinates.MapId, ray, ahead.Length(), uid =>
                uid == other.Owner ||
                !_physicsQuery.TryComp(uid, out var body) || body.BodyType != BodyType.Static ||
                // Bullets fly over tables and such.
                CompOrNull<RequireProjectileTargetComponent>(uid)?.Active == true)
            .Any();
    }

    private void ProcessPredictedHit(PredictedProjectileHitEvent ev, ICommonSession player)
    {
        if (!_predicted.TryGetValue((player.UserId.UserId, ev.Projectile), out var projectile))
            return;

        if (!_predictedProjectileServerQuery.TryComp(projectile, out var predictedProjectile) ||
            predictedProjectile.Hit ||
            predictedProjectile.Shooter == null ||
            predictedProjectile.Shooter.UserId != player.UserId ||
            !_projectileQuery.TryComp(projectile, out var projectileComp) ||
            !_physicsQuery.TryComp(projectile, out var projectilePhysics))
        {
            return;
        }

        foreach (var (netEnt, clientPos) in ev.Hit)
        {
            if (GetEntity(netEnt) is not { Valid: true } hit ||
                IsIgnoredPredictedProjectileHit(hit, projectileComp) ||
                !_lagCompensationQuery.TryComp(hit, out var otherLagComp) ||
                !_fixturesQuery.TryComp(hit, out var otherFixtures) ||
                !_physicsQuery.TryComp(hit, out var otherPhysics) ||
                !_transformQuery.TryComp(hit, out var otherTransform))
            {
                continue;
            }

            if (!Collides((projectile, predictedProjectile, projectilePhysics),
                    (hit, otherLagComp, otherFixtures, otherPhysics, otherTransform),
                    clientPos,
                    ev.LastRealTick))
            {
                if (_logHits)
                    Log.Info("Predicted projectile hit rejected by lag compensation validator.");

                continue;
            }

            if (_logHits)
                Log.Info("Predicted projectile hit accepted by lag compensation validator.");

            predictedProjectile.Hit = true;
            _projectile.ProjectileCollide((projectile, projectileComp, projectilePhysics), hit, true);
            break;
        }
    }

    private static bool IsIgnoredPredictedProjectileHit(EntityUid hit, ProjectileComponent projectile)
    {
        // [Changed by MisfitsCrew/Operator] Predicted hit confirmation bypasses normal physics
        // PreventCollideEvent handling, so reject shooter, weapon, and mounted-vehicle ignores here too.
        return hit == projectile.Shooter ||
               hit == projectile.Weapon ||
               hit == projectile.ExtraIgnoredEntity;
    }

    public override void Update(float frameTime)
    {
        try
        {
            foreach (var ev in _predictedHits)
            {
                ProcessPredictedHit(ev.Event, ev.Player);
            }
        }
        finally
        {
            _predictedHits.Clear();
        }

        var predicted = EntityQueryEnumerator<PredictedProjectileHitComponent, TransformComponent>();
        while (predicted.MoveNext(out var uid, out var hit, out var xform))
        {
            var origin = hit.Origin;
            var coordinates = xform.Coordinates;
            if (!origin.TryDistance(EntityManager, _transform, coordinates, out var distance) ||
                distance >= hit.Distance)
            {
                QueueDel(uid);
            }
        }
    }
}
