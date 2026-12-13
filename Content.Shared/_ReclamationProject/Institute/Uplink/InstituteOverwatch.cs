// #Reclamation Project - Institute Overwatch: a K-menu button on every Institute member's uplink implant opens a
// window to watch the Institute's synths, Coursers and augmented people: a live camera view of one of them, and a log
// of what they hear (their words, the words around them, whispers, and radio in their ears), filterable by speaker.
// It only records while the window is open, and nobody is ever told they're being watched.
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

/// <summary>Someone the viewer can watch.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchTarget(NetEntity entity, string name)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
}

/// <summary>This viewer's log (oldest first), who they can watch, and who they're watching (null = everyone).</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchBoundUiState(
    List<InstituteOverwatchLine> lines,
    List<InstituteOverwatchTarget> targets,
    NetEntity? watching) : BoundUserInterfaceState
{
    public readonly List<InstituteOverwatchLine> Lines = lines;
    public readonly List<InstituteOverwatchTarget> Targets = targets;
    public readonly NetEntity? Watching = watching;
}

/// <summary>Watch one person (camera + only what they hear), or null for everyone.</summary>
[Serializable, NetSerializable]
public sealed class InstituteOverwatchWatchMessage(NetEntity? target) : BoundUserInterfaceMessage
{
    public readonly NetEntity? Target = target;
}

public sealed partial class OpenInstituteOverwatchEvent : InstantActionEvent;
