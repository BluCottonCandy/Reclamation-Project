using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bombs;

// #Reclamation Project - defusing a bomb in three steps, in order (user, 2026-12-27): cut the right wires, find the code,
// pull the detonator out with a steady hand. A mistake costs a third of the time and speeds up the clock, the third one is
// the end. The server owns the wires, the code and the clock; the client draws, and feels its way through the channel.

[RegisterComponent]
public sealed partial class BombDefuseComponent : Component
{
    public const int Steps = 3;

    [DataField] public int MaxMistakes = 3;
    /// <summary>What a mistake leaves of the time.</summary>
    [DataField] public float TimeKept = 0.67f;
    /// <summary>How much faster the clock runs after each mistake.</summary>
    [DataField] public float SpeedUp = 0.35f;
    [DataField] public float TestCost = 5f;
    /// <summary>Code guesses for the whole bomb, not per code. They never come back (user, 2026-12-27).</summary>
    [DataField] public int CodeTries = 7;
    /// <summary>Nobody gets the detonator out faster than this.</summary>
    [DataField] public TimeSpan MinHandsTime = TimeSpan.FromSeconds(3);

    [ViewVariables] public int Step = 1;
    /// <summary>Mistakes across all three steps together. They never reset while the bomb lives.</summary>
    [ViewVariables] public int Mistakes;
    /// <summary>Code guesses used so far, across the whole bomb.</summary>
    [ViewVariables] public int CodeUsed;
    /// <summary>Someone has had a go at this bomb already, so it never starts them clean again.</summary>
    [ViewVariables] public bool Played;
    [ViewVariables] public float Speed = 1f;

    [ViewVariables] public List<BombWire> Wires = new();
    [ViewVariables] public List<BombPart> Order = new();
    [ViewVariables] public int CutCount;
    [ViewVariables] public int Tested = -1;

    [ViewVariables] public int[] Code = Array.Empty<int>();
    [ViewVariables] public List<BombGuess> Guesses = new();

    [ViewVariables] public List<Vector2> Path = new();
    [ViewVariables] public List<BombContact> Contacts = new();
    [ViewVariables] public TimeSpan StepStart;
    [ViewVariables] public TimeSpan NextHit;

    [ViewVariables] public string Message = string.Empty;
}

[Serializable, NetSerializable]
public enum BombDefuseUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum BombPart : byte
{
    Clock,
    Battery,
    Lamp,
    Antenna,
    Motor,
    Spare,
}

[Serializable, NetSerializable]
public enum BombMark : byte
{
    Wrong,
    WrongSpot,
    Right,
}

[Serializable, NetSerializable]
public sealed class BombWire
{
    /// <summary>0 red, 1 blue, 2 yellow. Two of each, so the color alone never tells them apart.</summary>
    public int Color;
    public BombPart Part;
    /// <summary>The rows it runs through: start, three in the tangle, end.</summary>
    public int[] Rows = Array.Empty<int>();
    public bool Cut;
}

[Serializable, NetSerializable]
public sealed class BombGuess
{
    public int[] Digits = Array.Empty<int>();
    public BombMark[] Marks = Array.Empty<BombMark>();
}

/// <summary>A red contact that keeps opening and closing across the channel.</summary>
[Serializable, NetSerializable]
public sealed class BombContact
{
    public Vector2 Pos;
    /// <summary>The channel runs up and down here.</summary>
    public bool Vertical;
    public float Offset;
}

[Serializable, NetSerializable]
public sealed class BombDefuseBuiState : BoundUserInterfaceState
{
    public int Step;
    public int Mistakes;
    public float Remaining;
    public float Speed;
    public string Message = string.Empty;

    public List<BombWire> Wires = new();
    /// <summary>The wire the multitool just lit up, or -1.</summary>
    public int Tested = -1;

    public List<BombGuess> Guesses = new();
    public int TriesLeft;

    public List<Vector2> Path = new();
    public List<BombContact> Contacts = new();
}

[Serializable, NetSerializable]
public sealed class BombWireMessage(int wire, bool test) : BoundUserInterfaceMessage
{
    public readonly int Wire = wire;
    public readonly bool Test = test;
}

[Serializable, NetSerializable]
public sealed class BombCodeMessage(int[] digits) : BoundUserInterfaceMessage
{
    public readonly int[] Digits = digits;
}

/// <summary>The detonator touched the side, or came out.</summary>
[Serializable, NetSerializable]
public sealed class BombHandsMessage(bool done) : BoundUserInterfaceMessage
{
    public readonly bool Done = done;
}

/// <summary>The picture's measurements, 640 x 300.</summary>
public static class BombGeometry
{
    public const float Width = 640f;
    public const float Height = 300f;
    public const float RowTop = 40f;
    public const float RowGap = 44f;
    public const int WireCount = 6;
    public const int CodeLength = 4;
    public static readonly float[] Columns = { 70f, 130f, 230f, 330f, 430f, 500f, 540f };

    /// <summary>Half the channel, less the detonator itself.</summary>
    public const float Slack = 11f;
    public const float ExitX = 590f;

    public static float RowY(int row) => RowTop + row * RowGap;

    public static bool Closed(BombContact contact, float clock) => (clock + contact.Offset) % 2.2f < 0.95f;

    public static bool TouchesContact(BombContact contact, Vector2 pos, float clock)
    {
        var d = Vector2.Abs(pos - contact.Pos);
        return Closed(contact, clock) && (contact.Vertical ? d.Y < 11 && d.X < 24 : d.X < 11 && d.Y < 24);
    }

    public static float DistanceToPath(List<Vector2> path, Vector2 pos)
    {
        var best = float.MaxValue;
        for (var i = 1; i < path.Count; i++)
        {
            var along = path[i] - path[i - 1];
            var length = along.LengthSquared();
            var t = length <= 0 ? 0 : Math.Clamp(Vector2.Dot(pos - path[i - 1], along) / length, 0f, 1f);
            best = Math.Min(best, (path[i - 1] + along * t - pos).Length());
        }

        return best;
    }

    public static BombMark[] Mark(int[] code, int[] guess)
    {
        var marks = new BombMark[code.Length];
        for (var i = 0; i < code.Length; i++)
            marks[i] = guess[i] == code[i] ? BombMark.Right : Array.IndexOf(code, guess[i]) >= 0 ? BombMark.WrongSpot : BombMark.Wrong;
        return marks;
    }
}
