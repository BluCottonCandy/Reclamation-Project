// #Reclamation Project - Pip-Boy bio-monitor network messages
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Medical.BioMonitor;

[Serializable, NetSerializable]
public enum BioMonitorSource : byte
{
    PipBoy,
    Intelligence,
    Scanner,
    /// <summary>An admin looking from the right-click Admin menu. Works from a ghost, asks nobody.</summary>
    Admin,
}

[Serializable, NetSerializable]
public sealed class BioMonitorEmbedState
{
    public NetEntity Item;
    public string Name = string.Empty;
    public string? Prototype;
    public bool Deep;
    /// <summary>Seconds it takes the viewer to pull it out right now.</summary>
    public float Seconds;
    /// <summary>The viewer can't remove this one (deep and no hemostat in hand).</summary>
    public bool NeedsTool;
    /// <summary>0..1 chance pulling it out makes the wound bleed, for this viewer.</summary>
    public float BleedRisk;
    public bool HeavyBleed;
}

[Serializable, NetSerializable]
public enum BioMonitorChemKind : byte
{
    Other,
    Medicine,
    Drug,
    Poison,
}

[Serializable, NetSerializable]
public sealed class BioMonitorChem
{
    public string Name = string.Empty;
    public float Quantity;
    public BioMonitorChemKind Kind;
}

[Serializable, NetSerializable]
public sealed class BioMonitorPartState
{
    /// <summary>A Shitmed TargetBodyPart value (sent as a number).</summary>
    public ushort Part;
    public bool Missing;
    /// <summary>0..100</summary>
    public float Health = 100f;
    public bool Fracture;
    public bool Splinted;
    /// <summary>0..100 how far the broken bone has knitted.</summary>
    public float FractureHealing;
    /// <summary>Rough minutes until it heals on its own at the current rate (bed rest is faster).</summary>
    public int FractureMinutesLeft;
    public Dictionary<string, float> Damage = new();
    public List<BioMonitorEmbedState> Embedded = new();
}

/// <summary>Server to client: open or refresh the bio-monitor window.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorStateMessage : EntityEventArgs
{
    public NetEntity Target;
    public string TargetName = string.Empty;
    public BioMonitorSource Source;
    public bool Self;
    public bool Dead;
    public bool Critical;
    /// <summary>0..100</summary>
    public float Overall = 100f;
    /// <summary>0..100</summary>
    public float Blood = 100f;
    public float BleedRate;
    public bool InternalBleeding;
    /// <summary>The torso is packed with gauze: internal bleeding stopped, but it can't heal past 70% until surgery.</summary>
    public bool Packed;
    public List<string> OrganFindings = new();
    public float? TemperatureC;
    public string Hunger = string.Empty;
    public string Thirst = string.Empty;
    public float Radiation;
    /// <summary>Radiation hitting them right now, rads per second.</summary>
    public float RadExposure;
    public bool RadAway;
    public bool RadX;
    public float Suffocation;
    public int Pulse;
    public bool ViewerHasTool;
    public bool ViewerSkilled;
    /// <summary>The viewer is Institute staff or a synth: use the Institute-styled screen.</summary>
    public bool InstituteStyle;
    /// <summary>The patient is a Gen 3 synth / Courser: stuck fragments barely hurt them.</summary>
    public bool SyntheticPatient;
    public List<BioMonitorChem> Chemicals = new();
    /// <summary>Poison damage on the body right now.</summary>
    public float PoisonDamage;
    /// <summary>Whole-body damage by type (only types above zero), like a health analyzer shows.</summary>
    public Dictionary<string, float> BodyDamage = new();
    public float TotalDamage;
    public List<BioMonitorPartState> Parts = new();
    /// <summary>#Reclamation Project - organ scan: brain, eyes, heart, lungs, liver, kidneys, stomach.</summary>
    public List<BioMonitorOrganState> Organs = new();
    /// <summary>#Reclamation Project - medical items the viewer carries (self only), for the hands/belt bar.</summary>
    public List<BioMonitorCarriedItem> Carried = new();
}

/// <summary>Server to client: close the window. Client to server: I closed it.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorCloseMessage : EntityEventArgs;

/// <summary>Client to server: pull this embedded item out of the monitored body.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorRemoveRequest : EntityEventArgs
{
    public NetEntity Target;
    public NetEntity Item;
}

// #Reclamation Project - self-treatment minigames (bandage wrap, set bone, pull out, pack internal bleeding)

[Serializable, NetSerializable]
public enum SelfTreatKind : byte
{
    Wrap,
    SetBone,
    Pull,
    Pack,
}

/// <summary>Client to server: treat this body part on myself with what I'm holding (bandage/gauze = wrap, splint = set bone).</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorTreatRequest : EntityEventArgs
{
    /// <summary>A Shitmed TargetBodyPart value.</summary>
    public ushort Part;
    /// <summary>#Reclamation Project - the item dragged from the hands/belt bar. Null = what's in the active hand.</summary>
    public NetEntity? Item;
}

/// <summary>#Reclamation Project - one organ on the organ scan.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorOrganState
{
    /// <summary>brain, eyes, heart, lungs, liver, kidneys, stomach.</summary>
    public string Key = string.Empty;
    /// <summary>0..100</summary>
    public float Health = 100f;
    public bool Missing;
    /// <summary>Replaced by a cybernetic organ.</summary>
    public bool Cyber;
}

/// <summary>#Reclamation Project - a medical item the viewer carries (hands, belt, pockets, bags), for the hands/belt bar.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorCarriedItem
{
    public NetEntity Item;
    public string Name = string.Empty;
    public string? Prototype;
    public bool InHand;
}

/// <summary>Client to server: pack my internal bleeding with the gauze I'm holding (Field Medic only).</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorPackRequest : EntityEventArgs
{
    /// <summary>#Reclamation Project - gauze dragged from the hands/belt bar. Null = active hand.</summary>
    public NetEntity? Item;
}

/// <summary>Server to client: start a minigame.</summary>
[Serializable, NetSerializable]
public sealed class SelfTreatStartMessage : EntityEventArgs
{
    public int Id;
    public SelfTreatKind Kind;
    public ushort Part;
    /// <summary>Field Medic / INT 10 / synth: more forgiving.</summary>
    public bool Easy;
    /// <summary>Wrap: strips needed. Pack: gauze packs needed.</summary>
    public int Steps;
    /// <summary>Pull: the item's prototype, for the picture.</summary>
    public string? Prototype;
    public bool Deep;
    public bool InstituteStyle;
}

/// <summary>Client to server: a mess-up just happened (loose strip, let go off-line, pressed too hard).</summary>
[Serializable, NetSerializable]
public sealed class SelfTreatMistakeMessage : EntityEventArgs
{
    public int Id;
}

/// <summary>Client to server: the minigame ended.</summary>
[Serializable, NetSerializable]
public sealed class SelfTreatResultMessage : EntityEventArgs
{
    public int Id;
    /// <summary>False = closed / gave up.</summary>
    public bool Finished;
    /// <summary>Pull only: 0 = slow and careful, 1 = ripped out.</summary>
    public float Rough;
}

/// <summary>Server to client: stop the minigame (moved away, item gone, etc).</summary>
[Serializable, NetSerializable]
public sealed class SelfTreatCancelMessage : EntityEventArgs
{
    public int Id;
}
