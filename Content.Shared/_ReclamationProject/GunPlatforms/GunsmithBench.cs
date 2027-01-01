// #Reclamation Project - the gunsmith bench. Works like the energy weapon desk: the gun on the left, a button for every
// place a part goes, the parts on the right, and a drawer for the loose ones (user, 2026-12-29).
using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.GunPlatforms;

[RegisterComponent, NetworkedComponent]
public sealed partial class GunsmithBenchComponent : Component
{
    [DataField]
    public string GunSlotId = "gunsmith_gun";

    [DataField]
    public string PartsContainerId = "gunsmith_parts";

    /// <summary>Whose bench it is. Members work it without being told how.</summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> Factions = new() { "Wastelander" };

    /// <summary>How clever an outsider has to be to work it at all.</summary>
    [DataField]
    public int SmartEnough = 8;

    /// <summary>And how clever to fit a part properly rather than merely well.</summary>
    [DataField]
    public int TunedAt = 10;

    [DataField]
    public int MaxParts = 80;
}

[Serializable, NetSerializable]
public enum GunsmithBenchUiKey : byte
{
    Key,
}

/// <summary>One place on the gun where something goes: a part of the gun itself, or one of its attachment slots.</summary>
[Serializable, NetSerializable]
public sealed class GunsmithPlace
{
    /// <summary>A <see cref="BallisticPartSlot"/> by name, or the id of an item slot on the gun.</summary>
    public string Id = string.Empty;
    public EntProtoId? Fitted;
    public bool Match;
    public FitGrade Grade = FitGrade.Fitted;

    /// <summary>Part of the build itself, like the folding stock on the AK-74U. It can be swapped but not taken off.</summary>
    public bool BuiltIn;

    /// <summary>Everything that goes here.</summary>
    public List<EntProtoId> Options = new();
}

/// <summary>Loose things in the drawer, one line for each kind.</summary>
[Serializable, NetSerializable]
public sealed class GunsmithLoose
{
    public EntProtoId Item;
    public bool Match;
    public int Count;

    /// <summary>The place on this gun it goes, if it goes anywhere.</summary>
    public string? Place;
}

/// <summary>What the gun does. Spread is in degrees, the rest are plain numbers or shares of normal.</summary>
[Serializable, NetSerializable]
public record struct GunsmithNumbers(float Damage, float FireRate, int Rounds, float Aimed, float Hip, float Recoil, float Speed, bool Fastest = false);

[Serializable, NetSerializable]
public sealed class GunsmithBenchState : BoundUserInterfaceState
{
    public NetEntity? Gun;
    public List<GunsmithPlace> Places = new();
    public List<GunsmithLoose> Loose = new();
    public GunsmithNumbers Now;
    public GunsmithNumbers Stock;
    public bool Mismatched;
    public int MaxParts;
}

[Serializable, NetSerializable]
public sealed class GunsmithFitMessage(EntProtoId item, bool match) : BoundUserInterfaceMessage
{
    public readonly EntProtoId Item = item;
    public readonly bool Match = match;
}

[Serializable, NetSerializable]
public sealed class GunsmithRemoveMessage(string place) : BoundUserInterfaceMessage
{
    public readonly string Place = place;
}

[Serializable, NetSerializable]
public sealed class GunsmithTakePartMessage(EntProtoId item, bool match) : BoundUserInterfaceMessage
{
    public readonly EntProtoId Item = item;
    public readonly bool Match = match;
}

[Serializable, NetSerializable]
public sealed class GunsmithTakeAllMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class GunsmithEjectGunMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class GunsmithFitStartMessage(ProtoId<BallisticPartPrototype> part, FitBoard board) : BoundUserInterfaceMessage
{
    public readonly ProtoId<BallisticPartPrototype> Part = part;
    public readonly FitBoard Board = board;
}

[Serializable, NetSerializable]
public sealed class GunsmithFitResultMessage(int score, FitGrade? grade) : BoundUserInterfaceMessage
{
    public readonly int Score = score;
    public readonly FitGrade? Grade = grade;
}

/// <summary>Something went wrong: pressed too deep, or a pin over-tightened. Three of those and the part is ruined.</summary>
[Serializable, NetSerializable]
public sealed class GunsmithFitSlipMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class GunsmithFitCancelMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class GunsmithFitFinishMessage(List<float> bolts, float gauge) : BoundUserInterfaceMessage
{
    /// <summary>What each fastener was pulled to, as a fraction of spec.</summary>
    public readonly List<float> Bolts = bolts;

    /// <summary>How far in the part was pressed.</summary>
    public readonly float Gauge = gauge;
}
