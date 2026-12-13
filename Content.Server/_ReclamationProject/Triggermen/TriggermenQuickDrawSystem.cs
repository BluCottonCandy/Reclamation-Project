using Content.Shared._EstacaoPirata.Cards.Card;
using Content.Shared._EstacaoPirata.Cards.Stack;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Throwing;

namespace Content.Server._ReclamationProject.Triggermen;

[RegisterComponent]
public sealed partial class TriggermenQuickDrawComponent : Component
{
    public EntityUid? LastDraw;
}

public sealed class TriggermenQuickDrawSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<TriggermenQuickDrawComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<CardComponent, ThrownEvent>(OnThrown);
    }

    private void OnUse(EntityUid uid, TriggermenQuickDrawComponent deck, UseInHandEvent args)
    {
        if (args.Handled || !_hands.IsHolding(args.User, uid))
            return;

        args.Handled = true;
        Draw(args.User, uid, deck);
    }

    private void OnThrown(EntityUid uid, CardComponent card, ref ThrownEvent args)
    {
        if (args.User is not { } user)
            return;

        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (!TryComp<TriggermenQuickDrawComponent>(held, out var deck) || deck.LastDraw != uid)
                continue;

            deck.LastDraw = null;
            Draw(user, held, deck);
            return;
        }
    }

    private void Draw(EntityUid user, EntityUid uid, TriggermenQuickDrawComponent deck)
    {
        if (!_hands.TryGetEmptyHand(user, out var hand) ||
            !TryComp<CardStackComponent>(uid, out var stack) || stack.Cards.Count == 0)
            return;

        // Transfer directly so the normal stack split doesn't eject the final card.
        // CardStackSystem removes the card from Cards on container removal.
        var card = stack.Cards[^1];
        if (!_hands.TryPickup(user, card, hand))
            return;

        _hands.SetActiveHand(user, hand);
        deck.LastDraw = card;
        Dirty(uid, stack);
        var change = new CardStackQuantityChangeEvent(GetNetEntity(uid), GetNetEntity(card), StackQuantityChangeType.Removed);
        RaiseLocalEvent(uid, change);
        RaiseNetworkEvent(change);
        if (stack.Cards.Count == 0)
            QueueDel(uid);
    }
}
