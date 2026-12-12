// #Reclamation Project - augments: small markers and events.
using Robust.Shared.GameStates;
namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Only one of this augment per person (Neural Expansion).</summary>
[RegisterComponent]
public sealed partial class CyberUniqueComponent : Component;

/// <summary>Put on an augment by the Augment chamber just before it installs it: no infection risk.</summary>
[RegisterComponent]
public sealed partial class CyberCleanInstallComponent : Component;

/// <summary>Raised on an augment when its effects switch on or off.</summary>
[ByRefEvent]
public readonly record struct CyberAugmentToggledEvent(EntityUid Body, bool Active);

/// <summary>An infected implant site. Poisons slowly until antibiotics are in the blood or it runs its course.</summary>
[RegisterComponent]
public sealed partial class CyberInfectionComponent : Component
{
    [DataField]
    public TimeSpan EndTime;

    [DataField]
    public TimeSpan NextTick;
}

/// <summary>The Augment chamber finished its install.</summary>
[System.Serializable, Robust.Shared.Serialization.NetSerializable]
public sealed partial class CyberChamberDoAfterEvent : Content.Shared.DoAfter.DoAfterEvent
{
    /// <summary>The one item picked in the chamber window, or null for "Install everything inside".</summary>
    [Robust.Shared.Serialization.Manager.Attributes.DataField]
    public Robust.Shared.GameObjects.NetEntity? Picked;

    /// <summary>#Reclamation Project - set when this run takes an augment OUT of the patient instead.</summary>
    [Robust.Shared.Serialization.Manager.Attributes.DataField]
    public Robust.Shared.GameObjects.NetEntity? Remove;

    public override Content.Shared.DoAfter.DoAfterEvent Clone() => this;
}

/// <summary>#Reclamation Project - Dermal Shields button: switch the shield on or off.</summary>
public sealed partial class CyberDermalToggleEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>Iatric Monitor button: load the vial in your hand, or take one out with an empty hand.</summary>
public sealed partial class CyberIatricLoadEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>
/// On someone held hostage (10 Strength or the Advanced Muscle Booster, from a hard grab). They can't attack
/// their holder, the holder's bullets pass over their shoulder, and they take hits from the front.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CyberHostageComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Holder;

    /// <summary>#Reclamation Project - the limb they're held by (the holder's target when the hold started).</summary>
    [DataField, AutoNetworkedField]
    public Content.Shared._Shitmed.Targeting.TargetBodyPart Part = Content.Shared._Shitmed.Targeting.TargetBodyPart.Torso;

    /// <summary>#Reclamation Project - the held arm or leg was already broken during this hold.</summary>
    [DataField, AutoNetworkedField]
    public bool LimbBroken;

    /// <summary>#Reclamation Project - they collided before being held (switched off while held in front of the holder).</summary>
    [DataField]
    public bool RestoreCollide;
}

/// <summary>#Reclamation Project - the hostage hotbar buttons someone has right now.</summary>
[RegisterComponent]
public sealed partial class HostageButtonsComponent : Component
{
    [DataField] public EntityUid? TakeAction;
    [DataField] public EntityUid? BreakAction;
    [DataField] public EntityUid? ReleaseAction;
}

/// <summary>#Reclamation Project - hotbar: take the person you're pulling hostage.</summary>
public sealed partial class HostageTakeActionEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>#Reclamation Project - hotbar: break the arm or leg your hostage is held by.</summary>
public sealed partial class HostageBreakActionEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>#Reclamation Project - hotbar: let your hostage go.</summary>
public sealed partial class HostageReleaseActionEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>#Reclamation Project - on the person holding a hostage.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class HostageHolderComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Hostage;

    /// <summary>The grip item pinning the hostage's hand (arm holds), deleted when the hold ends.</summary>
    [DataField]
    public EntityUid? PinnedHandItem;
}

/// <summary>#Reclamation Project - a hostage finished struggling free.</summary>
[System.Serializable, Robust.Shared.Serialization.NetSerializable]
public sealed partial class HostageEscapeDoAfterEvent : Content.Shared.DoAfter.SimpleDoAfterEvent;

/// <summary>#Reclamation Project - the holder finished breaking the held arm or leg.</summary>
[System.Serializable, Robust.Shared.Serialization.NetSerializable]
public sealed partial class HostageBreakLimbDoAfterEvent : Content.Shared.DoAfter.SimpleDoAfterEvent;

