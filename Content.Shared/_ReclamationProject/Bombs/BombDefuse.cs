using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bombs;

// #Reclamation Project - defusing a bomb (user, 2026-12-27): cut the right wires, find the code, and take the thing
// apart by the book. Before any of that the panel comes off, bolt by bolt, and then the core: lift it out of its
// housing and clip its wires while you keep it up. With the core cut the bomb claims it is defused, and then the
// failsafe starts and the other three come up in an order of their own (user, 2026-12-28). A mistake trips the failsafe: the hatch slams shut
// for a moment, a third of the time is gone, the clock speeds up and the wires and the cutting order change. The third
// one is the end. The server owns the wires, the code and the clock; the client draws, and feels the core's weight.

[RegisterComponent]
public sealed partial class BombDefuseComponent : Component
{
    /// <summary>The core comes right after the panel, and ends in the bomb pretending it is defused.</summary>
    public const int CoreStep = 4;
    /// <summary>Taking it apart by the manual (user, 2026-12-28).</summary>
    public const int PartsStep = 3;
    /// <summary>The step that always comes first: the panel and its bolts.</summary>
    public const int PanelStep = 5;
    public const int Steps = 5;

    [DataField] public int MaxMistakes = 3;
    /// <summary>What a mistake leaves of the time.</summary>
    [DataField] public float TimeKept = 0.67f;
    /// <summary>How much faster the clock runs after each mistake.</summary>
    [DataField] public float SpeedUp = 0.35f;
    [DataField] public float TestCost = 5f;
    /// <summary>Code guesses for the whole bomb, not per code. They never come back (user, 2026-12-27).</summary>
    [DataField] public int CodeTries = 3;
    /// <summary>How long the failsafe hatch stays shut after a mistake. The clock keeps running.</summary>
    [DataField] public TimeSpan FailsafeTime = TimeSpan.FromSeconds(3);
    /// <summary>Nobody gets the core up to where its wires can be reached faster than this.</summary>
    [DataField] public TimeSpan MinCoreTime = TimeSpan.FromSeconds(1);

    /// <summary>Nobody gets a bolt out faster than this. The window makes them hold it a little longer.</summary>
    [DataField] public TimeSpan MinBoltTime = TimeSpan.FromSeconds(0.8);
    /// <summary>
    /// How long the bomb says it is defused before the failsafe starts. The clock stands still meanwhile
    /// (user, 2026-12-28).
    /// </summary>
    [DataField] public TimeSpan FakeTime = TimeSpan.FromSeconds(10);
    /// <summary>The last part of that, when it admits it was kidding.</summary>
    [DataField] public TimeSpan KiddingTime = TimeSpan.FromSeconds(3);

    /// <summary>What is being done now: 1 wires, 2 code, 3 taking it apart, 4 the core, 5 the panel.</summary>
    [ViewVariables] public int Step = 1;
    /// <summary>The order this bomb wants its steps in, and how far along it is.</summary>
    [ViewVariables] public List<int> StepOrder = new() { PanelStep, CoreStep, 1, 2, 3 };
    [ViewVariables] public int StepIndex;
    /// <summary>The failsafe hatch is shut until then: nothing can be done.</summary>
    [ViewVariables] public TimeSpan LockedUntil;
    /// <summary>It is pretending to be defused until then.</summary>
    [ViewVariables] public TimeSpan? FakeUntil;
    [ViewVariables] public bool Kidding;
    /// <summary>Mistakes across all the steps together. They never reset while the bomb lives.</summary>
    [ViewVariables] public int Mistakes;
    /// <summary>Code guesses used so far, across the whole bomb.</summary>
    [ViewVariables] public int CodeUsed;
    /// <summary>Someone has had a go at this bomb already, so it never starts them clean again.</summary>
    [ViewVariables] public bool Played;
    [ViewVariables] public float Speed = 1f;

    /// <summary>The panel's bolts: true is out.</summary>
    [ViewVariables] public bool[] Bolts = new bool[BombGeometry.BoltCount];
    [ViewVariables] public TimeSpan LastBolt;

    [ViewVariables] public List<BombWire> Wires = new();
    [ViewVariables] public List<BombPart> Order = new();
    [ViewVariables] public int CutCount;
    [ViewVariables] public int Tested = -1;

    [ViewVariables] public int[] Code = Array.Empty<int>();
    [ViewVariables] public List<BombGuess> Guesses = new();

    /// <summary>The parts around the igniter, bottom one first. The igniter is number 0.</summary>
    [ViewVariables] public List<BombLoosePart> Parts = new();
    [ViewVariables] public BombColor Lamp;
    [ViewVariables] public string Serial = string.Empty;
    [ViewVariables] public bool[] Switches = new bool[BombGeometry.SwitchCount];
    [ViewVariables] public List<BombManualPage> Manual = new();
    /// <summary>What the manual comes down to for this bomb. Never sent to anybody.</summary>
    [ViewVariables] public BombColor SafeWire;
    [ViewVariables] public List<(BombLoose First, BombLoose Then)> TakeOrder = new();
    [ViewVariables] public bool[] SwitchAnswer = new bool[BombGeometry.SwitchCount];

