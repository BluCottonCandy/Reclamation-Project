using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Triggermen;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ManualShotgunCycleComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? SpentShell;
}
