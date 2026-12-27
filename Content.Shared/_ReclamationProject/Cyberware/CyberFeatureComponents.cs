// #Reclamation Project - augments: the special effects some augments have.
using System.Numerics;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Action buttons the body gets while this augment works.</summary>
[RegisterComponent]
public sealed partial class CyberActionsComponent : Component
{
    [DataField]
    public List<EntProtoId> Actions = new();

    [DataField]
    public List<EntityUid> Granted = new();
}

/// <summary>
/// A pop-out arm item (blade, shield, chainsaw, tool arm, laser, rifle, injector hand). The item is kept inside the
/// augment while put away, so its ammo and charge stay. Several entries = a tool arm that switches sets.
/// </summary>
[RegisterComponent]
public sealed partial class CyberPopOutComponent : Component
{
    public const string ContainerId = "cyber_popout";

    [DataField(required: true)]
    public List<EntProtoId> Items = new();

    [DataField]
    public int Index;

    /// <summary>The item now out in a hand.</summary>
    [DataField]
    public EntityUid? Deployed;

    /// <summary>Items made so far, by index.</summary>
    [DataField]
    public Dictionary<int, EntityUid> Made = new();
}

public sealed partial class CyberPopOutToggleEvent : InstantActionEvent;

public sealed partial class CyberPopOutSwitchEvent : InstantActionEvent;

/// <summary>A deployed scavenging arm can search wasteland junk piles.</summary>
[RegisterComponent]
public sealed partial class CyberScavengingToolComponent : Component
{
    /// <summary>How many times faster than bare hands it searches.</summary>
    [DataField]
    public float SpeedModifier = 1f;
}

/// <summary>Marks a pop-out item and which augment it belongs to.</summary>
[RegisterComponent]
public sealed partial class CyberPopOutItemComponent : Component
{
    [DataField]
    public EntityUid? Augment;
}

/// <summary>Speed Legs: the wearer can switch the extra speed off. Being slowed less by damage stays on.</summary>
[RegisterComponent]
public sealed partial class CyberSpeedLegsComponent : Component
{
    [DataField]
    public bool Enabled = true;
}

/// <summary>
/// Scan Blocker: while it's on, nobody else can see this body's augments on a scan. The wearer, aghosted admins and
/// the augment chamber (or table) the wearer lies in still can.
/// </summary>
[RegisterComponent]
public sealed partial class CyberScanBlockerComponent : Component
{
    [DataField]
    public bool Enabled = true;
}

/// <summary>
/// Dermal Shields: blocks hits from the front a few times. Each hit comes back by itself, one after the other.
/// A shotgun blast (every pellet from one shot) counts as one hit.
/// </summary>
[RegisterComponent]
public sealed partial class CyberDermalShieldComponent : Component
{
    [DataField]
    public int MaxCharges = 6;

    [DataField]
    public int Charges = 6;

    /// <summary>How long one hit takes to come back.</summary>
    [DataField]
    public TimeSpan Recharge = TimeSpan.FromSeconds(30);

    [DataField]
    public TimeSpan NextRecharge;

    /// <summary>
    /// Hits from the same shooter this close together are one hit: every pellet of a shotgun blast lands within a
    /// tick or two, while even fast automatic fire is several ticks apart.
    /// </summary>
    [DataField]
    public TimeSpan SameShotWindow = TimeSpan.FromSeconds(0.07);

    [ViewVariables] public EntityUid? LastBlockOrigin;
    [ViewVariables] public TimeSpan LastBlockTime;

    /// <summary>Half-width of the front arc in degrees.</summary>
    [DataField]
    public float FrontArc = 60f;

    /// <summary>#Reclamation Project - switched on with its hotbar button (on by default).</summary>
    [DataField]
    public bool Enabled = true;
}

/// <summary>Piston Fists: punches throw people back; the Advanced version knocks them down.</summary>
[RegisterComponent]
public sealed partial class CyberPistonFistComponent : Component
{
    [DataField]
    public float ThrowDistance = 1.5f;

    [DataField]
    public float ThrowSpeed = 6f;

    [DataField]
    public TimeSpan Knockdown = TimeSpan.Zero;

    /// <summary>
    /// How long the pistons need between knockdowns, so nobody can punch someone onto the floor over and over
    /// (user, 2026-12-27). The knockback itself still lands every punch.
    /// </summary>
    [DataField]
    public TimeSpan KnockdownCooldown = TimeSpan.FromSeconds(8);

