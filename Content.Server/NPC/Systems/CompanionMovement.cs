using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server.NPC.Systems;

/// <summary>Movement policy shared by recruited companions and commander summons.</summary>
internal static class CompanionMovement
{
    public const float Interval = 0.2f;
    public const float RetryInterval = 1f;
    public const float StopRange = 1.5f;
    private const float ResumeRange = 2.25f;
    private const float JumpDistance = 8f;
    private const float CatchUpDistance = 14f;

    public static bool OwnerMoved(MapCoordinates? previous, EntityUid? grid,
        MapCoordinates owner, EntityUid? ownerGrid) =>
        previous is { } last && (grid != ownerGrid || Beyond(last, owner, JumpDistance));

    public static bool NeedsCatchUp(MapCoordinates current, MapCoordinates owner, int failures) =>
        failures >= 3 || Beyond(current, owner, CatchUpDistance);

    public static bool Settled(MapCoordinates current, MapCoordinates owner, bool following) =>
        !Beyond(current, owner, following ? StopRange : ResumeRange);

    private static bool Beyond(MapCoordinates a, MapCoordinates b, float range) =>
        a.MapId != b.MapId || Vector2.DistanceSquared(a.Position, b.Position) > range * range;

    public static void Follow(NPCSteeringSystem steering, EntityUid follower, EntityUid owner)
    {
        steering.Register(follower, new EntityCoordinates(owner, Vector2.Zero)).Range = StopRange;
    }
}
