using System.Collections.Generic;
using Robust.Shared.Player;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    /// <summary>Commander hunt orders also see players from friendly and neutral factions.</summary>
    public IEnumerable<EntityUid> GetCommanderHuntTargets(EntityUid follower, float range)
    {
        foreach (var hostile in GetNearbyHostiles((follower, null, null), range))
            yield return hostile;

        // Use the same perception filters as hostiles, including Phantom and Stealth Boys.
        foreach (var nearby in GetNearbyFactions(follower, range, null))
        {
            if (HasComp<ActorComponent>(nearby))
                yield return nearby;
        }
    }
}
