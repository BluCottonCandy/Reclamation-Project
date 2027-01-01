// #Reclamation Project - the different magazines a platform gun takes, and what each one costs you.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunPlatforms;

/// <summary>A magazine that looks and handles differently from the gun's ordinary one.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class PlatformMagazineComponent : Component
{
    /// <summary>Which picture hangs under the gun: the end of a mag-look-kind state.</summary>
    [DataField(required: true)] public string Kind = string.Empty;

    /// <summary>Below 1 is a steadier gun, above 1 a heavier and wilder one.</summary>
    [DataField] public float Spread = 1f;
}

/// <summary>Two magazines taped together. Use it in hand to turn it over.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class TapedMagazineComponent : Component
{
    public const string ContainerId = "taped_side";

    /// <summary>The magazine on the other side. Only the side that spawns first makes one.</summary>
    [DataField] public EntProtoId? OtherSide;
}
