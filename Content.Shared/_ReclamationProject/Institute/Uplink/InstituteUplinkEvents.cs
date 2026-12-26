using Content.Shared.Actions;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Uplink;

// #Reclamation Project - Institute uplink implant: messages between the server and the client windows.

/// <summary>Action event of the uplink implant's button.</summary>
public sealed partial class OpenInstituteUplinkEvent : InstantActionEvent;

/// <summary>
/// Raised on the buyer by the free "Institute network" store listing.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class OpenInstituteNetworkEvent : EntityEventArgs;

/// <summary>Server -> client: ask the player for their uplink PIN. Implant may also be an Institute tablet.</summary>
[Serializable, NetSerializable]
public sealed class InstitutePinRequestEvent : EntityEventArgs
{
    public NetEntity Implant;
    public bool Tablet;
    public string? Error;
}

/// <summary>Client -> server: the PIN the player typed.</summary>
[Serializable, NetSerializable]
public sealed class InstitutePinSubmitEvent : EntityEventArgs
{
    public NetEntity Implant;
    public string Pin = string.Empty;
}

/// <summary>Client -> server: send the network window state again.</summary>
[Serializable, NetSerializable]
public sealed class InstituteNetworkRequestEvent : EntityEventArgs;

[Serializable, NetSerializable]
public enum InstituteObjectiveKind : byte
{
    Steal,
    Kill,
    Protect,
    Survive,
    Custom,
}

[Serializable, NetSerializable]
public sealed class InstituteObjectiveEntry
{
    public NetEntity Objective;
    public string Title = string.Empty;
    public int Reward;
    public bool Done;
    public bool Paid;
}

[Serializable, NetSerializable]
public sealed class InstituteMemberEntry
{
    public NetEntity Mind;
    public string Name = string.Empty;
    public string Job = string.Empty;
    /// <summary>True when the viewer may reset this member's PIN and edit their objectives.</summary>
    public bool CanManage;
    /// <summary>The member's uplink and tablet PIN. Only sent to command who can manage them.</summary>
    public string? Pin;
    public List<InstituteObjectiveEntry> Objectives = new();
}

[Serializable, NetSerializable]
public sealed class InstitutePersonEntry
{
    public NetEntity Mind;
    public string Name = string.Empty;
}

[Serializable, NetSerializable]
public sealed class InstituteItemEntry
{
    public string Prototype = string.Empty;
    public string Name = string.Empty;
}

/// <summary>Server -> client: everything the Institute network window shows.</summary>
[Serializable, NetSerializable]
public sealed class InstituteNetworkStateEvent : EntityEventArgs
{
    public NetEntity Self;
    public int Balance;
    public bool IsCommand;
    public bool IsDirector;
    public List<InstituteMemberEntry> Members = new();
    public List<InstitutePersonEntry> People = new();
    public List<InstituteItemEntry> StealItems = new();
    /// <summary>Open tasks on the board, for every member.</summary>
    public List<InstituteBoardEntry> Board = new();
    /// <summary>Board tasks this member holds and hasn't been paid for yet.</summary>
    public int BoardHeld;
    public int BoardLimit;
    /// <summary>The Director's stock. Only sent to the Director.</summary>
    public List<InstituteStockEntry> Stock = new();
    /// <summary>Director race only: trade caps for Research Points here.</summary>
    public bool CanTradeCaps;
    public int CapsCarried;
    public int CapsSaved;
    public int CapsPerPoint;
    /// <summary>Everything in the shop and whether it needs approval. Only sent to the Director.</summary>
    public List<InstituteLockEntry> Locks = new();
    /// <summary>People waiting for the Director to approve a purchase. Only sent to the Director.</summary>
    public List<InstitutePurchaseRequestEntry> PurchaseRequests = new();
    /// <summary>The Director and Division Heads read what everyone bought this round.</summary>
    public bool CanReadBuyLog;
    public List<InstituteBuyLogEntry> BuyLog = new();
    /// <summary>The Director and Division Heads switch the healing nanites of people below them.</summary>
    public bool CanControlNanites;
    public List<InstituteNaniteEntry> Nanites = new();
    public string? Status;
}

[Serializable, NetSerializable]
public sealed class InstituteSendPointsEvent : EntityEventArgs
{
    public NetEntity Target;
    public int Amount;
}

/// <summary>Command only: give a member a PIN of the commander's choosing.</summary>
[Serializable, NetSerializable]
public sealed class InstituteSetPinEvent : EntityEventArgs
{
    public NetEntity Target;
    public string Pin = string.Empty;
}

/// <summary>Command only. A null target resets every member's PIN.</summary>
[Serializable, NetSerializable]
public sealed class InstituteResetPinEvent : EntityEventArgs
{
    public NetEntity? Target;
}

