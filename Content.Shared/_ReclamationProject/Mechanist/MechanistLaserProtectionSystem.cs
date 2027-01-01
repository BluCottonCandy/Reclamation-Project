using Content.Shared.Damage;
using Content.Shared.Inventory;

namespace Content.Shared._ReclamationProject.Mechanist;

[RegisterComponent]
public sealed partial class MechanistLaserProtectionComponent : Component;

[RegisterComponent]
public sealed partial class MechanistRobotLaserImmunityComponent : Component
{
    public static bool IsLaser(string? prototypeId) =>
        prototypeId?.Contains("Laser", System.StringComparison.OrdinalIgnoreCase) == true;
}

public sealed class MechanistLaserProtectionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MechanistRobotLaserImmunityComponent, BeforeDamageChangedEvent>(OnRobotHit);
        SubscribeLocalEvent<MechanistLaserProtectionComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnDamage);
    }

    private void OnRobotHit(EntityUid uid, MechanistRobotLaserImmunityComponent component,
        ref BeforeDamageChangedEvent ev)
    {
        if (ev.DamageSource is { } source && HasComp<Content.Shared.Projectiles.ProjectileComponent>(source) &&
            MechanistRobotLaserImmunityComponent.IsLaser(MetaData(source).EntityPrototype?.ID))
            ev.Cancelled = true;
    }

    private void OnDamage(EntityUid uid, MechanistLaserProtectionComponent component,
        InventoryRelayedEvent<DamageModifyEvent> ev)
    {
        var hit = ev.Args;
        // FlammableSystem applies unsourced Heat ticks. Protect against weapon hits only.
        if ((hit.Origin == null && hit.DamageSource == null) ||
            !hit.Damage.DamageDict.TryGetValue("Heat", out var heat) || heat <= 0)
            return;

        hit.Damage = new DamageSpecifier(hit.Damage);
        hit.Damage.DamageDict.Remove("Heat");
    }
}
