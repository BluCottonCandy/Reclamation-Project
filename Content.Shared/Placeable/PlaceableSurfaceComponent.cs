using System.Numerics;
using Robust.Shared.GameStates;
using Content.Shared.Whitelist;

namespace Content.Shared.Placeable;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(PlaceableSurfaceSystem))]
public sealed partial class PlaceableSurfaceComponent : Component
{
    /// <summary>Items that can be set down by clicking the surface.</summary>
    [DataField] public EntityWhitelist? Whitelist;

    [DataField, AutoNetworkedField]
    public bool IsPlaceable { get; set; } = true;

    [DataField, AutoNetworkedField]
    public bool PlaceCentered { get; set; }

    [DataField, AutoNetworkedField]
    public Vector2 PositionOffset { get; set; }
}