    [ViewVariables] public List<BombCoreWire> CoreWires = new();
    /// <summary>The core wires to cut, in this order.</summary>
    [ViewVariables] public List<BombCoreColor> CoreOrder = new();
    [ViewVariables] public int CoreCut;
    [ViewVariables] public TimeSpan StepStart;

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
    Fuse,
    Sensor,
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
    /// <summary>
    /// 0 red, 1 blue, 2 yellow, 3 white. A bomb only uses two of them, four wires each, so the color hardly helps
    /// (user, 2026-12-28).
    /// </summary>
    public int Color;
    public BombPart Part;
    /// <summary>The rows it runs through: start, three in the tangle, end.</summary>
    public int[] Rows = Array.Empty<int>();
    public bool Cut;
}

/// <summary>The core's own wires. All different, and each one also carries its letter.</summary>
[Serializable, NetSerializable]
public enum BombCoreColor : byte
{
    Red,
    Black,
    Yellow,
    White,
    Green,
}

[Serializable, NetSerializable]
public sealed class BombCoreWire
{
    public BombCoreColor Color;
    public bool Cut;
}

[Serializable, NetSerializable]
public sealed class BombGuess
{
    public int[] Digits = Array.Empty<int>();
    public BombMark[] Marks = Array.Empty<BombMark>();
}

[Serializable, NetSerializable]
public enum BombColor : byte
{
    Red,
    Yellow,
    Green,
    Blue,
}

[Serializable, NetSerializable]
public enum BombLoose : byte
{
    Igniter,
    Battery,
    Timer,
    Board,
    Clockwork,
    Radio,
    PlugBoard,
    Coil,
}

/// <summary>Something in the bomb that comes out by hand. Where it is, is in pixels of the picture.</summary>
[Serializable, NetSerializable]
public sealed class BombLoosePart
{
    public BombLoose Kind;
    public int X;
    public int Y;
    public bool Out;
    /// <summary>The color of the wire that holds it, if it has one.</summary>
    public BombColor? Wire;
    public int WireX;
    public int WireY;
    public bool WireCut;
}

[Serializable, NetSerializable]
public sealed class BombManualPage
{
    public string Title = string.Empty;
    public List<string> Lines = new();
}

[Serializable, NetSerializable]
public sealed class BombDefuseBuiState : BoundUserInterfaceState
{
    public int Step;
    /// <summary>How far along the bomb is: the first step it asks for is 1, whichever one that is.</summary>
    public int Number = 1;
    public int Mistakes;
    /// <summary>Seconds until the failsafe hatch opens again, or 0.</summary>
    public float Locked;
    /// <summary>Seconds left of the bomb pretending to be defused, or 0.</summary>
    public float Fake;
    /// <summary>And now it says it was kidding.</summary>
    public bool Kidding;
    public float Remaining;
    public float Speed;
    public string Message = string.Empty;

    public bool[] Bolts = Array.Empty<bool>();
    public List<BombWire> Wires = new();
    /// <summary>The wire the multitool just lit up, or -1.</summary>
    public int Tested = -1;

    public List<BombGuess> Guesses = new();
    public int TriesLeft;

    public List<BombLoosePart> Parts = new();
    public BombColor Lamp;
    public string Serial = string.Empty;
    public bool[] Switches = Array.Empty<bool>();
    public List<BombManualPage> Manual = new();

    public List<BombCoreWire> CoreWires = new();
    public List<BombCoreColor> CoreOrder = new();
    public int CoreCut;
}

/// <summary>A bolt was turned all the way out of the panel.</summary>
[Serializable, NetSerializable]
public sealed class BombBoltMessage(int bolt) : BoundUserInterfaceMessage
{
    public readonly int Bolt = bolt;
}

/// <summary>A core wire was cut, or (-1) the core fell back into its housing.</summary>
[Serializable, NetSerializable]
public sealed class BombCoreMessage(int wire) : BoundUserInterfaceMessage
{
    public const int Dropped = -1;
    public readonly int Wire = wire;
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

/// <summary>A part was lifted out, or its wire was cut.</summary>
[Serializable, NetSerializable]
public sealed class BombPartMessage(int part, bool cut) : BoundUserInterfaceMessage
{
    public readonly int Part = part;
    public readonly bool Cut = cut;
}

[Serializable, NetSerializable]
public sealed class BombSwitchMessage(int index) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
}

