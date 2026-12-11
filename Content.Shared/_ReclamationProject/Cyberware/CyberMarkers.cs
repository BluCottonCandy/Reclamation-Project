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

/// <summary>Iatric Monitor button: load the vial in your hand, or take one out with an empty hand.</summary>
public sealed partial class CyberIatricLoadEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>
/// On someone held as a human shield (Advanced Muscle Booster). They can't attack their holder,
/// and the holder's bullets pass over their shoulder.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CyberHostageComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Holder;
}

/// <summary>#Reclamation Project - fitting a bare augment into someone by hand finished.</summary>
[System.Serializable, Robust.Shared.Serialization.NetSerializable]
public sealed partial class CyberHandFitDoAfterEvent : Content.Shared.DoAfter.SimpleDoAfterEvent;
