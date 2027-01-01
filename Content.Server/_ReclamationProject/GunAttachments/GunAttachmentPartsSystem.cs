using System.Linq;
using Content.Server.Popups;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Whitelist;
using Content.Shared.Containers.ItemSlots;
using Robust.Server.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.GunAttachments;

/// <summary>
/// The parts that have to remember something between shots: a bolt that heats up and jams,
/// a suppressor that fouls, the two underbarrel weapons, and a
/// stock on a hinge. What stops the trigger lives in <see cref="GunAttachmentPartsModifiersSystem"/>.
/// </summary>
public sealed class GunAttachmentPartsSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly GunAttachmentPartsModifiersSystem _parts = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunAttachmentsComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<GunAttachmentsComponent, GetVerbsEvent<Verb>>(OnFoldVerb);
        SubscribeLocalEvent<GunAttachmentsComponent, FireUnderbarrelActionEvent>(OnFireUnderbarrel);
        // The main gun gets first refusal, so a shell still goes into a shotgun before its underbarrel.
        SubscribeLocalEvent<GunAttachmentsComponent, InteractUsingEvent>(OnLoadFitted,
            after: new[] { typeof(ItemSlotsSystem), typeof(SharedGunSystem) });
        SubscribeLocalEvent<GunUnderbarrelComponent, InteractUsingEvent>(OnLoadLoose,
            after: new[] { typeof(ItemSlotsSystem), typeof(SharedGunSystem) });
        SubscribeLocalEvent<GunUnderbarrelComponent, UseInHandEvent>(OnEmpty);
    }

    // ---------------------------------------------------------------- firing

    private void OnShot(Entity<GunAttachmentsComponent> gun, ref GunShotEvent args)
    {
        var shots = Math.Max(1, args.Ammo.Count);

        if (gun.Comp.MuzzleSlot.Item is { } muzzle && TryComp<GunFoulingSuppressorComponent>(muzzle, out var suppressor))
        {
            var wasClean = suppressor.RoundsFired < suppressor.RoundsBeforeFouling;
            suppressor.RoundsFired += shots;
            Dirty(muzzle, suppressor);
            if (wasClean && suppressor.RoundsFired >= suppressor.RoundsBeforeFouling)
            {
                _popup.PopupEntity(Loc.GetString("gun-attachment-suppressor-fouled"), gun, args.User);
                _gun.RefreshModifiers(gun.Owner);
            }
        }

        if (gun.Comp.BoltSlot.Item is not { } bolt || !TryComp<GunLightBoltComponent>(bolt, out var kit))
            return;

        var cooled = kit.Cooling * (float) (_timing.CurTime - gun.Comp.BoltHeatTime).TotalSeconds;
        var before = Math.Max(0f, gun.Comp.BoltHeat - cooled);
        gun.Comp.BoltHeat = Math.Clamp(before + kit.HeatPerShot * shots, 0f, 1f);
        gun.Comp.BoltHeatTime = _timing.CurTime;

        // A light carrier only short-strokes once it is really hot, and it says so first.
        if (gun.Comp.BoltHeat < kit.JamAboveHeat)
            return;
        if (before < kit.JamAboveHeat)
            _popup.PopupEntity(Loc.GetString("gun-attachment-bolt-hot"), gun, args.User);
        var over = (gun.Comp.BoltHeat - kit.JamAboveHeat) / Math.Max(0.01f, 1f - kit.JamAboveHeat);
        if (!_random.Prob(Math.Clamp(kit.JamChanceHot * over, 0f, 1f)))
            return;
        gun.Comp.BoltJammedUntil = _timing.CurTime + TimeSpan.FromSeconds(kit.JamSeconds);
        gun.Comp.BoltHeat = kit.HeatAfterJam;
        Dirty(gun);
        _audio.PlayPvs(kit.JamSound, gun);
        _popup.PopupEntity(Loc.GetString("gun-attachment-bolt-jams"), gun, args.User);
    }

    // ---------------------------------------------------------------- the stock hinge

    /// <summary>Folding is in the gun's right-click menu, not on the action bar (user, 2026-12-30).</summary>
    private void OnFoldVerb(Entity<GunAttachmentsComponent> gun, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null
            || gun.Comp.StockSlot.Item is not { } stock || !HasComp<GunFoldingStockComponent>(stock))
            return;
        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(gun.Comp.StockFolded ? "gun-attachment-stock-unfold-verb" : "gun-attachment-stock-fold-verb"),
            Icon = new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/fold.svg.192dpi.png")),
            Priority = 2,
            Act = () => ToggleStock(gun, user),
        });
    }

    public void ToggleStock(Entity<GunAttachmentsComponent> gun, EntityUid user)
    {
        if (gun.Comp.StockSlot.Item is not { } stock || !TryComp<GunFoldingStockComponent>(stock, out var folding))
            return;
        gun.Comp.StockFolded = !gun.Comp.StockFolded;
        Dirty(gun);
        _audio.PlayPvs(folding.FoldSound, gun);
        _popup.PopupEntity(Loc.GetString(gun.Comp.StockFolded
            ? "gun-attachment-stock-folded" : "gun-attachment-stock-unfolded"), gun, user);
        _gun.RefreshModifiers(gun.Owner, rescaleRecoil: true);
        var folded = new GunStockFoldedEvent(gun.Comp.StockFolded);
        RaiseLocalEvent(gun, ref folded);
    }

    // ---------------------------------------------------------------- underbarrel weapons

    public Container Rounds(EntityUid under)
        => _containers.EnsureContainer<Container>(under, GunUnderbarrelComponent.RoundsContainer);

    private void OnLoadFitted(Entity<GunAttachmentsComponent> gun, ref InteractUsingEvent args)
    {
        if (args.Handled || gun.Comp.UnderSlot.Item is not { } item
            || !TryComp<GunUnderbarrelComponent>(item, out var under))
            return;
        args.Handled = TryLoad((item, under), args.Used, args.User);
    }

    private void OnLoadLoose(Entity<GunUnderbarrelComponent> under, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = TryLoad(under, args.Used, args.User);
    }

    private bool TryLoad(Entity<GunUnderbarrelComponent> under, EntityUid round, EntityUid user)
    {
        if (!TryComp<CartridgeAmmoComponent>(round, out var cartridge) || cartridge.Spent
            || !_whitelist.IsValid(under.Comp.Accepts, round))
            return false;

        var rounds = Rounds(under);
        if (rounds.ContainedEntities.Count >= under.Comp.Capacity)
        {
            _popup.PopupEntity(Loc.GetString("gun-attachment-underbarrel-full"), user, user);
            return true;
        }

        if (!_containers.Insert(round, rounds))
            return false;
        _audio.PlayPvs(under.Comp.LoadSound, user);
        _popup.PopupEntity(Loc.GetString("gun-attachment-underbarrel-loaded",
            ("count", rounds.ContainedEntities.Count), ("max", under.Comp.Capacity)), user, user);
        return true;
    }

    /// <summary>Use the part in your hand to tip the rounds back out of it.</summary>
    private void OnEmpty(Entity<GunUnderbarrelComponent> under, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;
        var rounds = Rounds(under).ContainedEntities.ToArray();
        if (rounds.Length == 0)
            return;
        foreach (var round in rounds)
            _hands.PickupOrDrop(args.User, round);
        _popup.PopupEntity(Loc.GetString("gun-attachment-underbarrel-emptied"), args.User, args.User);
        args.Handled = true;
    }

    private void OnFireUnderbarrel(Entity<GunAttachmentsComponent> gun, ref FireUnderbarrelActionEvent args)
    {
        var user = args.Performer;
        if (args.Handled || gun.Comp.UnderSlot.Item is not { } item
            || !TryComp<GunUnderbarrelComponent>(item, out var under)
            || !TryComp<GunComponent>(item, out var second))
            return;
        if (!_hands.IsHolding(user, gun.Owner, out _) || !_blocker.CanAttack(user) || _timing.CurTime < under.NextShot)
            return;

        // Everything that decides whether this person may shoot at all, and then this gun's own sight.
        var attempt = new ShotAttemptedEvent { User = user, Used = (item, second) };
        RaiseLocalEvent(user, ref attempt);
        if (attempt.Cancelled || _parts.SightRefuses(gun, user, args.Target))
            return;

        var from = Transform(user).Coordinates;
        if (_transform.GetMapId(from) != _transform.GetMapId(args.Target))
            return;

        var rounds = Rounds(item);
        args.Handled = true;
        if (rounds.ContainedEntities.Count == 0)
        {
            _audio.PlayPvs(second.SoundEmpty, gun);
            _popup.PopupEntity(Loc.GetString("gun-attachment-underbarrel-empty"), user, user);
            return;
        }

        var round = rounds.ContainedEntities[^1];
        if (!TryComp<CartridgeAmmoComponent>(round, out var cartridge) || !_containers.Remove(round, rounds, destination: from))
            return;

        under.NextShot = _timing.CurTime + TimeSpan.FromSeconds(under.Cooldown);
        _gun.Shoot(item, second, new List<(EntityUid? Entity, IShootable Shootable)> { (round, cartridge) },
            from, args.Target, out _, user);
        // The gun code leaves the shooter's own shot sound to their client, which never fired this one.
        _audio.PlayEntity(second.SoundGunshotModified ?? second.SoundGunshot, user, gun);
    }
}
