using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.PowerArmor;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class FusionCoreChargeDisplayComponent : Component
{
    public override bool SendOnlyToOwner => true;

    // Server-side owner of this readout when switching suits.
    public EntityUid Source;

    // -1 means there is no installed core.
    [AutoNetworkedField]
    public int Percent = -1;
}
