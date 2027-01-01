// #Reclamation Project - two magazines taped together: empty one, turn it over, carry on.
using Content.Server.Popups;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.GunPlatforms;

public sealed class TapedMagazineSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TapedMagazineComponent, MapInitEvent>(OnMapInit);
        // Turning it over comes first, or using it in hand would only pop a round out.
        SubscribeLocalEvent<TapedMagazineComponent, UseInHandEvent>(OnUse, before: new[] { typeof(SharedGunSystem) });
        SubscribeLocalEvent<TapedMagazineComponent, ExaminedEvent>(OnExamined);
    }

    private ContainerSlot Side(EntityUid uid)
        => _containers.EnsureContainer<ContainerSlot>(uid, TapedMagazineComponent.ContainerId);

    private void OnMapInit(Entity<TapedMagazineComponent> ent, ref MapInitEvent args)
    {
        var side = Side(ent);
        if (ent.Comp.OtherSide is { } proto && side.ContainedEntity == null)
            _containers.Insert(Spawn(proto, Transform(ent).Coordinates), side);
    }

    public int Rounds(EntityUid uid)
    {
        var ev = new GetAmmoCountEvent();
        RaiseLocalEvent(uid, ref ev);
        return ev.Count;
    }

    private void OnUse(Entity<TapedMagazineComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || Side(ent).ContainedEntity == null)
            return;
        args.Handled = true;
        Flip(ent, args.User);
    }

    /// <summary>Puts the other magazine in the hand and this one behind it. Returns the one now on top.</summary>
    public EntityUid? Flip(EntityUid uid, EntityUid user)
    {
        var side = Side(uid);
        if (side.ContainedEntity is not { } other || !_hands.IsHolding(user, uid, out var hand))
            return null;

        _containers.Remove(other, side);
        _hands.TryDrop(user, uid, checkActionBlocker: false, doDropInteraction: false);
        _containers.Insert(uid, Side(other));
        _hands.TryPickup(user, other, hand, checkActionBlocker: false, animate: false);
        _popup.PopupEntity(Loc.GetString("platform-magazine-flipped", ("count", Rounds(other))), user, user);
        return other;
    }

    private void OnExamined(Entity<TapedMagazineComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange && Side(ent).ContainedEntity is { } other)
            args.PushMarkup(Loc.GetString("platform-magazine-other-side", ("count", Rounds(other))));
    }
}
