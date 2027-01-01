using Content.Shared.Whitelist;
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunAttachments;

/// <summary>
/// Where a part sits on the gun, so the client can draw it without a hardcoded case per part.
/// </summary>
public enum GunAttachmentMount : byte
{
    /// <summary>On the end of the barrel, pointing the way the gun points.</summary>
    Muzzle,
    /// <summary>Hanging under the barrel.</summary>
    Under,
    /// <summary>Sitting on top of the receiver.</summary>
    Over,
    /// <summary>At the back, where the butt goes.</summary>
    Rear,
    /// <summary>Inside the receiver. Nothing shows.</summary>
    Hidden,
}

/// <summary>
/// Put on an attachment to say which sprite is drawn on the gun and where it hangs.
/// Replaces the old one-case-per-slot drawing code, so a new part is YAML only.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunAttachmentVisualComponent : Component
{
    /// <summary>RSI under Textures, e.g. _ReclamationProject/Objects/Weapons/GunAttachments/brake.rsi.</summary>
    [DataField(required: true)] public string Rsi = string.Empty;

    /// <summary>The on-gun state, usually the item's state with _a on the end.</summary>
    [DataField(required: true)] public string State = string.Empty;

    /// <summary>The pixel in that state that should land on the mount point.</summary>
    [DataField] public Vector2 Pivot = new(16, 16);

    /// <summary>What a folding stock looks like folded, if it has a second picture.</summary>
    [DataField] public string? FoldedState;

    [DataField] public Vector2 FoldedPivot = new(16, 16);

    /// <summary>For a stock: where its own held and worn pictures are, when the gun's pictures do not have it.</summary>
    [DataField] public string? HeldRsi;

    [DataField] public GunAttachmentMount Mount = GunAttachmentMount.Muzzle;

    /// <summary>Shifted along the barrel (+ forward) and across it (+ down), in pixels.</summary>
    [DataField] public Vector2 Nudge = Vector2.Zero;

    [DataField] public float Scale = 1f;

    /// <summary>Turned this far off the barrel line, for a part that sits at an angle.</summary>
    [DataField] public float Angle;
}

// ---------------------------------------------------------------- bolt

/// <summary>
/// A lighter bolt carrier. The gun cycles faster, but dump magazine after magazine through it
/// and it gets hot enough to short-stroke now and then. One magazine never does that.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunLightBoltComponent : Component
{
    /// <summary>Below 1 is a shorter wait between shots.</summary>
    [DataField] public float FireRateMultiplier = 0.72f;

    /// <summary>Heat added per shot.</summary>
    [DataField] public float HeatPerShot = 0.022f;

    /// <summary>Heat lost each second.</summary>
    [DataField] public float Cooling = 0.05f;

    /// <summary>Below this heat it never jams at all.</summary>
    [DataField] public float JamAboveHeat = 0.7f;

    /// <summary>Chance of a jam per shot at full heat.</summary>
    [DataField] public float JamChanceHot = 0.04f;

    /// <summary>What the heat drops to after a jam, so one jam is not followed by another.</summary>
    [DataField] public float HeatAfterJam = 0.4f;

    /// <summary>How long a jam locks the gun.</summary>
    [DataField] public float JamSeconds = 1f;

    [DataField] public SoundSpecifier? JamSound =
        new SoundPathSpecifier("/Audio/Weapons/Guns/Empty/empty.ogg");
}

/// <summary>
/// A matched bolt and heavier spring. Slower to cycle, but the shot goes where it is pointed.
/// The other side of the bolt slot, so it is a choice and not an upgrade.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunMatchBoltComponent : Component
{
    /// <summary>Above 1 is a longer wait between shots.</summary>
    [DataField] public float FireRateMultiplier = 1.3f;

    /// <summary>Below 1 is a tighter spread.</summary>
    [DataField] public float AccuracyMultiplier = 0.62f;
}

/// <summary>
/// A heavy open bolt for the AK's squad gun build. It lifts the slow heavy barrel to a proper
/// machine gun's rate, and does nothing at all on a thinner barrel.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunSquadBoltComponent : Component
{
    /// <summary>The platform part that has to be fitted for this to work.</summary>
    [DataField] public string NeedsPart = "AKHeavyBarrel";

    [DataField] public float FireRateMultiplier = 1.35f;

    /// <summary>Shots a second, whatever else is on the gun.</summary>
    [DataField] public float MinRate = 6f;
    [DataField] public float MaxRate = 7f;

    /// <summary>Above 1, a long burst wanders more.</summary>
    [DataField] public float ClimbMultiplier = 1.15f;
}

// ---------------------------------------------------------------- muzzle

