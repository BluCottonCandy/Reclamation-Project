using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Pack;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PackHuntTrophyComponent : Component
{
    [DataField, AutoNetworkedField] public int Points;
}
