using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

// #Reclamation Project - Institute hardware that Overwatch can look through or keep an eye on: cameras of its own,
// and the fission charge once it has been put down (user, 2026-12-27).
namespace Content.Shared._ReclamationProject.Institute;

/// <summary>Which list in Overwatch this piece of hardware shows up under.</summary>
public enum InstituteWatchKind : byte
{
    /// <summary>A camera of the Institute's own: its own section, for watching anything it points at.</summary>
    Camera,

    /// <summary>A fission charge: watched so the Institute can see what it is about to do.</summary>
    Charge,
}

/// <summary>Put this on anything the Institute's Overwatch should be able to watch that isn't a person.</summary>
[RegisterComponent]
public sealed partial class InstituteWatchedComponent : Component
{
    [DataField] public InstituteWatchKind Kind = InstituteWatchKind.Camera;

    /// <summary>What it is called in the list. Blank uses the entity's own name.</summary>
    [DataField] public string Label = string.Empty;

    /// <summary>Somebody else's camera, spliced into Overwatch with a multitool (user, 2026-12-27).</summary>
    [DataField] public bool Spliced;
}

/// <summary>Splicing somebody else's camera into Overwatch with a multitool (user, 2026-12-27).</summary>
[Serializable, NetSerializable]
public sealed partial class CameraSpliceDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Bolting a camera to a wall: the floor tile it sits on, and which side of that the wall is (user, 2026-12-28).</summary>
[Serializable, NetSerializable]
public sealed partial class CameraMountDoAfterEvent : DoAfterEvent
{
    [DataField] public NetEntity Grid;
    [DataField] public Vector2i Tile;
    [DataField] public Direction Side;

    private CameraMountDoAfterEvent()
    {
    }

    public CameraMountDoAfterEvent(NetEntity grid, Vector2i tile, Direction side)
    {
        Grid = grid;
        Tile = tile;
        Side = side;
    }

    public override DoAfterEvent Clone() => this;
}
