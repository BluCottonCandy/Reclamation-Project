// #Reclamation Project - the Director's private radio channel (user, 2026-12-24). Only the Director and the people they
// invite hear it or can talk on it: ":d" in chat, or the box in its window. Nothing is said out loud, so nobody standing
// next to them hears it, and neither does Overwatch. Every Director has their own channel.
using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>On the Director race, and on everybody who is invited to or is on a Director's private channel.</summary>
[RegisterComponent]
public sealed partial class DirectorChannelComponent : Component
{
    /// <summary>A Director: has a channel of their own.</summary>
    [DataField] public bool Leads;

    [DataField] public string ActionProto = "ActionDirectorChannel";
    [DataField] public EntityUid? Action;

    /// <summary>The Director whose channel they are on. Null = only invited so far.</summary>
    [ViewVariables] public EntityUid? Channel;

    [ViewVariables] public EntityUid? InvitedBy;
    [ViewVariables] public TimeSpan InviteEnds;

    // What this added to the body, so leaving takes back only that.
    [ViewVariables] public bool AddedReceiver;
    [ViewVariables] public bool AddedActive;
}

[Serializable, NetSerializable]
public enum DirectorChannelUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class DirectorChannelPerson(NetEntity entity, string name)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelBoundUiState(string? invitedBy, bool on, bool own, string leader,
    List<DirectorChannelPerson> members, List<DirectorChannelPerson> others) : BoundUserInterfaceState
{
    /// <summary>Who asks them to join, if anybody.</summary>
    public readonly string? InvitedBy = invitedBy;
    /// <summary>On a channel right now.</summary>
    public readonly bool On = on;
    /// <summary>It's their own channel: they invite and remove people.</summary>
    public readonly bool Own = own;
    public readonly string Leader = leader;
    /// <summary>Everybody else on the channel, without its Director.</summary>
    public readonly List<DirectorChannelPerson> Members = members;
    /// <summary>People who can be invited.</summary>
    public readonly List<DirectorChannelPerson> Others = others;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelRefreshMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DirectorChannelSendMessage(string text) : BoundUserInterfaceMessage
{
    public readonly string Text = text;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelInviteMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelRemoveMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelAnswerMessage(bool join) : BoundUserInterfaceMessage
{
    public readonly bool Join = join;
}

[Serializable, NetSerializable]
public sealed class DirectorChannelLeaveMessage : BoundUserInterfaceMessage;

public sealed partial class OpenDirectorChannelEvent : InstantActionEvent;
