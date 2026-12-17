// #Reclamation Project - augments: the augment totals on a body.
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>
/// Put on any body that has (or had) augments. Holds capacity and the summed stats of every active augment,
/// networked so movement speed is predicted correctly.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CyberBodyComponent : Component
{
    /// <summary>Capacity every human starts with.</summary>
    [DataField, AutoNetworkedField]
    public int BaseCapacity = 6;

    /// <summary>Body Expander doses taken (max 4). Saved with the character.</summary>
    [DataField, AutoNetworkedField]
    public int ExpanderDoses;

    /// <summary>Capacity added by active augments (Neural Expansion).</summary>
    [DataField, AutoNetworkedField]
    public int AugmentCapacityBonus;

    /// <summary>Lets the surgery UI see whether anything can be extracted, including zero-cost augments.</summary>
    [DataField, AutoNetworkedField]
    public bool HasInstalledAugments;

    /// <summary>Capacity points used by installed augments (working or not).</summary>
    [DataField, AutoNetworkedField]
    public int Used;

    /// <summary>Over the limit: twitching, pain, augments shutting off.</summary>
    [DataField, AutoNetworkedField]
    public bool Overloaded;

    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1f;

    [DataField, AutoNetworkedField]
    public float MeleeMultiplier = 1f;

    /// <summary>#Reclamation Project - extra damage for bare-handed punches, on top of the melee bonus.</summary>
    [DataField, AutoNetworkedField]
    public float UnarmedMultiplier = 1f;

    [DataField, AutoNetworkedField]
    public float DamageSlowdownMultiplier = 1f;

    [DataField, AutoNetworkedField]
    public int GrabStrengthBonus;

    // Server-only derived deadline. Rebuilt from the installed augments after loading.
    public TimeSpan NextAugmentRecovery;

    /// <summary>Next overload twitch.</summary>
    [DataField]
    public TimeSpan NextOverloadTick;

    /// <summary>Blood values before any augment touched them, so they can be put back.</summary>
    [DataField]
    public float? OriginalBleedReduction;

    [DataField]
    public float? OriginalBloodRefresh;

    public const int ExpanderCapacityPerDose = 8;
    public const int MaxExpanderDoses = 4;

    public int Capacity => BaseCapacity + AugmentCapacityBonus + ExpanderDoses * ExpanderCapacityPerDose;
}
