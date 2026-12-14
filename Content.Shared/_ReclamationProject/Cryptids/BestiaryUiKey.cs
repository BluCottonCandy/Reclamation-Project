using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cryptids;

[Serializable, NetSerializable]
public enum BestiaryUiKey : byte
{
    Read
}

public static class HuntJournal
{
    public static readonly IReadOnlyList<(string Suffix, string Entry)> Cases = new (string Suffix, string Entry)[]
    {
        ("Swan", "swan"), ("Salem", "shroud"), ("Queen", "mirelurk"), ("Razorclaw", "razorclaw"),
        ("Mythic", "deathclaw"), ("Maypole", "maypole"), ("Wendigo", "wendigo"), ("Zetan", "alien"),
        ("Gatorclaw", "gatorclaw"), ("BloodwormQueen", "bloodworm"),
        ("NukalurkQueen", "nukalurk"), ("GrandchesterEcho", "lucy"),
    };
}

[Serializable, NetSerializable]
public sealed class HuntJournalRequest(int hunt = 0, int guess = -1) : BoundUserInterfaceMessage
{
    public readonly int Hunt = hunt;
    public readonly int Guess = guess;
}

[Serializable, NetSerializable]
public sealed class HuntJournalPage : BoundUserInterfaceMessage
{
    public int Hunt;
    public string Status = string.Empty;
    public string[] Notes = Array.Empty<string>();
    public bool CanGuess;
}
