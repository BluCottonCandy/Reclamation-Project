using Content.Server.GameTicking;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared._Misfits.NCRRankPin;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._Misfits.NCRRankPin;

public sealed class NCRRankPinSpawnSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PlayTimeTrackingManager _playTime = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize() =>
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        if (args.JobId == null)
            return;

        NCRRankPinProgressionPrototype? progression = null;
        foreach (var proto in _proto.EnumeratePrototypes<NCRRankPinProgressionPrototype>())
        {
            foreach (var protoJob in proto.Jobs)
            {
                if (protoJob.Id != args.JobId)
                    continue;
                progression = proto;
                break;
            }
            if (progression != null)
                break;
        }

        if (progression == null || !progression.SpawnOnRoundstart)
            return;

        if (!_playTime.TryGetTrackerTimes(args.Player, out var times))
            return;

        var pinEntity = progression.EarnedPin(_proto, times);

        if (pinEntity == null)
            return;

        var pin = Spawn(pinEntity.Value, Transform(args.Mob).Coordinates);
        if (!_hands.TryPickupAnyHand(args.Mob, pin, checkActionBlocker: false))
            QueueDel(pin);
    }
}
