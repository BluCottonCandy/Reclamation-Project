using System.Linq;

namespace Content.Shared._ReclamationProject.Operators;

public static class OperatorJobs
{
    public static readonly IReadOnlyList<string> Ids = Array.AsReadOnly(new[]
    {
        "OperatorsSpirit",
        "OperatorsGhost",
        "OperatorsSpectre",
        "OperatorsShade",
        "OperatorsPhantom",
        "OperatorsWraith",
        "OperatorsRevenant",
    });

    public static bool Contains(string? id) => id != null && Ids.Contains(id);
}
