// #Reclamation Project - augments: the Director's Implant Control page (shut Institute-made augments off and on),
// and cutting a backdoor out.
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>On the Director. Grants the Implant Control button.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CyberImplantControlComponent : Component
{
    [DataField]
    public EntProtoId Action = "RPActionImplantControl";

    [DataField]
    public EntityUid? ActionEntity;
}

public sealed partial class OpenImplantControlEvent : InstantActionEvent;

[Serializable, NetSerializable]
public enum CyberImplantControlUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CyberImplantControlEntry
{
    public NetEntity Augment;
    public NetEntity Body;
    public string Person = string.Empty;
    public string AugmentName = string.Empty;
    public bool ShutDown;
    public bool SignalLost;
    public bool Broken;
}

[Serializable, NetSerializable]
public sealed class CyberImplantControlState : BoundUserInterfaceState
{
    public List<CyberImplantControlEntry> Entries;
    public List<string> Log;

    public CyberImplantControlState(List<CyberImplantControlEntry> entries, List<string> log)
    {
        Entries = entries;
        Log = log;
    }
}

/// <summary>Shut one augment off (or turn it on).</summary>
[Serializable, NetSerializable]
public sealed class CyberImplantControlToggleMessage : BoundUserInterfaceMessage
{
    public NetEntity Augment;
    public bool ShutDown;

    public CyberImplantControlToggleMessage(NetEntity augment, bool shutDown)
    {
        Augment = augment;
        ShutDown = shutDown;
    }
}

/// <summary>Shut all of one person's Institute augments off (or on).</summary>
[Serializable, NetSerializable]
public sealed class CyberImplantControlAllMessage : BoundUserInterfaceMessage
{
    public NetEntity Body;
    public bool ShutDown;

    public CyberImplantControlAllMessage(NetEntity body, bool shutDown)
    {
        Body = body;
        ShutDown = shutDown;
    }
}

[Serializable, NetSerializable]
public sealed class CyberImplantControlRefreshMessage : BoundUserInterfaceMessage;

/// <summary>Someone finished cutting a backdoor out of a person's augment.</summary>
[Serializable, NetSerializable]
public sealed partial class CyberBackdoorCutDoAfterEvent : SimpleDoAfterEvent;

// ---------------------------------------------------------------- Loading Panel

/// <summary>On a body with at least one reloadable augment. Grants the Loading Panel button.</summary>
[RegisterComponent]
public sealed partial class CyberLoadingPanelComponent : Component
{
    [DataField]
    public EntProtoId Action = "RPActionAugLoadingPanel";

    [DataField]
    public EntityUid? ActionEntity;
}

public sealed partial class OpenCyberLoadingPanelEvent : InstantActionEvent;

[Serializable, NetSerializable]
public enum CyberLoadingPanelUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CyberLoadingSlot
{
    public string Id = string.Empty;
    public string Label = string.Empty;
    public string? Content;
}

[Serializable, NetSerializable]
public sealed class CyberLoadingEntry
{
    /// <summary>The thing that takes the ammo (the augment, or its pop-out gun).</summary>
    public NetEntity Target;
    public string Name = string.Empty;
    /// <summary>"3/4" style count, if it has one.</summary>
    public string? Ammo;
    /// <summary>#Reclamation Project - true for the arm rifle: the panel shows "Open" (its inventory) instead of "Load".</summary>
    public bool Opens;
    public List<CyberLoadingSlot> Slots = new();
}

[Serializable, NetSerializable]
public sealed class CyberLoadingPanelState : BoundUserInterfaceState
{
    public List<CyberLoadingEntry> Entries;
    public string? Held;

    public CyberLoadingPanelState(List<CyberLoadingEntry> entries, string? held)
    {
        Entries = entries;
        Held = held;
    }
}

/// <summary>Load the item in your hand into this target.</summary>
[Serializable, NetSerializable]
public sealed class CyberLoadingLoadMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public NetEntity Target = target;
}

/// <summary>Take what's in one slot out into your hand.</summary>
[Serializable, NetSerializable]
public sealed class CyberLoadingEjectMessage(NetEntity target, string slot) : BoundUserInterfaceMessage
{
    public NetEntity Target = target;
    public string Slot = slot;
}

/// <summary>#Reclamation Project - open this target's inventory (the arm rifle's 6 ammo slots).</summary>
[Serializable, NetSerializable]
public sealed class CyberLoadingOpenMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public NetEntity Target = target;
}
