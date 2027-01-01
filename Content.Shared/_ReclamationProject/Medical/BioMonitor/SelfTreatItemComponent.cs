// #Reclamation Project - which medical minigame an item opens on the bio-monitor, and wound infection.
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared._Shitmed.Targeting;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Medical.BioMonitor;

/// <summary>
/// Picks the minigame for this item. Bandages, burn creams and blood packs don't need it: those are recognised by what they heal.
/// </summary>
[RegisterComponent]
public sealed partial class SelfTreatItemComponent : Component
{
    [DataField(required: true)]
    public SelfTreatKind Kind;

    /// <summary>Picture in the minigame: stimpak, superstimpak, antidote, medx, radaway.</summary>
    [DataField]
    public string Look = string.Empty;

    /// <summary>Medicine the bonus below is for. A Stimpak refilled with water gives no bonus.</summary>
    [DataField]
    public List<ProtoId<ReagentPrototype>> Reagents = new();

    /// <summary>Extra healing for a clean injection with a full dose (less after mistakes).</summary>
    [DataField]
    public DamageSpecifier BodyBonus = new();

    /// <summary>The same, for the limb it was injected into.</summary>
    [DataField]
    public DamageSpecifier LimbBonus = new();
}

/// <summary>
/// Heals what bandages can't, without surgery: organs, a chest packed with gauze, and limbs that can't heal all the way.
/// Only through the bio-monitor's minigame, on the part it is used on.
/// </summary>
[RegisterComponent]
public sealed partial class DeepHealingComponent : Component
{
    /// <summary>Percent given back by a clean minigame with a full dose. Mistakes lower it to about half.</summary>
    [DataField(required: true)]
    public float Points;
}

/// <summary>Infected wounds: body part and how bad (0..100).</summary>
[RegisterComponent]
public sealed partial class WoundInfectionComponent : Component
{
    [DataField]
    public Dictionary<TargetBodyPart, float> Parts = new();

    [DataField]
    public TimeSpan NextTick;

    [DataField]
    public TimeSpan NextMessage;
}

/// <summary>Cleans infected wounds. Used in hand or on someone it's the ordinary way; on the bio-monitor it's the minigame.</summary>
[RegisterComponent]
public sealed partial class AntisepticComponent : Component
{
    [DataField]
    public int Uses = 6;

    /// <summary>Seconds for the ordinary way.</summary>
    [DataField]
    public float Delay = 6f;

    /// <summary>How much infection the ordinary way takes off.</summary>
    [DataField]
    public float Strength = 50f;
}

[Serializable, NetSerializable]
public sealed partial class AntisepticDoAfterEvent : SimpleDoAfterEvent;
