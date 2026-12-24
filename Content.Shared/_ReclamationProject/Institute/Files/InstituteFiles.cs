// #Reclamation Project - Institute files: folders and documents every Institute computer and tablet shares, plus a
// saved log of every change that only the Director and Division Heads can read (user, 2026-12-23).
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Files;

/// <summary>This computer or tablet opens the Institute's files, whoever's ID is in it. Outsiders can't use it.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class InstituteFilesComponent : Component;

[Serializable, NetSerializable]
public enum InstituteFileAction : byte
{
    FolderMade,
    DocumentMade,
    Edited,
    Renamed,
    Moved,
    Undone,
    Deleted,
    Restored,
    Erased,
    Printed,
}

/// <summary>One line of the log. The text itself is only sent when someone opens the line.</summary>
[Serializable, NetSerializable]
public sealed class InstituteFileLogEntry(long id, DateTime time, int round, string who, InstituteFileAction action, string path, bool hasText)
{
    public readonly long Id = id;
    public readonly DateTime Time = time;
    public readonly int Round = round;
    public readonly string Who = who;
    public readonly InstituteFileAction Action = action;
    public readonly string Path = path;
    public readonly bool HasText = hasText;
}

[Serializable, NetSerializable]
public sealed class InstituteFilesLogRequestMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class InstituteFilesLogTextRequestMessage(long id) : BoundUserInterfaceMessage
{
    public readonly long Id = id;
}

/// <summary>Server to one viewer: the newest lines, newest first.</summary>
[Serializable, NetSerializable]
public sealed class InstituteFilesLogMessage(List<InstituteFileLogEntry> entries) : BoundUserInterfaceMessage
{
    public readonly List<InstituteFileLogEntry> Entries = entries;
}

[Serializable, NetSerializable]
public sealed class InstituteFilesLogTextMessage(long id, string text) : BoundUserInterfaceMessage
{
    public readonly long Id = id;
    public readonly string Text = text;
}

/// <summary>The "Institute files" button on an Institute tablet's home screen.</summary>
[Serializable, NetSerializable]
public sealed class PdaShowInstituteFilesMessage : BoundUserInterfaceMessage;
