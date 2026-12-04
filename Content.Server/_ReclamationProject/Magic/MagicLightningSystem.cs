using System.Linq;
using Content.Server.Beam;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - the lightning spells that need more than the spell kit:
/// - Chain Lightning: jumps from the target to the nearest person, then the next, weaker each time, with real bolts drawn between them;
/// - Lightning Stream: a held stream to one target, small shocks every half second, costs mana while it lasts;
/// - Ball Lightning: a slow orb that drifts toward the aimed spot, zapping anyone near it;
/// - Static Field: a crackling ring that follows the caster and zaps anyone who comes close;
/// - Overcharge: faster, shocking melee, next lightning spell Empowered (the timer lives here).
/// </summary>
public sealed class MagicLightningSystem : EntitySystem
{
    [Dependency] private readonly MagicSystem _magic = default!;
    [Dependency] private readonly BeamSystem _beam = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly TransformSystem _transform = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    /// <summary>The bolt drawn between people: looks like lightning but hurts nobody by itself.</summary>
    public const string Beam = "MagicLightningBeam";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicChainLightningEvent>(OnChain);
        SubscribeLocalEvent<MagicLightningStreamEvent>(OnStream);
        SubscribeLocalEvent<MagicBallLightningEvent>(OnBall);
        SubscribeLocalEvent<MagicStaticFieldEvent>(OnStatic);
        SubscribeLocalEvent<MagicOverchargeEvent>(OnOvercharge);
    }

    private float Power(EntityUid caster) => TryComp<MagicCasterComponent>(caster, out var c) ? c.LastPower : 1f;

    public void Shock(EntityUid target, float amount, EntityUid caster)
    {
        var shock = new DamageSpecifier(_proto.Index<DamageTypePrototype>("Shock"), amount);
        _damage.TryChangeDamage(target, shock, origin: caster);
    }

    #region Chain Lightning

    private void OnChain(MagicChainLightningEvent args)
    {
        if (args.Handled || !_magic.TryPayForSpell(args.Action, args.Performer))
            return;
        args.Handled = true;
        Chain(args.Performer, args.Target, args.Damage, args.JumpRange, Power(args.Performer));
    }

    /// <summary>Hits the target, then jumps to the nearest person not hit yet, as many times as there are damage steps.</summary>
    public List<EntityUid> Chain(EntityUid caster, EntityUid first, List<float> damage, float jumpRange, float power)
    {
        var hit = new List<EntityUid>();
        var from = caster;
        var current = first;
        for (var i = 0; i < damage.Count; i++)
        {
            _beam.TryCreateBeam(from, current, Beam);
            Shock(current, damage[i] * power, caster);
            _magic.Flash(current, MagicClass.Elemental, "Hit");
            hit.Add(current);

            var here = _transform.GetMapCoordinates(current);
            EntityUid? next = null;
            var best = float.MaxValue;
            foreach (var candidate in _lookup.GetEntitiesInRange<MobStateComponent>(here, jumpRange))
            {
                var uid = candidate.Owner;
                if (uid == caster || hit.Contains(uid) || _mobState.IsDead(uid))
                    continue;
                // It arcs through the air, not through walls.
                if (!_interaction.InRangeUnobstructed(current, uid, jumpRange + 0.5f))
                    continue;
                var d = (_transform.GetMapCoordinates(uid).Position - here.Position).LengthSquared();
                if (d < best)
                {
                    best = d;
                    next = uid;
                }
            }
            if (next is not { } jump)
                break;
            from = current;
            current = jump;
        }
        return hit;
    }

    #endregion

    #region Lightning Stream

    private void OnStream(MagicLightningStreamEvent args)
    {
        if (args.Handled)
            return;
        // Casting again while streaming lets go.
        if (RemComp<MagicLightningStreamComponent>(args.Performer))
        {
            args.Handled = true;
            return;
        }
        if (!_magic.TryPayForSpell(args.Action, args.Performer))
            return;
        args.Handled = true;
        var stream = EnsureComp<MagicLightningStreamComponent>(args.Performer);
        stream.Target = args.Target;
        stream.Damage = args.Damage * Power(args.Performer);
        stream.Tick = args.Tick;
        stream.ManaPerTick = args.ManaPerSecond * args.Tick;
        stream.Range = args.Range;
        stream.End = _timing.CurTime + TimeSpan.FromSeconds(args.Duration);
        stream.Next = _timing.CurTime;
    }

    private void UpdateStreams()
    {
        var now = _timing.CurTime;
        var stop = new List<EntityUid>();
        var query = EntityQueryEnumerator<MagicLightningStreamComponent, MagicCasterComponent>();
        while (query.MoveNext(out var uid, out var stream, out var caster))
        {
            var target = stream.Target;
            // Breaks when time is up, the target is gone or dead, out of reach or out of sight, or the caster is down.
            if (now >= stream.End || TerminatingOrDeleted(target) || _mobState.IsDead(target) || _mobState.IsIncapacitated(uid)
                || !_interaction.InRangeUnobstructed(uid, target, stream.Range))
            {
                stop.Add(uid);
                continue;
            }
            if (now < stream.Next)
                continue;
            stream.Next = now + TimeSpan.FromSeconds(stream.Tick);
            _beam.TryCreateBeam(uid, target, Beam);
            Shock(target, stream.Damage, uid);
            _magic.PayMana((uid, caster), stream.ManaPerTick);
        }
        foreach (var uid in stop)
            RemComp<MagicLightningStreamComponent>(uid);
    }

    #endregion

    #region Ball Lightning and Static Field

    private void OnBall(MagicBallLightningEvent args)
    {
        if (args.Handled || !_magic.TryPayForSpell(args.Action, args.Performer))
            return;
        args.Handled = true;
        var caster = args.Performer;
        var from = _transform.GetMapCoordinates(caster);
        var to = _transform.ToMapCoordinates(args.Target);
        var dir = to.MapId == from.MapId ? to.Position - from.Position : System.Numerics.Vector2.Zero;
        if (dir.LengthSquared() < 0.01f)
            dir = _transform.GetWorldRotation(caster).ToWorldVec();
        var ball = Spawn(args.Ball, from);
        if (TryComp<MagicAuraComponent>(ball, out var aura))
        {
            aura.Caster = caster;
            aura.Power = Power(caster);
        }
        _physics.SetLinearVelocity(ball, System.Numerics.Vector2.Normalize(dir) * args.Speed);
    }

    private void OnStatic(MagicStaticFieldEvent args)
    {
        if (args.Handled || !_magic.TryPayForSpell(args.Action, args.Performer))
            return;
        args.Handled = true;
        var caster = args.Performer;
        var field = Spawn(args.Field, Transform(caster).Coordinates);
        _transform.SetParent(field, caster);   // the ring moves with you
        _transform.SetLocalPosition(field, System.Numerics.Vector2.Zero);
        if (TryComp<MagicAuraComponent>(field, out var aura))
        {
            aura.Caster = caster;
            aura.Power = Power(caster);
        }
    }

    #endregion

    #region Overcharge

    private void OnOvercharge(MagicOverchargeEvent args)
    {
        if (args.Handled || !_magic.TryPayForSpell(args.Action, args.Performer))
            return;
        args.Handled = true;
        var user = args.Performer;
        var power = Power(user);
        var over = EnsureComp<MagicOverchargedComponent>(user);
        over.SpeedModifier = args.SpeedModifier;
        over.MeleeShock = args.MeleeShock * power;
        over.EmpowerReady = true;
        over.End = _timing.CurTime + TimeSpan.FromSeconds(args.Seconds * power);
        Dirty(user, over);
        if (over.Aura == null || TerminatingOrDeleted(over.Aura.Value))
        {
            over.Aura = Spawn("MagicOverchargeAura", Transform(user).Coordinates);
            _transform.SetParent(over.Aura.Value, user);
            _transform.SetLocalPosition(over.Aura.Value, System.Numerics.Vector2.Zero);
        }
        _speed.RefreshMovementSpeedModifiers(user);
        _magic.Notify(user, Loc.GetString("magic-overcharge-start", ("seconds", (int) (args.Seconds * power))), PopupType.Medium);
    }

    private void UpdateOvercharge()
    {
        var now = _timing.CurTime;
        var ending = new List<(EntityUid, MagicOverchargedComponent)>();
        var query = EntityQueryEnumerator<MagicOverchargedComponent>();
        while (query.MoveNext(out var uid, out var over))
        {
            if (now >= over.End)
                ending.Add((uid, over));
        }
        foreach (var (uid, over) in ending)
        {
            if (over.Aura is { } aura && !TerminatingOrDeleted(aura))
                QueueDel(aura);
            RemComp<MagicOverchargedComponent>(uid);
            _speed.RefreshMovementSpeedModifiers(uid);
            _magic.Notify(uid, Loc.GetString("magic-overcharge-end"));
        }
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateStreams();
        UpdateOvercharge();
    }
}

/// <summary>Someone holding a Lightning Stream on a target.</summary>
[RegisterComponent]
public sealed partial class MagicLightningStreamComponent : Component
{
    [ViewVariables] public EntityUid Target;
    [ViewVariables] public float Damage;
    [ViewVariables] public float Tick;
    [ViewVariables] public float ManaPerTick;
    [ViewVariables] public float Range;
    [ViewVariables] public TimeSpan End;
    [ViewVariables] public TimeSpan Next;
}
