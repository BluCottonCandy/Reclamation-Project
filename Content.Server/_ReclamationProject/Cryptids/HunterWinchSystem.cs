using System.Numerics;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class HunterWinchComponent : Component
{
    public EntityUid? Hook;
}

[RegisterComponent]
public sealed partial class HunterLineComponent : Component
{
    public EntityUid? Launcher;
    public EntityUid? Hunter;
    public EntityUid? Victim;
    public EntityUid? Stake;
    public DistanceJoint? Joint;
    public bool Reeling;
    public TimeSpan Timeout;
}

/// <summary>The embedded hook owns the line. Planting a stake frees the launcher, never the victim.</summary>
public sealed class HunterWinchSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedJointSystem _joints = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float StopDistance = 0.9f;
    private const float ReelSpeed = 3f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HunterWinchComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<HunterWinchComponent, UseInHandEvent>(OnUse, before: [typeof(WieldableSystem)]);
        SubscribeLocalEvent<HunterWinchComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<HunterWinchComponent, AfterInteractEvent>(OnGround);
        SubscribeLocalEvent<HunterWinchComponent, AttemptShootEvent>(OnShoot);
        SubscribeLocalEvent<HunterLineComponent, ProjectileEmbedEvent>(OnEmbed);
        SubscribeLocalEvent<HunterLineComponent, RemoveEmbedEvent>(OnRemove);
        SubscribeLocalEvent<HunterLineComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShot(EntityUid uid, HunterWinchComponent winch, ref GunShotEvent args)
    {
        foreach (var (shot, _) in args.Ammo)
        {
            if (shot is not { } hook || !TryComp<HunterLineComponent>(hook, out var line))
                continue;

            winch.Hook = hook;
            line.Launcher = uid;
            line.Hunter = args.User;
            line.Timeout = _timing.CurTime + TimeSpan.FromSeconds(3);
            var rope = EnsureComp<JointVisualsComponent>(hook);
            rope.Sprite = new SpriteSpecifier.Rsi(new ResPath("Objects/Weapons/Guns/Launchers/grappling_gun.rsi"), "rope");
            rope.Target = args.User;
            Dirty(hook, rope);
        }
    }

    private void OnEmbed(EntityUid hook, HunterLineComponent line, ref ProjectileEmbedEvent args)
    {
        if (line.Joint != null)
            return;

        if (line.Hunter is not { } hunter || line.Launcher != args.Weapon ||
            args.Embedded == hunter || !HasComp<MobStateComponent>(args.Embedded) ||
            !HasComp<PhysicsComponent>(args.Embedded) || TerminatingOrDeleted(hunter))
        {
            QueueDel(hook);
            return;
        }

        line.Victim = args.Embedded;
        line.Joint = Connect(hook, args.Embedded, hunter);
    }

    private DistanceJoint Connect(EntityUid hook, EntityUid victim, EntityUid endpoint, float? limit = null)
    {
        var joint = _joints.CreateDistanceJoint(victim, endpoint, id: $"hunter-{hook}-{endpoint}");
        joint.MinLength = 0.1f;
        joint.MaxLength = MathF.Max(0.1f, limit ?? joint.Length);
        joint.Length = joint.MaxLength;
        joint.Stiffness = 0f;
        return joint;
    }

    private void OnUse(EntityUid uid, HunterWinchComponent winch, UseInHandEvent args)
    {
        if (!args.Handled && Reel(uid, winch, args.User))
            args.Handled = true;
    }

    private void OnActivate(EntityUid uid, HunterWinchComponent winch, ActivateInWorldEvent args)
    {
        if (!args.Handled && args.Complex && Reel(uid, winch, args.User))
            args.Handled = true;
    }

    private bool Reel(EntityUid uid, HunterWinchComponent winch, EntityUid user)
    {
        if (!TryComp<HunterLineComponent>(winch.Hook, out var line) || line.Hunter != user ||
            line.Joint == null || !Held(uid, user))
            return false;

        line.Reeling = !line.Reeling;
        return true;
    }

    private bool Held(EntityUid uid, EntityUid user) =>
        _hands.TryGetActiveItem(user, out var held) && held == uid &&
        TryComp<WieldableComponent>(uid, out var wieldable) && wieldable.Wielded;

    private void OnGround(EntityUid uid, HunterWinchComponent winch, AfterInteractEvent args)
    {
        if (!args.Handled && args.Target == null && args.CanReach && Plant(uid, winch, args.User, args.ClickLocation))
            args.Handled = true;
    }

    private void OnShoot(EntityUid uid, HunterWinchComponent winch, ref AttemptShootEvent args)
    {
        if (winch.Hook == null)
            return;

        var gun = Comp<GunComponent>(uid);
        if (!args.Cancelled && gun.Target == null && gun.ShootCoordinates is { } point)
            Plant(uid, winch, args.User, point);
        args.Cancelled = true;
    }

    private bool Plant(EntityUid uid, HunterWinchComponent winch, EntityUid user, EntityCoordinates point)
    {
        if (winch.Hook is not { } hook || !TryComp<HunterLineComponent>(hook, out var line) ||
            line.Hunter != user || line.Joint is not { } old || line.Victim is not { } victim ||
            TerminatingOrDeleted(victim) || !Held(uid, user) || !point.IsValid(EntityManager) ||
            !_interaction.InRangeUnobstructed(user, point, popup: false))
            return false;

        var ground = _transform.GetMoverCoordinates(point);
        if (!HasComp<Robust.Shared.Map.Components.MapGridComponent>(ground.EntityId))
            return false;

        var stake = Spawn("CryptidLineStake", ground);
        var limit = old.MaxLength;
        _joints.RemoveJoint(old);
        line.Joint = Connect(hook, victim, stake, limit);
        line.Stake = stake;
        line.Reeling = false;
        line.Hunter = null;
        var rope = Comp<JointVisualsComponent>(hook);
        rope.Target = stake;
        Dirty(hook, rope);
        DetachLauncher(hook, line);
        return true;
    }

    private void DetachLauncher(EntityUid hook, HunterLineComponent line)
    {
        if (line.Launcher is not { } gun)
            return;
        line.Launcher = null;
        if (!TerminatingOrDeleted(gun) && TryComp<HunterWinchComponent>(gun, out var winch) && winch.Hook == hook)
        {
            winch.Hook = null;
            // Ammo recharges from the shot time, independent of line removal.
        }
    }

    private void OnRemove(EntityUid uid, HunterLineComponent line, ref RemoveEmbedEvent args) => Release(uid, line);
    private void OnShutdown(EntityUid uid, HunterLineComponent line, ComponentShutdown args) => Release(uid, line);

    private void Release(EntityUid hook, HunterLineComponent line)
    {
        if (line.Joint is { } joint)
        {
            line.Joint = null;
            _joints.RemoveJoint(joint);
        }

        if (line.Stake is { } stake && !TerminatingOrDeleted(stake))
            QueueDel(stake);
        line.Stake = null;
        DetachLauncher(hook, line);
    }

    // The distance joint handles normal movement. Correct overshoot from dashes and
    // direct movement overrides without removing motion along or towards the boundary.
    private void EnforceRadius(EntityUid victim, EntityUid stake, float radius)
    {
        var center = _transform.GetWorldPosition(stake);
        var delta = _transform.GetWorldPosition(victim) - center;
        if (delta.LengthSquared() <= radius * radius || !TryComp<PhysicsComponent>(victim, out var body))
            return;

        var outward = Vector2.Normalize(delta);
        _transform.SetWorldPosition(victim, center + outward * radius);
        var speed = Vector2.Dot(body.LinearVelocity, outward);
        if (speed > 0)
            _physics.SetLinearVelocity(victim, body.LinearVelocity - outward * speed, body: body);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<HunterLineComponent>();
        while (query.MoveNext(out var hook, out var line))
        {
            if (line.Victim is not { } victim || line.Joint is not { } joint)
            {
                if (line.Launcher != null && _timing.CurTime >= line.Timeout)
                    QueueDel(hook);
                continue;
            }

            var endpoint = line.Stake ?? line.Hunter;
            if (TerminatingOrDeleted(victim) || endpoint is not { } end || TerminatingOrDeleted(end) ||
                Transform(end).MapID != Transform(victim).MapID ||
                !TryComp<JointComponent>(victim, out var joints) || !joints.GetJoints.ContainsKey(joint.ID) ||
                !TryComp<EmbeddableProjectileComponent>(hook, out var embedded) || embedded.Target != victim)
            {
                QueueDel(hook);
                continue;
            }

            if (line.Stake != null)
            {
                EnforceRadius(victim, end, joint.MaxLength);
                continue;
            }
            if (line.Launcher is not { } gun || TerminatingOrDeleted(gun) || !_hands.IsHolding(end, gun))
            {
                QueueDel(hook);
                continue;
            }
            if (!line.Reeling)
                continue;
            if (!Held(gun, end))
            {
                line.Reeling = false;
                continue;
            }

            var delta = _transform.GetWorldPosition(end) - _transform.GetWorldPosition(victim);
            var distance = delta.Length();
            if (distance <= StopDistance)
            {
                line.Reeling = false;
                continue;
            }

            // Wind in slack first. Give the quarry the pull, even when it outweighs the hunter.
            _physics.SetLinearVelocity(victim, Vector2.Normalize(delta) * ReelSpeed);
            joint.MaxLength = MathF.Min(joint.MaxLength, MathF.Max(StopDistance, distance - ReelSpeed * frameTime));
            joint.Length = joint.MaxLength;
            Dirty(victim, joints);
        }
    }
}
