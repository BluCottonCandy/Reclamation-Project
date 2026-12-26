using Content.Shared.Damage;
using Content.Shared.Inventory;

namespace Content.Shared._ReclamationProject.Mechanist;

[RegisterComponent]
public sealed partial class MechanistLaserProtectionComponent : Component;

public sealed class MechanistLaserProtectionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MechanistLaserProtectionComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnDamage);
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
