using System.Collections.Immutable;

namespace Content.Shared._ReclamationProject.Operators;

public static class OperatorJobs
{
    public static readonly ImmutableArray<string> Ids = ImmutableArray.Create(
        "OperatorsSpirit",
        "OperatorsGhost",
        "OperatorsSpectre",
        "OperatorsShade",
        "OperatorsPhantom",
        "OperatorsWraith",
        "OperatorsRevenant");

    public static bool Contains(string? id) => id != null && Ids.Contains(id);
}
