using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Pack;

[RegisterComponent, NetworkedComponent]
public sealed partial class BrotherhoodHoundmasterComponent : Component
{
    // Only the server tracks ownership. Clients use the marker for the order wheel.
    public readonly EntityUid?[] Hounds = new EntityUid?[2];
}
