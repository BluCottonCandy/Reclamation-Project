using Content.Shared.Hands.Components;
using Content.Shared.Inventory;
using Content.Shared.UserInterface;
using Robust.Shared.Containers;

namespace Content.Shared._ReclamationProject.Music;

/// <summary>
/// #Reclamation Project - lets a <see cref="PocketInstrumentComponent"/> be played from a pocket (user, 2026-12-28).
/// The vanilla "in hands only" rule is off for it, so this takes over: it must be somewhere on your person, and the
/// window shuts the moment it is not.
/// </summary>
public sealed class PocketInstrumentSystem : EntitySystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PocketInstrumentComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<PocketInstrumentComponent, EntParentChangedMessage>(OnMoved);
    }

    /// <summary>Who is carrying this: the owner of the hand or worn slot it sits in, if any.</summary>
    public EntityUid? Carrier(EntityUid uid)
    {
        if (!_containers.TryGetContainingContainer((uid, null, null), out var container))
            return null;

        // A hand and a pocket are both containers on the person themselves. A bag or a belt is not.
        return HasComp<HandsComponent>(container.Owner) || HasComp<InventoryComponent>(container.Owner)
            ? container.Owner
            : null;
    }

    private void OnOpenAttempt(Entity<PocketInstrumentComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (Carrier(ent) != args.User)
            args.Cancel();
    }

    private void OnMoved(Entity<PocketInstrumentComponent> ent, ref EntParentChangedMessage args)
    {
        if (!TryComp<ActivatableUIComponent>(ent, out var ui) || ui.Key == null)
            return;

        // Dropped, stuffed in a bag or taken off you: the window shuts and the music stops.
        if (Carrier(ent) is not { } carrier || ui.CurrentSingleUser is { } user && carrier != user)
            _ui.CloseUi(ent.Owner, ui.Key);
    }
}
