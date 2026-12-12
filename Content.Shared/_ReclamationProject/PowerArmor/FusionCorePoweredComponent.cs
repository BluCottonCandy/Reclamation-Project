using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.PowerArmor;

/// <summary>
/// Power armour power systems that run on a fusion core. While the core has charge the suit
/// moves at 70-80% speed by Strength; with an empty or missing core it's cancelled and the wearer slows to a crawl.
/// The wearer can switch the suit on and off and exchange the core while wearing it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class FusionCorePoweredComponent : Component
{
    public const float UnpoweredFrameSpeed = 0.1f;
    // The original drive multipliers are expressed relative to the standard T-45 shell.
    public const float StandardShellSpeed = 0.2f;

    [DataField]
    public string SlotId = "fusion_core";

    /// <summary>
    /// Charge drained per second while worn. 5000 / 1200 = a full core lasts 20 minutes.
    /// </summary>
    [DataField]
    public float DrainPerSecond = 5000f / 1200f;

    /// <summary>
    /// #Reclamation Project - drain is multiplied by this while the wearer is in combat mode (2 = a core lasts 10 minutes of fighting).
    /// </summary>
    [DataField]
    public float CombatDrainMultiplier = 2f;

    /// <summary>
    /// Powered speed: replaces the power systems' boost. Standard power armour is x0.2 on its own,
    /// so 3.5 here = 70% of normal speed (Strength 1-7).
    /// </summary>
    [DataField]
    public float PoweredSpeedMultiplier = 3.5f;

    /// <summary>Powered speed at <see cref="StrongMinimumStrength"/>+ Strength. 3.75 = 75% (Strength 8-9).</summary>
    [DataField]
    public float StrongPoweredSpeedMultiplier = 3.75f;

    /// <summary>Powered speed at <see cref="MightyMinimumStrength"/>+ Strength. 4 = 80% (Strength 10).</summary>
    [DataField]
    public float MightyPoweredSpeedMultiplier = 4f;

    /// <summary>
    /// Legacy power pack speed when worn separately from a modular frame.
    /// </summary>
    [DataField]
    public float UnpoweredSpeedMultiplier = 0.2f;

    /// <summary>Legacy standalone power pack speed at high Strength.</summary>
    [DataField]
    public float StrongUnpoweredSpeedMultiplier = 0.25f;

    [DataField]
    public int StrongMinimumStrength = 8;

    [DataField]
    public int MightyMinimumStrength = 10;

    /// <summary>
    /// Time to install or remove a core while the suit is worn.
    /// </summary>
    [DataField]
    public TimeSpan WearerCoreDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The wearer's power switch. Off = no drain, but the suit crawls as if the core were dead.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool SwitchedOn = true;

    /// <summary>
    /// Switched on AND the core has charge.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Powered = true;

    [DataField]
    public EntProtoId PowerAction = "ActionFusionCorePower";

    [DataField, AutoNetworkedField]
    public EntityUid? PowerActionEntity;

    [ViewVariables]
    public TimeSpan NextDrain;

    public EntityUid? HudWearer;
}

public sealed partial class FusionCorePowerToggleEvent : InstantActionEvent;

/// <summary>
/// Change the core only if the worn suit still contains the core present when work began.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class FusionCoreChangeDoAfterEvent : DoAfterEvent
{
    [DataField]
    public NetEntity? PreviousCore;

    public override DoAfterEvent Clone() => new FusionCoreChangeDoAfterEvent { PreviousCore = PreviousCore };
}
