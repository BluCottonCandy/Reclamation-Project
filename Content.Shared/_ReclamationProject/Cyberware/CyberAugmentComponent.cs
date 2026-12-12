// #Reclamation Project - augments: one installable augment (a subdermal implant).
using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Where an augment sits in the body. Each slot holds 2 augments, except spine, eyes and liver (1).</summary>
public enum CyberSlot : byte
{
    Brain,
    Eyes,
    Spine,
    Heart,
    Lungs,
    Liver,
    Kidneys,
    Stomach,
    Chest,
    Skeleton,
    Muscle,
    LeftArm,
    RightArm,
    Legs,
    Arm, // fits whichever arm is free
}

public enum CyberTier : byte
{
    Normal,
    Advanced,
}

/// <summary>
/// An augment. It lives in the body's implant container, put there by an augment implanter or the Augment chamber.
/// While it is "active" (installed, not broken, not shut down by the Director, not knocked out by overload)
/// its stats count toward the body's <see cref="CyberBodyComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CyberAugmentComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public CyberSlot Slot;

    [DataField, AutoNetworkedField]
    public CyberTier Tier = CyberTier.Normal;

    /// <summary>Capacity points it costs. A human has 6.</summary>
    [DataField, AutoNetworkedField]
    public int Cost = 1;

    /// <summary>Made by the Institute: carries the Director's backdoor. Never shown in name, sprite or examine text.</summary>
    [DataField]
    public bool InstituteMade;

    /// <summary>Dead for good (a backdoor cut-out went wrong). Reinstalling does not fix it.</summary>
    [DataField, AutoNetworkedField]
    public bool Broken;

    /// <summary>Switched off by the Director.</summary>
    [DataField, AutoNetworkedField]
    public bool ShutDown;

    /// <summary>The backdoor was cut out this round: it drops off the Director's list ("signal lost").</summary>
    [DataField]
    public bool BackdoorCut;

    /// <summary>Knocked out for a moment by overload twitching.</summary>
    [DataField]
    public TimeSpan OverloadOffUntil;

    /// <summary>Which body it's in, if any.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Body;

    /// <summary>Whether its effects are on right now.</summary>
    [DataField, AutoNetworkedField]
    public bool Active;

    // ---- simple stats, summed into the body ----

    /// <summary>Run speed multiplier, e.g. 1.1 = +10%.</summary>
    [DataField]
    public float SpeedMultiplier = 1f;

    /// <summary>Melee damage multiplier, e.g. 1.1 = +10%.</summary>
    [DataField]
    public float MeleeMultiplier = 1f;

    /// <summary>#Reclamation Project - extra punch damage (bare hands only), e.g. 1.25 = +25%.</summary>
    [DataField]
    public float UnarmedMultiplier = 1f;

    /// <summary>Damage the body takes is changed by this set (armour-like).</summary>
    [DataField]
    public ProtoId<DamageModifierSetPrototype>? DamageModifierSet;

    /// <summary>Slowdown from damage is multiplied by this (0 = none, 0.5 = half).</summary>
    [DataField]
    public float DamageSlowdownMultiplier = 1f;

    /// <summary>Bleeding stops this much faster per tick (added to the body's own rate).</summary>
    [DataField]
    public float BleedReductionBonus;

    /// <summary>Blood refills this many times faster.</summary>
    [DataField]
    public float BloodRefreshMultiplier = 1f;

    /// <summary>Extra capacity points (Neural Expansion).</summary>
    [DataField]
    public int CapacityBonus;

    /// <summary>Extra strength for grab contests.</summary>
    [DataField]
    public int GrabStrengthBonus;
}
