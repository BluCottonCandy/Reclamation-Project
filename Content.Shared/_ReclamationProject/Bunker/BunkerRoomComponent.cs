using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bunker;

/// <summary>Marks the grid of the hand-authored first-person test scene.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BunkerRoomComponent : Component
{
    [DataField, AutoNetworkedField] public EntityUid? Door;
    [DataField, AutoNetworkedField] public EntityUid? Bottle;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BunkerVisitorComponent : Component
{
    // Positive yaw turns toward the east from grid north.
    [DataField, AutoNetworkedField] public float Yaw;
}

[Serializable, NetSerializable]
public sealed class BunkerLookEvent(float yaw) : EntityEventArgs
{
    public readonly float Yaw = yaw;
}

[Serializable, NetSerializable]
public sealed class BunkerUseEvent(bool bottle) : EntityEventArgs
{
    public readonly bool Bottle = bottle;
}
