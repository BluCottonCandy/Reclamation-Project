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
    /// <summary>#Reclamation Project - 0..100 how infected the wound on this part is.</summary>
    public float Infection;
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
    /// <summary>#Reclamation Project - how fast it bleeds inside.</summary>
    public float InternalBleedRate;
    /// <summary>#Reclamation Project - 0..100, added up from the injuries. A painkiller cuts it to a quarter.</summary>
    public float Pain;
    public bool PainDulled;
    /// <summary>#Reclamation Project - drug they're addicted to, empty if none.</summary>
    public string Addiction = string.Empty;
    public bool Withdrawal;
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
    /// <summary>#Reclamation Project - what is wrong with your own body and how to fix it, most urgent first (self only).</summary>
    public List<BioMonitorFix> Fixes = new();
    /// <summary>#Reclamation Project - limbs off and on, organs out and in.</summary>
    public List<BioMonitorOperation> Operations = new();
}

/// <summary>#Reclamation Project - kinds of lines in the HEAL YOURSELF list.</summary>
[Serializable, NetSerializable]
public enum BioMonitorProblem : byte
{
    InternalBleeding,
    Bleeding,
    Stuck,
    Fracture,
    Poison,
    LowBlood,
    Organ,
    /// <summary>The chest is packed with gauze and can't heal all the way until surgery.</summary>
    Packed,
    Burn,
    Wound,
    /// <summary>An organ that failed before and lost part of its strength.</summary>
    Scar,
    /// <summary>A limb that can't heal all the way.</summary>
    WeakLimb,
    /// <summary>Damage to the whole body that no bandage helps with: hunger, thirst, lack of air, cell damage.</summary>
    Exhausted,
    Infection,
    Radiation,
    Pain,
    Missing,
}

/// <summary>#Reclamation Project - one line in the HEAL YOURSELF list: a problem, and what its button does.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorFix
{
    public BioMonitorProblem Problem;
    /// <summary>A Shitmed TargetBodyPart value.</summary>
    public ushort Part;
    public float Amount;
    /// <summary>The minigame it opens.</summary>
    public SelfTreatKind Kind;
    /// <summary>What is stuck, which organ, or what is missing.</summary>
    public string Name = string.Empty;
    /// <summary>The item that will be used.</summary>
    public NetEntity? Item;
    public string ItemName = string.Empty;
    public string? Prototype;
    /// <summary>Scalpel for operating instead, if surgery is possible too. It is always a choice, never needed.</summary>
    public NetEntity? Surgery;
    /// <summary>More damaged organs in the same part.</summary>
    public int More;
    /// <summary>The thing to pull out.</summary>
    public NetEntity? Stuck;
    public float Seconds;
    /// <summary>Text key: why it can't be done right now. Empty = the button works.</summary>
    public string Need = string.Empty;
    /// <summary>For a missing limb or organ: the things still needed to put it back (text keys).</summary>
    public List<string> Needs = new();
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
    // #Reclamation Project - 2026-12-28: a minigame for every treatment.
    /// <summary>Bandage the chest or head: pad on, then round and round.</summary>
    BodyWrap,
    /// <summary>After the bone is set: boards and straps.</summary>
    Splint,
    Tourniquet,
    /// <summary>Blood pack or RadAway: needle in, bag up.</summary>
    Drip,
    /// <summary>Stimpaks and antidote: they empty themselves, so press and hold.</summary>
    AutoInject,
    /// <summary>Med-X and ordinary syringes: a plunger to push.</summary>
    Syringe,
    Burn,
    Stitch,
    /// <summary>Dirty or infected wound: pick the dirt out, rinse.</summary>
    Clean,
    /// <summary>Repair an organ.</summary>
    Surgery,
    /// <summary>Cut a limb off.</summary>
    CutOff,
    /// <summary>Put a limb back on.</summary>
    PutOn,
    /// <summary>Take an organ out.</summary>
    TakeOut,
    /// <summary>Put an organ in.</summary>
    PutIn,
}

/// <summary>Client to server: treat this body part on myself with what I'm holding (bandage/gauze = wrap, splint = set bone).</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorTreatRequest : EntityEventArgs
{
    /// <summary>A Shitmed TargetBodyPart value.</summary>
    public ushort Part;
    /// <summary>#Reclamation Project - the item dragged from the hands/belt bar. Null = what's in the active hand.</summary>
    public NetEntity? Item;
    /// <summary>#Reclamation Project - from the HEAL YOURSELF list: treat exactly this wound, don't pack the chest instead.</summary>
    public bool Exact;
}

/// <summary>#Reclamation Project - an operation that is possible on the body on screen: limbs off and on, organs out and in.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorOperation
{
    public SelfTreatKind Kind;
    /// <summary>A Shitmed TargetBodyPart value.</summary>
    public ushort Part;
    /// <summary>Which organ. Empty for limbs.</summary>
    public string Organ = string.Empty;
    /// <summary>What is still missing (text keys). Empty = the button works.</summary>
    public List<string> Needs = new();
}

/// <summary>Client to server: do this operation on the body the bio-monitor is open on.</summary>
[Serializable, NetSerializable]
public sealed class BioMonitorOperateRequest : EntityEventArgs
{
    public SelfTreatKind Kind;
    public ushort Part;
    public string Organ = string.Empty;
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
    /// <summary>How many of the same item they carry (stacks count as one).</summary>
    public int Count = 1;
}

/// <summary>
/// Client to server: the "Stop the bleeding" button. Fixes the internal bleeding of whoever the bio-monitor is open on,
/// with a hemostat or gauze from anywhere on you (user, 2026-12-25).
/// </summary>
[Serializable, NetSerializable]
public sealed class BioMonitorStopBleedRequest : EntityEventArgs;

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
    /// <summary>Which picture: stimpak, superstimpak, antidote, medx, syringe, radaway, or the organ for surgery.</summary>
    public string Look = string.Empty;
    /// <summary>Colour of what's in the syringe.</summary>
    public Color Liquid = Color.White;
    /// <summary>0..1 how full it is before and after this dose.</summary>
    public float LevelFrom = 1f;
    public float LevelTo;
    /// <summary>Surgery: there is old gauze to take out first.</summary>
    public bool Packed;
    /// <summary>Cutting a limb off: a tourniquet is on, so it bleeds a lot less.</summary>
    public bool Tourniquet;
    /// <summary>This can also be done the ordinary way (shows the button).</summary>
    public bool NormalWay = true;
}

/// <summary>Client to server: skip the minigame, do it the ordinary way with the same item.</summary>
[Serializable, NetSerializable]
public sealed class SelfTreatNormalMessage : EntityEventArgs
{
    public int Id;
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