    [DataField]
    public TimeSpan NextKnockdown;
}

/// <summary>
/// Advanced Cyber Heart: when you die, a Restart Heart button appears on your hotbar (like the Undying Will spell).
/// Nothing happens by itself; pressing it is the choice to come back. Once every so often.
/// </summary>
[RegisterComponent]
public sealed partial class CyberRestartHeartComponent : Component
{
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromMinutes(10);

    [DataField]
    public TimeSpan NextRestart;

    /// <summary>How much damage is left after the restart, as a share of the crit point (Undying Will uses the same).</summary>
    [DataField]
    public float WoundsLeft = 0.75f;

    /// <summary>Extra healing on top of that, spread over the whole body and again over the hurt limbs.</summary>
    [DataField]
    public float BurstHeal = 15f;
}

/// <summary>On a dead body with an Advanced Cyber Heart: holds the Restart Heart button.</summary>
[RegisterComponent]
public sealed partial class CyberHeartRestartChoiceComponent : Component
{
    [ViewVariables]
    public EntityUid? Action;
}

/// <summary>The Restart Heart hotbar button: the dead player's choice to come back.</summary>
public sealed partial class CyberHeartRestartEvent : InstantActionEvent;

/// <summary>Advanced Cyber Kidneys: slowly removes radiation damage.</summary>
[RegisterComponent]
public sealed partial class CyberRadScrubberComponent : Component
{
    [DataField]
    public DamageSpecifier Heal = new();

    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(5);

    [DataField]
    public TimeSpan NextTick;
}

/// <summary>Cyber Stomach: you get hungry slower, and raw or irradiated food is safe.</summary>
[RegisterComponent]
public sealed partial class CyberStomachComponent : Component
{
    [DataField]
    public float HungerMultiplier = 0.75f;

    /// <summary>Taken out of the stomach before it's absorbed.</summary>
    [DataField]
    public List<string> Filter = new() { "Toxin", "Radium", "Uranium", "UncookedAnimalProteins" };

    /// <summary>Filtered reagents that still feed you: they turn into this.</summary>
    [DataField]
    public Dictionary<string, string> Convert = new() { ["UncookedAnimalProteins"] = "Nutriment" };

    [DataField]
    public TimeSpan NextFilter;
}

/// <summary>Brain Link: needed by Kinetic Overclock. An EMP knocks it out for a while.</summary>
[RegisterComponent]
public sealed partial class CyberBrainLinkComponent : Component
{
    [DataField]
    public TimeSpan EmpOff = TimeSpan.FromSeconds(30);
}

/// <summary>Cyber Lungs: extra air you can hold (seconds of breath added).</summary>
[RegisterComponent]
public sealed partial class CyberAirReserveComponent : Component
{
    [DataField]
    public float ExtraSeconds = 5f;

    /// <summary>How much this augment actually added (so taking it out removes exactly that).</summary>
    [DataField]
    public float Added;
}

/// <summary>Advanced Reflex Booster: while boosted, a chance to dodge each hit.</summary>
[RegisterComponent]
public sealed partial class CyberDodgeComponent : Component
{
    [DataField]
    public float Chance = 0.3f;
}

/// <summary>Advanced Targeting HUD: your shots sometimes find a weak spot for extra damage.</summary>
[RegisterComponent]
public sealed partial class CyberWeakSpotComponent : Component
{
    [DataField]
    public float Chance = 0.2f;

    [DataField]
    public float Multiplier = 1.5f;
}

/// <summary>Kinetic Overclock: a short speed burst with faster attacks, then tired. Needs a working Brain Link.</summary>
[RegisterComponent]
public sealed partial class CyberOverclockComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(5);

    [DataField]
    public TimeSpan Tired = TimeSpan.FromSeconds(6);

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    [DataField]
    public float Speed = 1.5f;

    [DataField]
    public float AttackRate = 1.5f;

    [DataField]
    public float TiredSpeed = 0.7f;

    [DataField]
    public TimeSpan NextUse;
}

public sealed partial class CyberOverclockEvent : InstantActionEvent;

/// <summary>On the body while Kinetic Overclock is running or wearing off.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CyberOverclockedComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan BoostEnd;

    [DataField, AutoNetworkedField]
    public TimeSpan TiredEnd;

    [DataField, AutoNetworkedField]
    public float Speed = 1.5f;

    [DataField, AutoNetworkedField]
    public float AttackRate = 1.5f;

    [DataField, AutoNetworkedField]
    public float TiredSpeed = 0.7f;
}

