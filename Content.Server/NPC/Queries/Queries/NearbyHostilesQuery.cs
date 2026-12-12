using Content.Server.NPC.Systems;

namespace Content.Server.NPC.Queries.Queries;

/// <summary>
/// Returns nearby entities considered hostile from <see cref="FactionSystem"/>
/// </summary>
public sealed partial class NearbyHostilesQuery : UtilityQuery
{
    /// <summary>Include NPCs that consider the owner hostile even when the relationship is one-way.</summary>
    [DataField] public bool IncludeAggressors;
}
