using Content.Shared.Actions;
using Content.Shared._Misfits.Robot;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Weapons.Ranged.Systems;

public sealed class ActionGunSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;

    private readonly List<(EntityUid User, EntityUid Gun, EntityUid Action, EntityCoordinates Target)> _pending = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ActionGunComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ActionGunComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ActionGunComponent, ActionGunShootEvent>(OnShoot);
    }

    private void OnMapInit(Entity<ActionGunComponent> ent, ref MapInitEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.Action))
            return;

        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
        ent.Comp.Gun = Spawn(ent.Comp.GunProto);
    }

    private void OnShutdown(Entity<ActionGunComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Gun is {} gun)
            QueueDel(gun);
    }

    private void OnShoot(Entity<ActionGunComponent> ent, ref ActionGunShootEvent args)
    {
        args.Handled = true;

        if (ent.Comp.Gun is not { } gunUid)
        {
            if (_net.IsClient)
                return;

            gunUid = Spawn(ent.Comp.GunProto);
            ent.Comp.Gun = gunUid;
        }

        if (TryComp<AssaultronBeamChargeComponent>(gunUid, out var charge))
        {
            if (_net.IsClient)
                return;

            HandleAssaultronEmitter(gunUid, charge, args);
            return;
        }

        if (TryComp<GunComponent>(gunUid, out var gun))
            _gun.AttemptShoot(ent, gunUid, gun, args.Target);
    }

    private void HandleAssaultronEmitter(
        EntityUid gunUid,
        AssaultronBeamChargeComponent charge,
        ActionGunShootEvent args)
    {
        if (_net.IsClient)
            return;

        var now = _timing.CurTime;

        if (!charge.IsCharging && now < charge.CooldownEndTime)
        {
            _actions.SetCooldown(args.Action.Owner, now, charge.CooldownEndTime);
            return;
        }

        if (charge.IsCharging)
            return;

        charge.IsCharging = true;
        charge.ReadyToFire = false;
        charge.ChargeEndTime = now + TimeSpan.FromSeconds(charge.ChargeDuration);
        _actions.SetCooldown(args.Action.Owner, now, charge.ChargeEndTime);
        _pending.Add((args.Performer, gunUid, args.Action.Owner, args.Target));

        var started = new AssaultronChargeStartedEvent(args.Performer, charge.ChargeEmoteLocale);
        RaiseLocalEvent(gunUid, ref started);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var (user, gunUid, action, target) = _pending[i];
            if (!TryComp<AssaultronBeamChargeComponent>(gunUid, out var charge) || !charge.IsCharging)
            {
                _pending.RemoveAt(i);
                continue;
            }

            if (!_mobState.IsAlive(user) ||
                !TryComp<ActionGunComponent>(user, out var emitter) ||
                emitter.Gun != gunUid || emitter.ActionEntity != action || !Exists(action) ||
                !target.IsValid(EntityManager) || !Transform(user).Coordinates.InRange(EntityManager, target, 20f) ||
                !TryComp<GunComponent>(gunUid, out var gun))
            {
                charge.IsCharging = false;
                _pending.RemoveAt(i);
                continue;
            }

            var now = _timing.CurTime;
            if (now < charge.ChargeEndTime)
                continue;

            _pending.RemoveAt(i);
            // Keep the charge active through AttemptShoot so the beam gate checks power.
            _gun.AttemptShoot(user, gunUid, gun, target);
            charge.IsCharging = false;
            charge.ReadyToFire = false;
            if (charge.CooldownEndTime > now)
                _actions.SetCooldown(action, now, charge.CooldownEndTime);
        }
    }
}
