using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Operators;

public sealed partial class OperatorOpenLedgerEvent : InstantActionEvent;

[Serializable, NetSerializable]
public enum OperatorLedgerKey : byte { Key }

[Serializable, NetSerializable]
public sealed class OperatorLedgerRequest(bool archive, int page, int cancelId = 0) : BoundUserInterfaceMessage
{
    public readonly bool Archive = archive;
    public readonly int Page = page;
    public readonly int CancelId = cancelId;
}

[Serializable, NetSerializable]
public sealed class OperatorLedgerRow(int number, string status, string parties, string terms, bool funded)
{
    public readonly int Number = number;
    public readonly string Status = status;
    public readonly string Parties = parties;
    public readonly string Terms = terms;
    public readonly bool Funded = funded;
}

[Serializable, NetSerializable]
public sealed class OperatorLedgerState(bool archive, int page, int pages, int current, int finished,
    OperatorLedgerRow[] rows) : BoundUserInterfaceState
{
    public readonly bool Archive = archive;
    public readonly int Page = page;
    public readonly int Pages = pages;
    public readonly int Current = current;
    public readonly int Finished = finished;
    public readonly OperatorLedgerRow[] Rows = rows;
}
