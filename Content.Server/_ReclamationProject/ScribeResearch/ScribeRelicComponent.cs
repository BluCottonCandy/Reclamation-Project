namespace Content.Server._ReclamationProject.ScribeResearch;

/// <summary>Exposed pre-war circuitry burns or shocks anyone who takes it in hand.</summary>
[RegisterComponent]
public sealed partial class ScribeRelicComponent : Component
{
    [DataField] public EntityUid? RadiationEmitter;
}

[RegisterComponent]
public sealed partial class ScribeRelicProtectionComponent : Component;

[RegisterComponent]
public sealed partial class ScribeHandlingGlovesComponent : Component;

[RegisterComponent]
public sealed partial class ScribePryTriggerComponent : Component;

[RegisterComponent]
public sealed partial class ScribeRadioactiveArtifactComponent : Component
{
    [DataField] public float Duration = 20f;
}
