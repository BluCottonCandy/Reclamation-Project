// #Reclamation Project - the bench job for a barrel or a chamber: press it in, then tighten it down.
// Built the same way the soldering board is: the server makes it and checks the result, the client does the feel.
// Two steps and no more: it used to be long and fiddly (user, 2026-12-29).
using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.GunPlatforms;

/// <summary>A fastener's state once the wrench comes off it.</summary>
[Serializable, NetSerializable]
public enum BoltTorque : byte
{
    Loose,
    Snug,
    Spec,
    Stretched,
}

/// <summary>How deep the part sits.</summary>
[Serializable, NetSerializable]
public enum GaugeCall : byte
{
    /// <summary>Not in far enough yet.</summary>
    Shallow,
    Go,
    Deep,
}

[Serializable, NetSerializable]
public sealed class FitBoard
{
    public const int MaxSlips = 3;
    public const float MaxDepth = 100f;

    public BallisticPartSlot Slot;

    /// <summary>How many fasteners hold the part on.</summary>
    public int Bolts;

    /// <summary>How deep the part has to be pressed. Zero for a part that is only bolted on.</summary>
    public float Headspace;

    public int Intelligence;

    /// <summary>A gunsmith who knows this rifle: wider green zones.</summary>
    public bool Easy;

    /// <summary>How far off the mark still passes.</summary>
    public float Band => (Easy ? 9f : 5f) + Math.Clamp(Intelligence - 5, 0, 5) * 0.4f;

    /// <summary>The torque band, as a fraction of spec.</summary>
    public float SpecLow => Easy ? 0.78f : 0.86f;
    public float SpecHigh => Easy ? 1.2f : 1.11f;

    /// <summary>Past this the thread stretches and the fastener is no good.</summary>
    public float Stretch => Easy ? 1.42f : 1.3f;

    public static int BoltsFor(BallisticPartSlot slot) => slot == BallisticPartSlot.Barrel ? 3 : 2;

    /// <summary>A barrel and a chamber are pressed in to an exact depth. A stock just bolts on.</summary>
    public static bool Headspaces(BallisticPartSlot slot) => slot is BallisticPartSlot.Barrel or BallisticPartSlot.Chamber;

    public BoltTorque Judge(float pull)
    {
        if (pull >= Stretch)
            return BoltTorque.Stretched;
        if (pull >= SpecLow && pull <= SpecHigh)
            return BoltTorque.Spec;
        return pull < SpecLow * 0.72f ? BoltTorque.Loose : BoltTorque.Snug;
    }

    public GaugeCall Call(float depth) => depth < Headspace - Band ? GaugeCall.Shallow : depth > Headspace + Band ? GaugeCall.Deep : GaugeCall.Go;

    public static FitBoard Make(BallisticPartSlot slot, int intelligence, IRobustRandom random, bool easy = false) => new()
    {
        Slot = slot,
        Bolts = BoltsFor(slot),
        Headspace = Headspaces(slot) ? 55f + random.Next(28) : 0f,
        Intelligence = intelligence,
        Easy = easy,
    };

    /// <summary>0 to 100, from the fasteners, how close the depth is to the mark, and how often something slipped.</summary>
    public int Score(IReadOnlyCollection<float> bolts, float depth, int slips)
    {
        var torque = bolts.Count == 0 ? 0f : bolts.Average(b => Judge(b) switch
        {
            BoltTorque.Spec => 100f,
            BoltTorque.Snug => 55f,
            _ => 20f,
        });
        var total = Headspace <= 0f ? torque
            : torque * 0.5f + (Call(depth) == GaugeCall.Go ? 100f - 20f * MathF.Abs(depth - Headspace) / Band : 10f) * 0.5f;
        return (int) MathF.Round(Math.Clamp(total - slips * 16f, 5f, 100f));
    }

    public static FitGrade Grade(int score) => score >= 82 ? FitGrade.Tuned : score >= 56 ? FitGrade.Fitted : FitGrade.Rough;
}
