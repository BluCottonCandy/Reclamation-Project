using Robust.Shared.Player;

namespace Content.Shared._ReclamationProject.Bunker;

public sealed class BunkerLookSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeAllEvent<BunkerLookEvent>(OnLook);
    }

    private void OnLook(BunkerLookEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not {} user ||
            !TryComp<BunkerVisitorComponent>(user, out var visitor) ||
            !HasComp<BunkerRoomComponent>(Transform(user).GridUid) ||
            !float.IsFinite(message.Yaw))
            return;

        visitor.Yaw = MathF.IEEERemainder(message.Yaw, MathF.Tau);
        Dirty(user, visitor);
    }
}
