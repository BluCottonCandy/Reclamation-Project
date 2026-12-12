// #Reclamation Project - Institute comms built into the uplink implant: a K-menu button opens a small window to
// send on the Institute channel and switch listening on or off.
using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Uplink;

[Serializable, NetSerializable]
public enum InstituteCommsUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class InstituteCommsBoundUiState(bool listening) : BoundUserInterfaceState
{
    public readonly bool Listening = listening;
}

/// <summary>Send this text on the Institute channel.</summary>
[Serializable, NetSerializable]
public sealed class InstituteCommsSendMessage(string text) : BoundUserInterfaceMessage
{
    public readonly string Text = text;
}

/// <summary>Switch hearing the Institute channel on or off.</summary>
[Serializable, NetSerializable]
public sealed class InstituteCommsListenMessage(bool listening) : BoundUserInterfaceMessage
{
    public readonly bool Listening = listening;
}

/// <summary>K-menu button: open the Institute comms window.</summary>
public sealed partial class OpenInstituteCommsEvent : InstantActionEvent;
