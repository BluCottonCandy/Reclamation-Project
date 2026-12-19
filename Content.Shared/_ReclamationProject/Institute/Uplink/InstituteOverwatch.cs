// #Reclamation Project - Institute Overwatch: a K-menu button on every Institute member's uplink implant opens a
// window to watch the Institute's synths, Coursers and augmented people: a live camera view of one of them, and a log
// of what they hear (their words, the words around them, whispers, and radio in their ears), filterable by speaker.
// The log is kept while the window is closed; picking someone filters it. Nobody is ever told they're being watched.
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
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchTarget(NetEntity entity, string name, bool augment = false, bool pad = false)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
    public readonly bool Augment = augment;
    public readonly bool Pad = pad;

    /// <summary>0 = Institute, 1 = augment signals, 2 = relay pads.</summary>
    public int Section => Pad ? 2 : Augment ? 1 : 0;
}

/// <summary>
/// #Reclamation Project - someone who asked to read the Overwatch log, or who was allowed to (user, 2026-12-19).
/// Mind = the person's mind, so the approval lasts the whole round.
/// </summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchAccessEntry(NetEntity mind, string name)
{
    public readonly NetEntity Mind = mind;
    public readonly string Name = name;
}

/// <summary>
/// This viewer's log (oldest first), who they can watch, and who they're watching (null = everyone).
/// Only the Director, the Secretary, the Adjudicator and Division Heads read the log freely; anyone else needs one of them to approve it first.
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
    List<InstituteOverwatchAccessEntry> approved) : BoundUserInterfaceState
{
    public readonly List<InstituteOverwatchLine> Lines = lines;
    public readonly List<InstituteOverwatchTarget> Targets = targets;
    public readonly NetEntity? Watching = watching;
    /// <summary>The viewer may read the log (a head, or approved by one).</summary>
    public readonly bool CanHear = canHear;
    /// <summary>The viewer has asked and is waiting for an answer.</summary>
    public readonly bool Requested = requested;
    /// <summary>The viewer is the Director, the Secretary or a Division Head: they see and answer requests.</summary>
    public readonly bool IsHead = isHead;
    public readonly List<InstituteOverwatchAccessEntry> Requests = requests;
    public readonly List<InstituteOverwatchAccessEntry> Approved = approved;
}

/// <summary>Ask the Director, the Secretary and Division Heads for access to the Overwatch log.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchRequestAccessMessage : BoundUserInterfaceMessage;

/// <summary>A head approves or denies a request, or takes an approval back (approve = false).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchDecideAccessMessage(NetEntity mind, bool approve) : BoundUserInterfaceMessage
{
    public readonly NetEntity Mind = mind;
    public readonly bool Approve = approve;
}

/// <summary>Watch one person (camera + only what they hear), or null for everyone.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchWatchMessage(NetEntity? target) : BoundUserInterfaceMessage
{
    public readonly NetEntity? Target = target;
}

public sealed partial class OpenInstituteOverwatchEvent : InstantActionEvent;
