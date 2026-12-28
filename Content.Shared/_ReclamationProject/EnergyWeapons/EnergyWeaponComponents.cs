// #Reclamation Project - energy weapon parts.
using Content.Shared.Damage.Prototypes;
using Content.Shared.Weapons.Ranged;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._ReclamationProject.EnergyWeapons;

/// <summary>The places on an energy weapon that take a part. Lens and Emitter are laser only, Nozzle and Chamber plasma only.</summary>
[Serializable, NetSerializable]
public enum EnergyPartSlot : byte
{
    Lens,
    Emitter,
    Nozzle,
    Chamber,
    Capacitor,
    Cooling,
    Muzzle,
    Chip,
}

[Serializable, NetSerializable]
public enum EnergyStat : byte
{
    Damage,
    FireRate,
    Power,
    Heat,
    Spread,
    Capacity,
    Speed,
    BoltSpeed,
}

/// <summary>What a part does besides changing numbers.</summary>
[Serializable, NetSerializable]
public enum EnergyPartEffect : byte
{
    None,
    Pierce,
    Ramp,
    Arc,
    ThinWalls,
    Split,
    Splash,
    Burn,
    Jet,
    Stream,
    Quiet,
    Burst,
    Overcharge,
    Dial,
    Governor,
    Biometric,
}

/// <summary>How well the part was soldered in. Only changes the part's bad side.</summary>
[Serializable, NetSerializable]
public enum SolderGrade : byte
{
    Messy,
    Good,
    Clean,
}

[Serializable, NetSerializable]
public enum EnergyLock : byte
{
    None,
    Overheated,
    Cooling,
}

/// <summary>A part that can be fitted to an energy weapon. All numbers are multipliers, 1 changes nothing.</summary>
[Prototype]
public sealed partial class EnergyPartPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public EnergyPartSlot Slot;

    [DataField(required: true)]
    public Dictionary<EnergyStat, float> Stats = new();

    /// <summary>Numbers the Institute version uses as they are, instead of the usual "half the bad side".</summary>
    [DataField]
    public Dictionary<EnergyStat, float> InstituteStats = new();

    [DataField]
    public EnergyPartEffect Effect;

    /// <summary>Text for the effect's good side.</summary>
    [DataField]
    public LocId? EffectText;

    /// <summary>Text for a bad side that isn't one of the numbers.</summary>
    [DataField]
    public LocId? CatchText;

    /// <summary>Replaces <see cref="CatchText"/> for the Institute version.</summary>
    [DataField]
    public LocId? InstituteCatchText;

    /// <summary>Solder joints. 0 means it just screws or bolts in.</summary>
    [DataField]
    public int Joints;

    /// <summary>Beam a laser fires with this lens. Its own damage is not used.</summary>
    [DataField]
    public ProtoId<HitscanPrototype>? Beam;

    /// <summary>Bolt a plasma gun fires with this nozzle, and the one for guns that fire three at once.</summary>
    [DataField]
    public EntProtoId? Bolt;

    [DataField]
    public EntProtoId? TripleBolt;

    /// <summary>Same, for a nozzle whose plasma lands instantly.</summary>
    [DataField]
    public ProtoId<HitscanPrototype>? InstantBolt;

    [DataField]
    public ProtoId<HitscanPrototype>? TripleInstantBolt;

    /// <summary>Colour of the glowing bits on the gun, and of the wave in the tuning step.</summary>
    [DataField]
    public Color? Color;

    /// <summary>Turns this share of the damage into another type.</summary>
    [DataField]
    public ProtoId<DamageTypePrototype>? ConvertTo;

    [DataField]
    public float ConvertShare;

    /// <summary>The loose part.</summary>
    [DataField(required: true)]
    public EntProtoId Item;

    /// <summary>Null when there is no Institute version.</summary>
    [DataField]
    public EntProtoId? InstituteItem;
}

