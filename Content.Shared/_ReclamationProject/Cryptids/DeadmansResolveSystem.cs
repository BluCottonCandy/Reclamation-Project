using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.StatusEffect;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Cryptids;

[RegisterComponent, NetworkedComponent]
public sealed partial class DeadmansResolveComponent : Component { }

public sealed class DeadmansResolveSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DeadmansResolveComponent, BeforeStatusEffectAddedEvent>(OnStatus);
        SubscribeLocalEvent<DeadmansResolveComponent, BeforeStaminaDamageEvent>(OnStamina);
    }

    private void OnStatus(EntityUid uid, DeadmansResolveComponent component, ref BeforeStatusEffectAddedEvent args)
    {
        if (args.Key == "KnockedDown")
            args.Cancelled = true;
    }

    private void OnStamina(EntityUid uid, DeadmansResolveComponent component, ref BeforeStaminaDamageEvent args)
    {
        // Keep fatigue and recovery, but stop short of stamina critical.
        if (args.Value > 0 && TryComp<StaminaComponent>(uid, out var stamina))
            args.Value = Math.Clamp(args.Value, 0f, Math.Max(0f, stamina.CritThreshold - stamina.StaminaDamage - 1f));
    }
}
