// #Reclamation Project - FEV Sickness: slowed while moving (predicted, so walking doesn't rubber-band).
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.FEV;

/// <summary>On someone with the FEV Sickness while they are moving. Removed when they stand still.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class FEVSicknessSlowComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 0.7f;
}

public sealed class FEVSicknessSlowSystem : EntitySystem
{
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FEVSicknessSlowComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
        SubscribeLocalEvent<FEVSicknessSlowComponent, ComponentStartup>(OnChanged);
        SubscribeLocalEvent<FEVSicknessSlowComponent, ComponentShutdown>(OnChanged);
    }

    private void OnRefresh(Entity<FEVSicknessSlowComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnChanged<T>(Entity<FEVSicknessSlowComponent> ent, ref T args)
    {
        _movement.RefreshMovementSpeedModifiers(ent);
    }
}
