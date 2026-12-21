// #Reclamation Project - the Director's kill switch, always on their action bar (user, 2026-12-21).
// Lists every Gen 3 Synth, Courser and Augmented Human that's alive (never another Director), anywhere. Pick one and a
// relay pad: they fall asleep and are relayed alone onto the pad. No Overwatch, implant or tracking needed.
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>On the Director race: gives the Kill switch button.</summary>
[RegisterComponent]
public sealed partial class DirectorKillSwitchComponent : Component
{
    [DataField]
    public string ActionProto = "ActionDirectorKillSwitch";

    [DataField] public EntityUid? Action;
}

[Serializable, NetSerializable]
public enum DirectorKillSwitchUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class DirectorKillSwitchTarget(NetEntity target, string name, string race)
{
    public readonly NetEntity Target = target;
    public readonly string Name = name;
    public readonly string Race = race;
}

[Serializable, NetSerializable]
public sealed class DirectorKillSwitchBoundUiState(List<DirectorKillSwitchTarget> targets, List<InstitutePadEntry> pads) : BoundUserInterfaceState
{
    public readonly List<DirectorKillSwitchTarget> Targets = targets;
    public readonly List<InstitutePadEntry> Pads = pads;
}

/// <summary>Shut this one down and relay them to this pad.</summary>
[Serializable, NetSerializable]
public sealed class DirectorKillSwitchMessage(NetEntity target, NetEntity pad) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
    public readonly NetEntity Pad = pad;
}

/// <summary>Update the lists.</summary>
[Serializable, NetSerializable]
public sealed class DirectorKillSwitchRefreshMessage : BoundUserInterfaceMessage;

public sealed partial class OpenDirectorKillSwitchEvent : InstantActionEvent;
