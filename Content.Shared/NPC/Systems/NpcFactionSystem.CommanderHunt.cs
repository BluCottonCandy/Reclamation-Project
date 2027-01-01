using System.Collections.Generic;
using Robust.Shared.Player;
using Content.Shared.NPC.Components;
using Content.Shared._ReclamationProject.Intelligence;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    /// <summary>Commander hunt orders also see players from friendly and neutral factions.</summary>
    public IEnumerable<EntityUid> GetCommanderHuntTargets(EntityUid follower, float range)
    {
        // Specialized hostility rules do not use the standard faction scan.
        if (HasComp<NpcFactionMemberComponent>(follower) &&
            !HasComp<OverriddenRobotComponent>(follower) && !IsPackGuard(follower))
        {
            // Gather visible players during the hostile scan. Yield them last as
            // before so equidistant targets retain the same priority.
            var players = new List<EntityUid>();
            foreach (var target in NearbyHostiles((follower, null, null), range, false, players))
                yield return target;
            foreach (var player in players)
                yield return player;
            yield break;
        }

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
