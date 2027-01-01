using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bombs;

// #Reclamation Project - big bombs: type in any time, silent or not, and a gift box they can be hidden in (user, 2026-12-27).

/// <summary>On a bomb: the timer window, and which times it takes.</summary>
[RegisterComponent]
public sealed partial class BombTimerComponent : Component
{
    [DataField] public int MinSeconds = 60;
    [DataField] public int MaxSeconds = 3600;
}

[Serializable, NetSerializable]
public enum BombTimerUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class BombTimerBuiState(int seconds, bool silent, int min, int max, int tiles = 0, int minTiles = 0, int maxTiles = 0)
    : BoundUserInterfaceState
{
    public readonly int Seconds = seconds;
    public readonly bool Silent = silent;
    public readonly int Min = min;
    public readonly int Max = max;
    /// <summary>How many tiles across the blast is set to. 0 on a bomb with no dial (user, 2026-12-27).</summary>
    public readonly int Tiles = tiles;
    public readonly int MinTiles = minTiles;
    public readonly int MaxTiles = maxTiles;
}

/// <summary>Client -> server: set the timer, and start it if <see cref="Start"/>.</summary>
[Serializable, NetSerializable]
public sealed class BombTimerSetMessage(int seconds, bool silent, bool start, int tiles = 0) : BoundUserInterfaceMessage
{
    public readonly int Seconds = seconds;
    public readonly bool Silent = silent;
    public readonly bool Start = start;
    /// <summary>How many tiles across to set the blast to. 0 leaves it alone.</summary>
    public readonly int Tiles = tiles;
}