[Serializable, NetSerializable]
public sealed class InstituteAssignObjectiveEvent : EntityEventArgs
{
    public NetEntity Target;
    public InstituteObjectiveKind Kind;
    public NetEntity? Person;
    public string? Item;
    public string Title = string.Empty;
    public string Text = string.Empty;
    public int Reward;
}

[Serializable, NetSerializable]
public sealed class InstituteObjectiveActionEvent : EntityEventArgs
{
    public NetEntity Objective;
    /// <summary>True removes the objective, false force-completes it.</summary>
    public bool Remove;
}

/// <summary>An item the Director put in the uplink's "Director's stock" tab.</summary>
[Serializable, NetSerializable]
public sealed class InstituteStockEntry
{
    public string Prototype = string.Empty;
    public string Name = string.Empty;
    public int Price;
}

/// <summary>Director only: add an item to the Director's stock (or change its price), or remove it.</summary>
[Serializable, NetSerializable]
public sealed class InstituteStockEditEvent : EntityEventArgs
{
    public string Prototype = string.Empty;
    public int Price;
    public bool Remove;
}

public static class InstituteDirectorStock
{
    public const int MinPrice = 1;
    public const int MaxPrice = 500;

    /// <summary>Only real items a player could spawn: no abstract, hidden or non-item entities.</summary>
    public static bool IsStockable(EntityPrototype proto)
    {
        return !proto.Abstract && !proto.HideSpawnMenu && proto.Components.ContainsKey("Item");
    }
}

/// <summary>A task on the Institute board.</summary>
[Serializable, NetSerializable]
public sealed class InstituteBoardEntry
{
    public int Id;
    public string Title = string.Empty;
    public string Text = string.Empty;
    public int Reward;
    public string PostedBy = string.Empty;
    public bool Preset;
}

/// <summary>Command only: post a task to the board. Same fields as a direct order.</summary>
[Serializable, NetSerializable]
public sealed class InstituteBoardPostEvent : EntityEventArgs
{
    public InstituteObjectiveKind Kind;
    public NetEntity? Person;
    public string? Item;
    public string Title = string.Empty;
    public string Text = string.Empty;
    public int Reward;
}

/// <summary>Command only: take a task off the board.</summary>
[Serializable, NetSerializable]
public sealed class InstituteBoardRemoveEvent : EntityEventArgs
{
    public int Id;
}

/// <summary>Any member: accept a board task as your own objective.</summary>
[Serializable, NetSerializable]
public sealed class InstituteBoardAcceptEvent : EntityEventArgs
{
    public int Id;
}

// #Reclamation Project - store approval, buy log and caps trade (user, 2026-12-22).

[Serializable, NetSerializable]
public sealed class InstituteLockEntry
{
    public string Listing = string.Empty;
    public string Name = string.Empty;
    public int Price;
    public bool Locked;
}

[Serializable, NetSerializable]
public sealed class InstitutePurchaseRequestEntry
{
    public int Id;
    public string Buyer = string.Empty;
    public string Item = string.Empty;
    public int Price;
}

[Serializable, NetSerializable]
public sealed class InstituteBuyLogEntry
{
    public TimeSpan Time;
    public string Buyer = string.Empty;
    public string Item = string.Empty;
    public int Price;
}

[Serializable, NetSerializable]
public sealed class InstituteNaniteEntry
{
    public NetEntity Body;
    public string Name = string.Empty;
    public string Job = string.Empty;
    public bool On;
    /// <summary>Switched off by somebody who outranks the viewer.</summary>
    public bool Locked;
    /// <summary>Switched on, but an EMP has them knocked out for now.</summary>
    public bool Emp;
}

/// <summary>Director and Division Heads: switch healing nanites off or on. A null target means everyone below them.</summary>
[Serializable, NetSerializable]
public sealed class InstituteSetNanitesEvent : EntityEventArgs
{
    public NetEntity? Target;
    public bool On;
}

/// <summary>Director only: make a shop item need approval, or free it again.</summary>
[Serializable, NetSerializable]
public sealed class InstituteLockItemEvent : EntityEventArgs
{
    public string Listing = string.Empty;
    public bool Locked;
}

/// <summary>Director only: answer a purchase request.</summary>
[Serializable, NetSerializable]
public sealed class InstituteAnswerPurchaseEvent : EntityEventArgs
{
    public int Id;
    public bool Approve;
}

/// <summary>Director race only: trade this many caps (carried ones first, then the saved wallet).</summary>
[Serializable, NetSerializable]
public sealed class InstituteTradeCapsEvent : EntityEventArgs
{
    public int Caps;
}
