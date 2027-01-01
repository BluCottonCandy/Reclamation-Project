// #Reclamation Project - the energy weapon workbench.
using Content.Shared.Containers.ItemSlots;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Research.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.EnergyWeapons;

/// <summary>An all-in-one desk: make guns and parts, solder parts in, and scrap old guns.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class EnergyWorkbenchComponent : Component
{
    public const string GunSlotId = "energy_workbench_gun";
    public const string PartsContainerId = "energy_workbench_parts";

    [DataField]
    public ItemSlot GunSlot = new();

    /// <summary>An arm laser being worked on. It stays on its owner, so it isn't in the slot.</summary>
    [ViewVariables]
    public EntityUid? Arm;

    /// <summary>Which side of the arm laser the desk shows.</summary>
    [ViewVariables]
    public bool ArmPlasma;

    /// <summary>These people can use the desk without access (user, 2026-12-24). Folding it up still needs access.</summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> Factions = new() { "Wastelander" };

    /// <summary>Everyone else can still use it if they are this smart.</summary>
    [DataField]
    public int SmartEnough = 10;

    [DataField]
    public int MaxParts = 60;

    /// <summary>Chance that scrapping a gun gives a spare part, on top of the ones fitted to it.</summary>
    [DataField]
    public float ScrapPartChance = 1f;
}

[Serializable, NetSerializable]
public enum EnergyWorkbenchUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class EnergyWorkbenchState : BoundUserInterfaceState
{
    public NetEntity? Gun;
    public bool Plasma;
    public bool Bolts;
    public bool Stuns;

    /// <summary>An arm laser: it has a laser side and a plasma side, and <see cref="Plasma"/> is the one shown here.</summary>
    public bool Dual;
    public Dictionary<EnergyPartSlot, FittedEnergyPart> Fitted = new();
    public EnergyWeaponStats Stock;
    public EnergyWeaponStats Now;

    /// <summary>Loose parts in the desk: normal ones, then Institute ones.</summary>
    public Dictionary<ProtoId<EnergyPartPrototype>, Vector2i> Loose = new();

    /// <summary>How many loose parts fit in the desk.</summary>
    public int MaxParts;

    /// <summary>Parts this desk can make right now with what's in it.</summary>
    public HashSet<ProtoId<EnergyPartPrototype>> CanMake = new();
}

/// <summary>Only sent to the person soldering.</summary>
[Serializable, NetSerializable]
public sealed class EnergySolderStartMessage(ProtoId<EnergyPartPrototype> part, bool institute, SolderBoard board) : BoundUserInterfaceMessage
{
    public readonly ProtoId<EnergyPartPrototype> Part = part;
    public readonly bool Institute = institute;
    public readonly SolderBoard Board = board;
}

[Serializable, NetSerializable]
public sealed class EnergySolderResultMessage(int score, SolderGrade? grade) : BoundUserInterfaceMessage
{
    public readonly int Score = score;

    /// <summary>Null when the part was ruined.</summary>
    public readonly SolderGrade? Grade = grade;
}

[Serializable, NetSerializable]
public sealed class EnergyFitPartMessage(ProtoId<EnergyPartPrototype> part, bool institute) : BoundUserInterfaceMessage
{
    public readonly ProtoId<EnergyPartPrototype> Part = part;
    public readonly bool Institute = institute;
}

[Serializable, NetSerializable]
public sealed class EnergyRemovePartMessage(EnergyPartSlot slot) : BoundUserInterfaceMessage
{
    public readonly EnergyPartSlot Slot = slot;
}

/// <summary>Shows the laser or the plasma side of an arm laser.</summary>
[Serializable, NetSerializable]
public sealed class EnergySideMessage(bool plasma) : BoundUserInterfaceMessage
{
    public readonly bool Plasma = plasma;
}

/// <summary>Takes a loose part out of the desk's drawer.</summary>
[Serializable, NetSerializable]
public sealed class EnergyTakePartMessage(ProtoId<EnergyPartPrototype> part, bool institute) : BoundUserInterfaceMessage
{
    public readonly ProtoId<EnergyPartPrototype> Part = part;
    public readonly bool Institute = institute;
}

[Serializable, NetSerializable]
public sealed class EnergyTakeAllPartsMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergyMakePartMessage(ProtoId<EnergyPartPrototype> part) : BoundUserInterfaceMessage
{
    public readonly ProtoId<EnergyPartPrototype> Part = part;
}

[Serializable, NetSerializable]
public sealed class EnergyOpenLatheMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergyEjectGunMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergyScrapGunMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergySolderBurnMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergySolderCancelMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class EnergySolderFinishMessage(List<List<int>> routes, List<float> solder, List<bool> cold, float match) : BoundUserInterfaceMessage
{
    public readonly List<List<int>> Routes = routes;
    public readonly List<float> Solder = solder;
    public readonly List<bool> Cold = cold;
    public readonly float Match = match;
}