/// <summary>The picture's measurements, 640 x 300.</summary>
public static class BombGeometry
{
    public const float Width = 640f;
    public const float Height = 300f;
    /// <summary>One pixel of the picture, which is as big as one of a sprite's.</summary>
    public const int Pixel = 5;
    public const float RowTop = 32.5f;
    public const float RowGap = 35f;
    public const int BoltCount = 6;
    /// <summary>How long a bolt has to be held, in seconds.</summary>
    public const float BoltTime = 1.3f;
    public const int WireCount = 8;
    /// <summary>How many of the wires have to go.</summary>
    public const int WireCuts = 4;
    public const int CodeLength = 4;
    /// <summary>The code only uses 1 to this, or three tries would be pure luck (user, 2026-12-28).</summary>
    public const int CodeDigits = 6;
    public static readonly float[] Columns = { 70f, 130f, 230f, 330f, 430f, 500f, 540f };

    /// <summary>The core: how many wires hold it, and how many of them have to go.</summary>
    public const int CoreWireCount = 5;
    public const int CoreCuts = 4;
    public const float CoreX = 210f;
    public const float CoreDown = 215f;
    public const float CoreUp = 75f;
    /// <summary>From this high up (0 is down, 1 is all the way up) its wires are in reach.</summary>
    public const float CoreReach = 0.55f;
    /// <summary>How fast it comes up at most, and how fast it sinks when nobody holds it. Heights a second.</summary>
    public const float CoreLift = 0.4f;
    public const float CoreSink = 0.26f;
    /// <summary>How far it swings to each side when it is all the way up.</summary>
    public const float CoreSwing = 16f;

    /// <summary>The middle of the core. It hangs, so it swings: the higher it is, the wider.</summary>
    public static Vector2 CoreAt(float height, float clock)
        => new(CoreX + MathF.Sin(clock * 1.7f) * CoreSwing * height, CoreDown + (CoreUp - CoreDown) * height);

    /// <summary>Where a core wire comes out of the housing, and where it can be cut.</summary>
    public static Vector2 CoreAnchor(int wire) => new(CoreX - 120f + wire * 60f, 272f);
    public static Vector2 CoreClip(int wire, float height, float clock) => (CoreAnchor(wire) + CoreAt(height, clock) + new Vector2(0f, 32f)) / 2f;

    /// <summary>The panel's bolts: three along the top, three along the bottom.</summary>
    public static Vector2 BoltAt(int bolt) => new(95f + bolt % 3 * 225f, bolt < 3 ? 52f : 248f);

    public static float RowY(int row) => RowTop + row * RowGap;

    public const int SwitchCount = 3;

    /// <summary>How big each part's sprite is, in pixels.</summary>
    public static (int W, int H) PartSize(BombLoose kind) => kind switch
    {
        BombLoose.Igniter => (13, 14),
        BombLoose.Battery => (11, 10),
        BombLoose.Timer => (14, 10),
        BombLoose.Board => (19, 13),
        BombLoose.Clockwork => (20, 15),
        BombLoose.Radio => (20, 17),
        BombLoose.PlugBoard => (20, 11),
        _ => (11, 12),
    };

    public static bool Touches(BombLoosePart part, float x, float y)
    {
        var (w, h) = PartSize(part.Kind);
        return x >= part.X && x < part.X + w && y >= part.Y && y < part.Y + h;
    }

    /// <summary>Is anything still in there lying on top of this part?</summary>
    public static bool Covered(List<BombLoosePart> parts, int index)
    {
        var part = parts[index];
        var (w, h) = PartSize(part.Kind);
        for (var i = index + 1; i < parts.Count; i++)
        {
            var other = parts[i];
            var (ow, oh) = PartSize(other.Kind);
            if (!other.Out && Math.Min(part.X + w, other.X + ow) > Math.Max(part.X, other.X)
                && Math.Min(part.Y + h, other.Y + oh) > Math.Max(part.Y, other.Y))
                return true;
        }

        return false;
    }

    /// <summary>A part's wire: sideways out of its middle, then straight to its terminal on the edge of the case.</summary>
    public static (Vector2 From, Vector2 Bend, Vector2 To) WirePath(BombLoosePart part)
    {
        var (w, h) = PartSize(part.Kind);
        var from = new Vector2(part.X + w / 2, part.Y + h / 2);
        return (from, new Vector2(part.WireX, from.Y), new Vector2(part.WireX, part.WireY));
    }

    public static float WireDistance(BombLoosePart part, Vector2 pos)
    {
        var (from, bend, to) = WirePath(part);
        return Math.Min(Along(from, bend), Along(bend, to));

        float Along(Vector2 a, Vector2 b)
        {
            var line = b - a;
            var length = line.LengthSquared();
            var t = length <= 0 ? 0 : Math.Clamp(Vector2.Dot(pos - a, line) / length, 0f, 1f);
            return (a + line * t - pos).Length();
        }
    }

    public static BombMark[] Mark(int[] code, int[] guess)
    {
        var marks = new BombMark[code.Length];
        for (var i = 0; i < code.Length; i++)
            marks[i] = guess[i] == code[i] ? BombMark.Right : Array.IndexOf(code, guess[i]) >= 0 ? BombMark.WrongSpot : BombMark.Wrong;
        return marks;
    }
}
