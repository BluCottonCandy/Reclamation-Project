// #Reclamation Project - Synth Vat: a person climbs into the left pod, a synth that looks exactly like them
// walks out of the right pod. The old body turns into blood and sludge. This round only.
using Content.Shared.Damage.Prototypes;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.SynthVat;

[RegisterComponent]
public sealed partial class SynthVatComponent : Component
{
    /// <summary>The left pod: holds the person.</summary>
    [DataField]
    public string PodContainer = "synthvat_pod";

    /// <summary>#Reclamation Project - the brain chip slot. A chip on its own (no skeleton parts) makes an Augmented Human.</summary>
    public const string ChipSlot = "synthvat_chip";

    /// <summary>#Reclamation Project - one item slot per skeleton part. All 7 have to be in, all the same kind.</summary>
    public static readonly Dictionary<SynthBonePart, string> PartSlots = new()
    {
        [SynthBonePart.Skull] = "synthvat_skull",
        [SynthBonePart.Ribcage] = "synthvat_ribcage",
        [SynthBonePart.Pelvis] = "synthvat_pelvis",
        [SynthBonePart.LeftArm] = "synthvat_left_arm",
        [SynthBonePart.RightArm] = "synthvat_right_arm",
        [SynthBonePart.LeftLeg] = "synthvat_left_leg",
        [SynthBonePart.RightLeg] = "synthvat_right_leg",
    };

    [DataField]
    // #Reclamation Project - exactly one play of the "working" animation (5.82 s: synthvat.gif after the person steps in,
    // so the synth steps out as the animation ends.
    public TimeSpan Duration = TimeSpan.FromSeconds(5.82);

    /// <summary>What the old body leaves behind (goes into the biomass reclaimer).</summary>
    [DataField]
    public EntProtoId Sludge = "RPSynthVatSludge";

    [DataField]
    public float BloodSpilled = 60f;

    [ViewVariables]
    public TimeSpan? EndTime;
}

/// <summary>Loaded into the Synth Vat. Decides what kind of synth walks out.</summary>
[RegisterComponent]
public sealed partial class SynthEndoskeletonComponent : Component
{
    [DataField(required: true)]
    public ProtoId<SpeciesPrototype> Species;

    /// <summary>#Reclamation Project - which bone this is. The vat needs all 7.</summary>
    [DataField(required: true)]
    public SynthBonePart Part;

    /// <summary>Courser frame: the synth also gets the exoskeleton armour.</summary>
    [DataField]
    public bool Exoskeleton;

    /// <summary>The player's saved character changes too, and they get the race's own whitelist (user, 2026-12-23).</summary>
    [DataField]
    public bool Permanent;
}

/// <summary>Courser exoskeleton from the Synth Vat: extra armour on top of everything else.</summary>
[RegisterComponent]
public sealed partial class SynthExoskeletonArmorComponent : Component
{
    [DataField]
    public ProtoId<DamageModifierSetPrototype> Modifiers = "RPCourserExoskeleton";
}

/// <summary>#Reclamation Project - the 7 parts of a synth skeleton.</summary>
[Serializable, NetSerializable]
public enum SynthBonePart : byte
{
    Skull,
    Ribcage,
    Pelvis,
    LeftArm,
    RightArm,
    LeftLeg,
    RightLeg,
}

[Serializable, NetSerializable]
public enum SynthVatVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum SynthVatState : byte
{
    Idle,
    Occupied,
    Working,
}
