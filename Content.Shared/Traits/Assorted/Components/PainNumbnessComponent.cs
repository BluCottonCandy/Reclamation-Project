using Content.Shared.Dataset;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Traits.Assorted.Components;

/// <summary>
/// Masks the character's own pain indicators and changes their involuntary pain reactions.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class PainNumbnessComponent : Component
{
    [DataField]
    public ProtoId<LocalizedDatasetPrototype> ForceSayDataset = "ForceSayNumbDataset";
}
