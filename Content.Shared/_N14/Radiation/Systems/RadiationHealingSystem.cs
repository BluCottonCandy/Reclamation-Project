using Content.Shared.Movement.Systems;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared._N14.Radiation.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;

namespace Content.Shared._N14.Radiation;

public sealed partial class RadiationHealingSystem : EntitySystem
{
    private static readonly string[] HealableTypes = { "Blunt", "Slash", "Piercing", "Heat" };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DamageableComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<RadiationHealingComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMove);
    }

    public bool IsRadiationImmune(EntityUid uid)
    {
        return HasComp<RadiationImmuneComponent>(uid) ||
               TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species == "GhoulGlowing";
    }

    private void OnBeforeDamage(EntityUid uid, DamageableComponent component, ref BeforeDamageChangedEvent args)
    {
        if (args.Damage.DamageDict.GetValueOrDefault("Radiation") <= FixedPoint2.Zero)
            return;

        // Direct hits on attached limbs and organs use their owner's immunity.
        if (TryComp<BodyPartComponent>(uid, out var part) && part.Body is { } body)
            uid = body;
        else if (TryComp<OrganComponent>(uid, out var organ) && organ.Body is { } organOwner)
            uid = organOwner;

        if (!IsRadiationImmune(uid))
            return;

        args.Damage = new DamageSpecifier(args.Damage);
        args.Damage.DamageDict.Remove("Radiation");
    }

    private void OnRefreshMove(EntityUid uid, RadiationHealingComponent component, RefreshMovementSpeedModifiersEvent args)
    {
        if (component.CurrentExposure <= 0f || IsRadiationImmune(uid))
            return;

        if (!TryComp(uid, out DamageableComponent? damage) || damage.TotalDamage >= 90f)
            return;

        var healable = GetHealableDamage(damage);
        if (healable <= 0f)
            return;

        var mod = Math.Clamp(1f - component.CurrentExposure * component.SlowFactor, 0.5f, 1f);
        args.ModifySpeed(mod);
    }

    private static float GetHealableDamage(DamageableComponent damage)
    {
        float amount = 0f;
        foreach (var type in HealableTypes)
        {
            if (damage.Damage.DamageDict.TryGetValue(type, out var val) && val > FixedPoint2.Zero)
                amount += val.Float();
        }

        return amount;
    }
}