/// <summary>Iatric Monitor: injects one of its med vials when you're badly hurt.</summary>
[RegisterComponent]
public sealed partial class CyberIatricComponent : Component
{
    /// <summary>Fires when total damage reaches this share of the crit threshold.</summary>
    [DataField]
    public float Threshold = 0.6f;

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    [DataField]
    public TimeSpan NextInject;

    // #Reclamation Project - vials and injectors sit in the monitor's own inventory (Storage), not two fixed slots.
}

/// <summary>Body Expander injector: one dose of extra capacity and 2nd slots. Saved with the character.</summary>
[RegisterComponent]
public sealed partial class CyberBodyExpanderComponent : Component
{
    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(4);
}

[Serializable, NetSerializable]
public sealed partial class CyberBodyExpanderDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Advanced Cyber Eyes: lets you zoom out further.</summary>
[RegisterComponent]
public sealed partial class CyberZoomComponent : Component
{
    [DataField]
    public Vector2 MaxZoom = new(1.5f, 1.5f);

    [DataField]
    public Vector2? OldMaxZoom;
}

/// <summary>Muscle Booster: take someone hostage and hold them as a human shield.</summary>
[RegisterComponent]
public sealed partial class CyberHumanShieldComponent : Component
{
    /// <summary>The Advanced booster: a hostage with it breaks straight out of a holder without it.</summary>
    [DataField]
    public bool Advanced;

    /// <summary>Half-width of the front arc in degrees.</summary>
    [DataField]
    public float FrontArc = 70f;
}

/// <summary>Pop-out arm laser: the power dial.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CyberLaserComponent : Component
{
    [DataField, AutoNetworkedField]
    public CyberLaserPower Power = CyberLaserPower.Normal;

    /// <summary>Radiation per shot with a fusion core loaded.</summary>
    [DataField]
    public DamageSpecifier FusionCoreRads = new();

    /// <summary>Burn to your own arm per Overcharge shot.</summary>
    [DataField]
    public DamageSpecifier OverchargeBurn = new();

    /// <summary>With no cell loaded, seconds to build up one weak shot.</summary>
    [DataField]
    public float SelfRechargeSeconds = 6f;

    /// <summary>Weak shots stored by the built-in charge (used only when no cell is loaded).</summary>
    [DataField, AutoNetworkedField]
    public float SelfCharge = 3f;

    [DataField]
    public float SelfChargeMax = 3f;

    /// <summary>The weak beam fired from the built-in charge.</summary>
    [DataField]
    public ProtoId<Content.Shared.Weapons.Ranged.HitscanPrototype> WeakShot = "RPAugLaserWeak";
}

[Serializable, NetSerializable]
public enum CyberLaserPower : byte
{
    Low,
    Normal,
    High,
    Overcharge,
}

/// <summary>Injector hand: click someone next to you to inject the next filled dart's chems straight in.</summary>
[RegisterComponent]
public sealed partial class CyberInjectorHandComponent : Component
{
    [DataField]
    public string DartSolution = "dart";

    [DataField]
    public Robust.Shared.Audio.SoundSpecifier InjectSound = new Robust.Shared.Audio.SoundPathSpecifier("/Audio/Items/hypospray.ogg");
}

/// <summary>Combat Stim: a tank you fill with your own chems. Using the stim injects the whole tank.</summary>
[RegisterComponent]
public sealed partial class CyberStimTankComponent : Component
{
    [DataField]
    public string Solution = "stim_tank";
}

/// <summary>Cyber Liver: burns off alcohol faster.</summary>
[RegisterComponent]
public sealed partial class CyberAlcoholFilterComponent : Component
{
    [DataField]
    public List<string> Reagents = new() { "Ethanol" };

    /// <summary>Extra units removed from the blood every second.</summary>
    [DataField]
    public float PerSecond = 0.5f;

    [DataField]
    public TimeSpan NextTick;
}

/// <summary>#Reclamation Project - what you read when this pop-out item comes out of / goes back into your arm.</summary>
[RegisterComponent]
public sealed partial class CyberPopOutTextComponent : Component
{
    [DataField(required: true)]
    public LocId Deploy;

    [DataField(required: true)]
    public LocId Retract;
}
