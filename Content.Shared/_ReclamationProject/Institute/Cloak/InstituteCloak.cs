// #Reclamation Project - the invisibility chip for Institute tablets (user, 2026-12-29). With the chip in, whoever carries the
// tablet gets a button that makes them invisible. It runs on the tablet's power cell, the same one the signal jammer uses.
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Cloak;

/// <summary>On a chipped tablet or a suit with a built-in chip.</summary>
[RegisterComponent]
public sealed partial class InstituteCloakComponent : Component
{
    /// <summary>Built into outer clothing and powered only while worn with its attached helmet deployed.</summary>
    [DataField]
    public bool IntegratedSuit;

    /// <summary>The item slot the chip goes in.</summary>
    [DataField]
    public string Slot = "cloak_chip";

    [DataField]
    public EntProtoId Action = "ActionInstituteCloak";

    [DataField]
    public EntityUid? ActionEntity;

    /// <summary>Charge used each second. A full medium power cell (720) lasts 15 minutes.</summary>
    [DataField]
    public float Watts = 0.8f;

    /// <summary>How long somebody flickers in and out of sight after they shoot or hit somebody.</summary>
    [DataField]
    public TimeSpan FlickerTime = TimeSpan.FromSeconds(1.5);

    [DataField]
    public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Machines/button.ogg");
}

/// <summary>On whoever the tablet is hiding right now.</summary>
[RegisterComponent]
public sealed partial class InstituteCloakedComponent : Component
{
    [ViewVariables]
    public EntityUid Tablet;

    /// <summary>They flicker until then, and creatures can find them.</summary>
    [ViewVariables]
    public TimeSpan FlickerUntil;

    [ViewVariables]
    public TimeSpan NextFlicker;

    /// <summary>Showing for a moment, in the middle of a flicker.</summary>
    [ViewVariables]
    public bool Showing;

    [ViewVariables]
    public TimeSpan NextDrain;

    [ViewVariables]
    public bool Warned;
}

public sealed partial class InstituteCloakActionEvent : InstantActionEvent;

/// <summary>What the tablet's "Stealth" tab shows (user, 2026-12-29). Only sent to whoever has the tablet open.</summary>
/// <param name="chip">Without a chip there is no tab.</param>
/// <param name="charge">0 to 1, or null without a power cell.</param>
/// <param name="secondsLeft">How long the cell keeps somebody hidden, with whatever else is using it right now.</param>
/// <param name="jamming">The signal jammer is using the same cell.</param>
[Serializable, NetSerializable]
public sealed class InstituteCloakStatusMessage(bool chip, bool on, float? charge, int secondsLeft, bool jamming) : BoundUserInterfaceMessage
{
    public readonly bool Chip = chip;
    public readonly bool On = on;
    public readonly float? Charge = charge;
    public readonly int SecondsLeft = secondsLeft;
    public readonly bool Jamming = jamming;
}
