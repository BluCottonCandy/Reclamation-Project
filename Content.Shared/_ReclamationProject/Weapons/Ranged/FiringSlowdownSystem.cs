// #Reclamation Project - heavy guns slow you down while firing.
using Content.Shared._Misfits.Special;
using Content.Shared.Hands;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.Weapons.Ranged;

/// <summary>Handles <see cref="FiringSlowdownComponent"/>. Shared, so your own movement is predicted.</summary>
public sealed partial class FiringSlowdownSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedSpecialSystem _special = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<FiringSlowdownComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<FiringSlowdownComponent, GotUnequippedHandEvent>(OnUnequipped);
        SubscribeLocalEvent<FiringSlowdownComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<FiringSlowdownComponent, HeldRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnRefreshSpeed);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<FiringSlowdownComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Shooter != null && _timing.CurTime >= comp.EndTime)
                Stop((uid, comp));
        }
    }

    private void OnShot(Entity<FiringSlowdownComponent> ent, ref GunShotEvent args)
    {
        ent.Comp.EndTime = _timing.CurTime + ent.Comp.Linger;
        Dirty(ent);

        if (ent.Comp.Shooter == args.User)
            return;

        Stop(ent);
        ent.Comp.Shooter = args.User;
        _movement.RefreshMovementSpeedModifiers(args.User);
    }

    private void OnUnequipped(Entity<FiringSlowdownComponent> ent, ref GotUnequippedHandEvent args)
    {
        Stop(ent);
    }

    private void OnShutdown(Entity<FiringSlowdownComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Shooter is not { } shooter)
            return;

        ent.Comp.Shooter = null;
        _movement.RefreshMovementSpeedModifiers(shooter);
    }

    private void OnRefreshSpeed(Entity<FiringSlowdownComponent> ent, ref HeldRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        if (ent.Comp.Shooter != args.Holder ||
            _special.GetEffective(args.Holder, SpecialStat.Strength) >= ent.Comp.IgnoreStrength)
        {
            return;
        }

        args.Args.ModifySpeed(ent.Comp.SpeedModifier, ent.Comp.SpeedModifier, true);
    }

    private void Stop(Entity<FiringSlowdownComponent> ent)
    {
        if (ent.Comp.Shooter is not { } shooter)
            return;

        ent.Comp.Shooter = null;
        Dirty(ent);
        _movement.RefreshMovementSpeedModifiers(shooter);
    }
}
