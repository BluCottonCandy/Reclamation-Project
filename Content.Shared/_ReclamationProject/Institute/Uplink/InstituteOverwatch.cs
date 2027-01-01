// #Reclamation Project - Institute Overwatch: a K-menu button on every Institute member's uplink implant opens a
// window to watch the Institute's synths, Coursers and augmented people: a live camera view of one of them, and a log
// of what they hear (their words, the words around them, whispers, and radio in their ears), filterable by speaker.
// The log is kept while the window is closed; picking someone filters it. Nobody is ever told they're being watched.
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Uplink;

[Serializable, NetSerializable]
public enum InstituteOverwatchUiKey : byte
{
    Key,
}

/// <summary>One line of the log: the full text, and who spoke (for the speaker filter).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchLine(string text, NetEntity? speaker, string speakerName)
{
    public readonly string Text = text;
    public readonly NetEntity? Speaker = speaker;
    public readonly string SpeakerName = speakerName;
}

/// <summary>
/// Someone the viewer can watch. Augment = only tracked through an Advanced augment (its own section).
/// Pad = an Institute relay pad, watched like a camera (its own section).
/// KillSwitch = the viewer (the Director) can shut this person down and pull them to a pad.
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchTarget(NetEntity entity, string name, bool augment = false, bool pad = false, bool killSwitch = false, bool shutDown = false, bool camera = false, bool charge = false, bool? hidden = null)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
    public readonly bool Augment = augment;
    public readonly bool Pad = pad;
    public readonly bool KillSwitch = killSwitch;
    public readonly bool ShutDown = shutDown;

    /// <summary>An Institute camera: its own section, for spying on anything it is pointed at (user, 2026-12-27).</summary>
    public readonly bool Camera = camera;

    /// <summary>Whether this camera is invisible right now. Null for anything that cannot turn invisible.</summary>
    public readonly bool? Hidden = hidden;

    /// <summary>A fission charge that has been put down, so the Institute can watch what it is about to do.</summary>
    public readonly bool Charge = charge;

    /// <summary>0 = Institute, 1 = augment signals, 2 = relay pads, 3 = cameras, 4 = charges.</summary>
    public int Section => Charge ? 4 : Camera ? 3 : Pad ? 2 : Augment ? 1 : 0;
}

/// <summary>What somebody asks the Director and Heads for. Radio and Relay are for Institute Humans (user, 2026-12-23).</summary>
[Serializable, NetSerializable]
public enum InstituteAccessKind : byte
{
    Overwatch,
    Radio,
    Relay,
}

/// <summary>
/// #Reclamation Project - someone who asked to read the Overwatch log, or who was allowed to (user, 2026-12-19).
/// Mind = the person's mind, so the approval lasts the whole round. Reason = why they asked (empty once approved).
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchAccessEntry(NetEntity mind, string name, string reason = "", InstituteAccessKind kind = InstituteAccessKind.Overwatch)
{
    public readonly InstituteAccessKind Kind = kind;
    public readonly NetEntity Mind = mind;
    public readonly string Name = name;
    public readonly string Reason = reason;
}

/// <summary>
/// This viewer's log (oldest first), who they can watch, and who they're watching (null = everyone).
/// Only the Director, Division Heads, the Elite Courser and the SRB Handler read the log freely; anyone else asks the
/// Director and Heads, and one of them approves it first.
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchBoundUiState(
    List<InstituteOverwatchLine> lines,
    List<InstituteOverwatchTarget> targets,
    NetEntity? watching,
    bool canHear,
    bool requested,
    bool isHead,
    List<InstituteOverwatchAccessEntry> requests,
    List<InstituteOverwatchAccessEntry> approved,
    List<InstitutePadEntry> killSwitchPads) : BoundUserInterfaceState
{
    /// <summary>The Director only: pads the kill switch can send someone to (empty for everyone else).</summary>
    public readonly List<InstitutePadEntry> KillSwitchPads = killSwitchPads;
    public readonly List<InstituteOverwatchLine> Lines = lines;
    public readonly List<InstituteOverwatchTarget> Targets = targets;
    public readonly NetEntity? Watching = watching;
    /// <summary>The viewer may read the log (a head, or approved by one).</summary>
    public readonly bool CanHear = canHear;
    /// <summary>The viewer has asked and is waiting for an answer.</summary>
    public readonly bool Requested = requested;
    /// <summary>The viewer is the Director or a Division Head: they see and answer requests.</summary>
    public readonly bool IsHead = isHead;
    public readonly List<InstituteOverwatchAccessEntry> Requests = requests;
    public readonly List<InstituteOverwatchAccessEntry> Approved = approved;
}

/// <summary>Ask the Director and Division Heads for access to the Overwatch log, saying why (required).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchRequestAccessMessage(string reason) : BoundUserInterfaceMessage
{
    public readonly string Reason = reason;
}

/// <summary>A head approves or denies a request, or takes an approval back (approve = false).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchDecideAccessMessage(NetEntity mind, bool approve, InstituteAccessKind kind = InstituteAccessKind.Overwatch) : BoundUserInterfaceMessage
{
    public readonly InstituteAccessKind Kind = kind;
    public readonly NetEntity Mind = mind;
    public readonly bool Approve = approve;
}

/// <summary>
/// #Reclamation Project - the Director's kill switch (user, 2026-12-21): shut down a Gen 3 Synth, Courser or Augmented
/// Human and relay them onto a pad.
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchKillSwitchMessage(NetEntity target, NetEntity pad) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
    public readonly NetEntity Pad = pad;
}

/// <summary>The Director turns somebody back on after a shutdown.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchTurnOnMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

/// <summary>Turns one of the Institute's own cameras invisible, or visible again (user, 2026-12-29).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchHideCameraMessage(NetEntity camera, bool hidden) : BoundUserInterfaceMessage
{
    public readonly NetEntity Camera = camera;
    public readonly bool Hidden = hidden;
}

/// <summary>Watch one person (camera + only what they hear), or null for everyone.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchWatchMessage(NetEntity? target) : BoundUserInterfaceMessage
{
    public readonly NetEntity? Target = target;
}

public sealed partial class OpenInstituteOverwatchEvent : InstantActionEvent;
