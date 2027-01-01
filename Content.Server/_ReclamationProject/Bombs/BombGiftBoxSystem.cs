using Content.Server.Defusable.Components;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Explosion.Components;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - hides a bomb in a big gift box, ticking or not. The timer keeps running inside (user, 2026-12-27).</summary>
public sealed class BombGiftBoxSystem : EntitySystem
{
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BombGiftBoxComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<BombGiftBoxComponent, BombWrapDoAfterEvent>(OnWrapped);
        SubscribeLocalEvent<BigGiftBoxComponent, InteractHandEvent>(OnHand);
        SubscribeLocalEvent<BigGiftBoxComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<BigGiftBoxComponent, BigGiftOpenDoAfterEvent>(OnOpened);
        SubscribeLocalEvent<BigGiftBoxComponent, EntRemovedFromContainerMessage>(OnEmptied);
    }

    private void OnVerbs(Entity<BombGiftBoxComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Hands == null || !ent.Comp.HasBox || _containers.IsEntityInContainer(ent)
            || !_tech.KnowsTech(args.User))
            return;

        var user = args.User;
        foreach (var parcel in new[] { false, true })
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(parcel ? "bomb-parcel-verb" : "bomb-gift-verb"),
                Priority = parcel ? 8 : 9,
                Act = () => _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.WrapTime, new BombWrapDoAfterEvent { Parcel = parcel }, ent, ent)
                {
                    BreakOnMove = true,
                    BreakOnDamage = true,
                    NeedHand = true,
                }),
            });
        }
    }

    private void OnWrapped(Entity<BombGiftBoxComponent> ent, ref BombWrapDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryWrap(ent, args.User, args.Parcel))
            return;
        args.Handled = true;
    }

    public bool TryWrap(Entity<BombGiftBoxComponent> ent, EntityUid user, bool parcel = false)
    {
        if (!ent.Comp.HasBox || _containers.IsEntityInContainer(ent))
            return false;

        // Only the Institute knows how to pack one of its own charges (user, 2026-12-28).
        if (!_tech.KnowsTech(user))
        {
            _popup.PopupEntity(Loc.GetString("bomb-gift-not-institute"), ent, user);
            return false;
        }

        // Otherwise anyone could box up a planted bomb and drag it away. Only whoever started it can.
        if (TryComp<ActiveTimerTriggerComponent>(ent, out var timer) && timer.User != user)
        {
            // Legs in the floor: for everyone else it is part of the station now (user, 2026-12-27).
            var why = TryComp<FissionChargeComponent>(ent, out var charge) && charge.Drilled
                ? "fission-charge-drilled"
                : "bomb-gift-not-yours";
            _popup.PopupEntity(Loc.GetString(why), ent, user);
            return false;
        }

        var box = Spawn(parcel ? ent.Comp.Parcel : ent.Comp.Box, _transform.GetMoverCoordinates(ent));
        if (Transform(ent).Anchored)
            _transform.Unanchor(ent, Transform(ent));
        if (!_containers.Insert(ent.Owner, _containers.EnsureContainer<ContainerSlot>(box, BigGiftBoxComponent.Container)))
        {
            Del(box);
            return false;
        }

        ent.Comp.HasBox = false;
        _audio.PlayPvs(Comp<BigGiftBoxComponent>(box).Sound, box);
        _log.Add(LogType.Action, LogImpact.High, $"{ToPrettyString(user):user} hid {ToPrettyString(ent):bomb} in {ToPrettyString(box):box}");
        return true;
    }

    private void OnHand(Entity<BigGiftBoxComponent> ent, ref InteractHandEvent args)
    {
        if (!args.Handled)
            args.Handled = StartOpening(ent, args.User);
    }

    private void OnActivate(Entity<BigGiftBoxComponent> ent, ref ActivateInWorldEvent args)
    {
        if (!args.Handled && args.Complex)
            args.Handled = StartOpening(ent, args.User);
    }

    private bool StartOpening(Entity<BigGiftBoxComponent> ent, EntityUid user)
    {
        _popup.PopupEntity(Loc.GetString("big-gift-opening"), ent, user);
        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.OpenTime, new BigGiftOpenDoAfterEvent(), ent, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnOpened(Entity<BigGiftBoxComponent> ent, ref BigGiftOpenDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;
        Open(ent);
    }

    public void Open(Entity<BigGiftBoxComponent> ent)
    {
        var coords = _transform.GetMoverCoordinates(ent);
        var slot = _containers.EnsureContainer<ContainerSlot>(ent, BigGiftBoxComponent.Container);
        var inside = slot.ContainedEntity;
        _audio.PlayPvs(ent.Comp.Sound, coords);
        Spawn(ent.Comp.Trash, coords);

        // A ticking bomb drops its bolts again, like when it was armed. Emptying the box removes it.
        if (inside == null)
            QueueDel(ent);
        else if (_containers.Remove(inside.Value, slot) && TryComp<DefusableComponent>(inside, out var bomb) && bomb.Bolted)
            _transform.AnchorEntity(inside.Value, Transform(inside.Value));
    }

    // Also when the bomb goes off inside.
    private void OnEmptied(Entity<BigGiftBoxComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == BigGiftBoxComponent.Container && !TerminatingOrDeleted(ent))
            QueueDel(ent);
    }
}