/// <summary>
/// A muzzle brake. Recoil drops hard, but it throws the blast sideways and the shot
/// carries: the whole corridor hears you, which is a real price in a quiet round.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunMuzzleBrakeComponent : Component
{
    [DataField] public float RecoilMultiplier = 0.55f;

    /// <summary>Decibels added to the shot, so it is heard much further off.</summary>
    [DataField] public float ExtraVolume = 8f;
}

/// <summary>
/// A sealed Institute suppressor. Silent and no flash, but the baffles foul: past its round
/// count it chokes the gun instead of quieting it, until it is stripped at a gunsmith bench.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GunFoulingSuppressorComponent : Component
{
    [DataField] public int RoundsBeforeFouling = 60;

    [DataField, AutoNetworkedField] public int RoundsFired;

    /// <summary>Velocity once it is fouled.</summary>
    [DataField] public float FouledVelocityMultiplier = 0.68f;
}

// ---------------------------------------------------------------- optic

/// <summary>
/// Magnified glass. Shouldered it reaches a long way; fired from the hip the glass is
/// simply in the way, and the shot opens right up. It is a rifleman's sight, not a pistol's.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunScopeComponent : Component
{
    /// <summary>Below 1 is a tighter spread, shouldered.</summary>
    [DataField] public float WieldedAccuracyMultiplier = 0.45f;

    /// <summary>Above 1 is a worse spread from the hip.</summary>
    [DataField] public float HipAccuracyMultiplier = 2.2f;
}

/// <summary>A red dot. Nothing clever: it comes on target faster.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunRedDotComponent : Component
{
    [DataField] public float AccuracyMultiplier = 0.82f;

    /// <summary>Below 1 settles the gun back down faster between shots.</summary>
    [DataField] public float DecayMultiplier = 1.35f;
}

/// <summary>
/// Institute target recognition. It will not let the trigger break on Institute staff.
/// Locked to the Institute: in anyone else's hands the gun will not fire at all.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunIffSightComponent : Component
{
    /// <summary>If true, the gun is dead in the hands of anyone who is not Institute.</summary>
    [DataField] public bool LockedToInstitute = true;

    /// <summary>How far down the line of fire it looks for its own people, in tiles.</summary>
    [DataField] public float Range = 18f;

    /// <summary>How close to the line of fire counts as being in it, in tiles.</summary>
    [DataField] public float Clearance = 0.55f;
}

// ---------------------------------------------------------------- under the barrel

/// <summary>
/// A second gun hanging under the first, fired with its own action at a chosen spot.
/// Loaded by hand, one round at a time. It has its own Gun, so its rounds behave exactly
/// as they do out of a real launcher or shotgun.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunUnderbarrelComponent : Component
{
    public const string RoundsContainer = "underbarrel_rounds";

    /// <summary>What it will take. The round has to be an unfired cartridge as well.</summary>
    [DataField(required: true)] public EntityWhitelist Accepts = new();

    [DataField] public int Capacity = 1;

    /// <summary>Seconds between shots.</summary>
    [DataField] public float Cooldown = 1.5f;

    [DataField] public TimeSpan NextShot;

    [DataField] public SoundSpecifier? LoadSound =
        new SoundPathSpecifier("/Audio/Weapons/Guns/MagIn/batrifle_magin.ogg");
}

public sealed partial class FireUnderbarrelActionEvent : WorldTargetActionEvent { }

// ---------------------------------------------------------------- stock

/// <summary>
/// A stock on a hinge. Folded it is out of the way and the gun packs down; unfolded it
/// holds the gun still. You can toggle it any time, and it matters which way it is.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunFoldingStockComponent : Component
{
    /// <summary>Control while it is out.</summary>
    [DataField] public float UnfoldedControlMultiplier = 0.8f;

    /// <summary>Control while it is folded: none at all, and a little worse than bare.</summary>
    [DataField] public float FoldedControlMultiplier = 1.1f;

    [DataField] public SoundSpecifier? FoldSound =
        new SoundPathSpecifier("/Audio/Machines/button.ogg");
}

/// <summary>A stock that does not fold. Every number is a plain multiplier; 1 changes nothing.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunFixedStockComponent : Component
{
    /// <summary>Below 1 is a tighter gun.</summary>
    [DataField] public float Spread = 1f;

    /// <summary>Below 1 is less kick.</summary>
    [DataField] public float Recoil = 1f;

    /// <summary>Below 1, a long burst wanders less.</summary>
    [DataField] public float Climb = 1f;

    /// <summary>Above 1, the gun settles faster after a shot.</summary>
    [DataField] public float Settle = 1f;

    [DataField] public float FireRate = 1f;
}

/// <summary>
/// The stock a short AK build comes with. It is part of the build, so it is never left over
/// when another stock takes its place, and it comes back when that one is taken off.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GunBuiltInStockComponent : Component { }

/// <summary>Raised on the gun when its stock is folded or unfolded.</summary>
[ByRefEvent]
public readonly record struct GunStockFoldedEvent(bool Folded);