/// <summary>A loose part you can fit to a gun at an energy weapon workbench.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class EnergyPartComponent : Component
{
    [DataField(required: true)]
    public ProtoId<EnergyPartPrototype> Part;

    [DataField]
    public bool Institute;
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class FittedEnergyPart
{
    [DataField(required: true)]
    public ProtoId<EnergyPartPrototype> Part;

    [DataField]
    public bool Institute;

    /// <summary>
    /// #Reclamation Project - the Director fitted this one themselves (user, 2026-12-28): hardly any bad side, and a
    /// bigger good one. Set where the part is fitted, from who is at the desk, never from the window.
    /// </summary>
    [DataField]
    public bool Director;

    [DataField]
    public SolderGrade Grade = SolderGrade.Good;
}

/// <summary>
/// A laser or plasma gun that takes parts. With no parts it works exactly like it did before.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedEnergyWeaponSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class EnergyWeaponComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Plasma;

    /// <summary>The arm laser: laser parts and plasma parts at the same time. The cell in it decides which side is in use,
    /// and <see cref="Plasma"/> and <see cref="Parts"/> are that side.</summary>
    [DataField]
    public bool Dual;

    /// <summary>Not plasma, but it fires bolts instead of a beam. A lens has nothing to shape, so there is no place for one.</summary>
    [DataField]
    public bool Bolts;

    /// <summary>It knocks people out instead of hurting them: <see cref="Damage"/> is how much a shot stuns.</summary>
    [DataField]
    public bool Stuns;

    /// <summary>Damage of a whole shot without parts. Tests check this against what the gun really fires.</summary>
    [DataField(required: true)]
    public float Damage;

    /// <summary>What a full cell holds and what a normal shot uses, for the numbers at the workbench.</summary>
    [DataField(required: true)]
    public float CellCharge;

    [DataField(required: true)]
    public float ShotCost;

    /// <summary>Bolts per shot of a plasma gun.</summary>
    [DataField]
    public int Pellets = 1;

    /// <summary>Bolt a plasma gun fires instead of the one from its cartridge.</summary>
    [DataField]
    public EntProtoId? Bolt;

    [DataField, AutoNetworkedField]
    public Dictionary<EnergyPartSlot, FittedEnergyPart> Parts = new();

    /// <summary>Parts of the side that is not in use, for <see cref="Dual"/>.</summary>
    [DataField, AutoNetworkedField]
    public Dictionary<EnergyPartSlot, FittedEnergyPart> OtherParts = new();

    /// <summary>0 low, 1 normal, 2 high. Only used with a Wattz regulator.</summary>
    [DataField, AutoNetworkedField]
    public int Dial = 1;

    [DataField, AutoNetworkedField]
    public bool Overcharged;

    /// <summary>Heat at <see cref="HeatTime"/>, 0 to 100. It drops over time, use the system to read it.</summary>
    [AutoNetworkedField]
    public float Heat;

    [AutoNetworkedField]
    public TimeSpan HeatTime;

    [AutoNetworkedField]
    public EnergyLock Lock;

    /// <summary>The "getting hot" beep already sounded. It can again once the gun has cooled a bit.</summary>
    [ViewVariables]
    public bool HeatWarned;

    /// <summary>People a Biometric lock lets fire. Empty until someone sets it.</summary>
    [AutoNetworkedField]
    public HashSet<EntityUid> Owners = new();

    /// <summary>The next person to use the gun in their hand is added to the owners.</summary>
    [AutoNetworkedField]
    public bool Learning;

    [DataField, AutoNetworkedField]
    public EntityUid? ChipAction;

    /// <summary>Sprite with every part drawn to fit this gun. One state per part.</summary>
    [DataField(required: true)]
    public ResPath PartsSprite;
}

/// <summary>Damage left to do to someone covered in burning slag.</summary>
[RegisterComponent]
public sealed partial class SlagBurnComponent : Component
{
    [ViewVariables]
    public float Remaining;

    [ViewVariables]
    public float PerSecond;

    [ViewVariables]
    public TimeSpan NextTick;

    [ViewVariables]
    public EntityUid? Source;
}

/// <summary>Counts hits in a row for the Photon agitator.</summary>
[RegisterComponent]
public sealed partial class EnergyRampComponent : Component
{
    [ViewVariables]
    public EntityUid? Target;

    [ViewVariables]
    public int Hits;

    [ViewVariables]
    public TimeSpan LastHit;
}

/// <summary>On a plasma bolt fired by a gun with parts: what happens where it lands.</summary>
[RegisterComponent]
public sealed partial class EnergyBoltComponent : Component
{
    [ViewVariables]
    public float SplashShare;

    [ViewVariables]
    public float BurnShare;

    /// <summary>Damage of this bolt, without what it does to walls.</summary>
    [ViewVariables]
    public float Damage;
}

/// <summary>Raised on the gun: which beam comes out. Runs on the client too, so your own shots are drawn right.</summary>
[ByRefEvent]
public record struct GunResolveHitscanEvent(HitscanPrototype Hitscan);

/// <summary>Raised on the gun: which bolt comes out. If Hitscan is set, it fires that instead of a bolt.</summary>
[ByRefEvent]
public record struct GunResolveBoltEvent(EntProtoId Bolt, HitscanPrototype? Hitscan = null);

/// <summary>Raised on a gun with its own battery after it switched to another kind of shot.</summary>
[ByRefEvent]
public readonly record struct BatteryFireModeChangedEvent;

/// <summary>Pressed the Overcharge or Power button of the chip in the gun.</summary>
public sealed partial class EnergyChipActionEvent : Content.Shared.Actions.InstantActionEvent;
