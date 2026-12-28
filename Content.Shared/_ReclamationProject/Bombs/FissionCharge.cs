// #Reclamation Project - the Institute's fission charge: drills itself into the floor and takes a payload (user, 2026-12-27).
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Bombs;

/// <summary>Flips on for the last few seconds, so the charge flashes red.</summary>
[Serializable, NetSerializable]
public enum FissionChargeVisuals : byte
{
    Hot,
}

/// <summary>What the charge is loaded with.</summary>
public enum ChargePayload : byte
{
    /// <summary>Nothing fitted: the plain 35-tile blast.</summary>
    Blast,
    Fire,
    Gas,
    Radiation,
}

/// <summary>On the charge itself.</summary>
[RegisterComponent]
public sealed partial class FissionChargeComponent : Component
{
    [DataField] public string Slot = "payload";

    /// <summary>What's fitted right now. Worked out from the canister in the slot.</summary>
    [ViewVariables] public ChargePayload Fitted = ChargePayload.Blast;

    /// <summary>How many tiles across the blast is. Turn it up for a bigger bang (user, 2026-12-27).</summary>
    [DataField] public int Tiles = 35;
    [DataField] public int MinTiles = 5;
    [DataField] public int MaxTiles = 80;

    /// <summary>
    /// The size it was built around. A bigger setting takes longer to drill in and starts flashing sooner, so a
    /// city-killer gives everyone more warning.
    /// </summary>
    [DataField] public int BaseTiles = 35;

    /// <summary>How big its own blast is, taken from the prototype when it spawns.</summary>
    [ViewVariables] public string BaseType = "HardBomb";
    [ViewVariables] public float BaseTotal;
    [ViewVariables] public float BaseSlope;
    [ViewVariables] public float BaseMax;

    /// <summary>How many seconds are left when it starts flashing and beeping fast.</summary>
    [DataField] public float FlashFrom = 10f;

    /// <summary>How long each flash lasts.</summary>
    [DataField] public float FlashRate = 0.25f;

    /// <summary>Beeping once it is flashing.</summary>
    [DataField] public SoundSpecifier PanicBeep = new SoundPathSpecifier("/Audio/Machines/Nuke/angry_beep.ogg");

    [DataField] public float PanicBeepInterval = 0.4f;

    /// <summary>The last seconds before it goes: the core spins up and the beeping stops.</summary>
    [DataField] public SoundSpecifier ChargeSound = new SoundPathSpecifier("/Audio/Effects/Grenades/SelfDestruct/SDS_Charge.ogg");

    /// <summary>How long that sound runs for, so it finishes right as the bomb goes off.</summary>
    [DataField] public float ChargeFrom = 3.9f;

    [ViewVariables] public bool Charging;

    /// <summary>The drill, and the clunk when the legs hit home.</summary>
    [DataField] public SoundSpecifier DrillSound = new SoundPathSpecifier("/Audio/Mecha/sound_mecha_hydraulic.ogg");

    [DataField] public SoundSpecifier LockSound = new SoundPathSpecifier("/Audio/Effects/metal_crunch.ogg");

    /// <summary>Seconds left of the drilling noise before the legs lock.</summary>
    [ViewVariables] public float? Locking;

    [ViewVariables] public bool Flashing;
    [ViewVariables] public bool Panicking;

    /// <summary>Its legs are in the floor: it can't be moved, boxed or pulled away.</summary>
    [ViewVariables] public bool Drilled;

    /// <summary>The canister somebody pulled out while it was ticking. It goes off on the next tick (user, 2026-12-28).</summary>
    [ViewVariables] public EntityUid? Pulled;

    /// <summary>Seconds left when it says its last words. Setting it off by mistake leaves this long too (user, 2026-12-28).</summary>
    [DataField] public float FarewellFrom = 2.5f;
    [DataField] public LocId Farewell = "fission-charge-farewell";
    [ViewVariables] public bool Said;

    /// <summary>Somebody set it off: a last mistake, or the payload pulled out. Nothing can stop it any more.</summary>
    [ViewVariables] public bool Doomed;

    /// <summary>
    /// Defused, but its anti-tamper still works: it stays bolted down, and moving it sets off what is left of the core
    /// (user, 2026-12-28).
    /// </summary>
    [ViewVariables] public bool Defused;
    [ViewVariables] public bool Tampered;
    /// <summary>The last one to put a wrench to it, for the admin log.</summary>
    [ViewVariables] public EntityUid? Wrencher;

    /// <summary>How big that blast is, next to the size on the dial.</summary>
    [DataField] public float TamperSize = 0.25f;

    /// <summary>It has gone off, so nothing can set it off a second time.</summary>
    [ViewVariables] public bool Spent;

    /// <summary>What Overwatch keeps watching once the charge itself is gone (user, 2026-12-28).</summary>
    [DataField] public EntProtoId Aftermath = "ReclamationFissionAftermath";
}

/// <summary>
/// #Reclamation Project - an unseen eye left where a charge went off, so Overwatch sees the blast and what it left
/// instead of losing the picture (user, 2026-12-28). It clears itself away.
/// </summary>
[RegisterComponent]
public sealed partial class ChargeAftermathComponent : Component;

/// <summary>
/// #Reclamation Project - ground a charge has left burning: anything standing in it catches fire until it cools
/// (user, 2026-12-27). The fire payload sets the place alight with it, and a fallout charge leaves the ground
/// burning hot for its first minute. The rads are a separate, much longer thing.
/// </summary>
[RegisterComponent]
public sealed partial class BurningGroundComponent : Component
{
    /// <summary>How far the hot ground reaches, in tiles. The charge sets this from its own yield.</summary>
    [DataField] public float Radius = 17.5f;

    /// <summary>Fire stacks put on anything standing in it, each time it burns.</summary>
    [DataField] public float Stacks = 2f;

    /// <summary>Seconds between burns.</summary>
    [DataField] public float Interval = 1.5f;

    [ViewVariables] public float Next;
}

/// <summary>On a payload canister that goes into the charge.</summary>
[RegisterComponent]
public sealed partial class ChargePayloadComponent : Component
{
    [DataField(required: true)] public ChargePayload Kind;

    /// <summary>For the gas payload: what it sprays.</summary>
    [DataField] public string Solution = "payload";
}

/// <summary>
/// #Reclamation Project - this cloud creeps under doors (user, 2026-12-27). Walls and windows still stop it, but a
/// closed airlock is not a seal: Institute dispersal gas gets past it.
/// </summary>
[RegisterComponent]
public sealed partial class SeepsThroughDoorsComponent : Component;
