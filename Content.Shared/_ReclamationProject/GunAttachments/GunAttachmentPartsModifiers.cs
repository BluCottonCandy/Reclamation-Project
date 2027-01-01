using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._ReclamationProject.GunAttachments;

/// <summary>
/// How the bench-fitted parts change the gun. Everything here is a plain multiplier
/// on the gun's own numbers, so a part never hides what it does.
/// </summary>
public sealed class GunAttachmentPartsModifiersSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly GunQuietShotSystem _quiet = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly InstituteTechSystem _institute = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunAttachmentsComponent, ShotAttemptedEvent>(OnShotAttempt);
        SubscribeLocalEvent<GunLightBoltComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnLightBolt);
        SubscribeLocalEvent<GunMatchBoltComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnMatchBolt);
        SubscribeLocalEvent<GunMatchBoltComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnMatchBoltAmmo);
        SubscribeLocalEvent<GunMuzzleBrakeComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnBrake);
        SubscribeLocalEvent<GunMuzzleBrakeComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnBrakeAmmo);
        SubscribeLocalEvent<GunFoulingSuppressorComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnFouling);
        SubscribeLocalEvent<GunFoulingSuppressorComponent, GunAttachmentRelayedEvent<GunMuzzleFlashAttemptEvent>>(OnFoulingFlash);
        SubscribeLocalEvent<GunRedDotComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnRedDot);
        SubscribeLocalEvent<GunRedDotComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnRedDotAmmo);
        SubscribeLocalEvent<GunScopeComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnScope);
        SubscribeLocalEvent<GunScopeComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnScopeAmmo);
        SubscribeLocalEvent<GunFoldingStockComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnFolding);
        SubscribeLocalEvent<GunFoldingStockComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnFoldingAmmo);
        SubscribeLocalEvent<GunFixedStockComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnFixedStock);
        SubscribeLocalEvent<GunFixedStockComponent, GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent>>(OnFixedStockAmmo);
        SubscribeLocalEvent<GunSquadBoltComponent, GunAttachmentRelayedEvent<GunRefreshModifiersEvent>>(OnSquadBolt);
    }

    private static void Accuracy(ref GunRefreshModifiersEvent args, float multiplier)
    {
        args.MinAngle *= multiplier;
        args.MaxAngle *= multiplier;
        args.AngleIncrease *= multiplier;
    }

    private bool Wielded(EntityUid gun)
        => TryComp<WieldableComponent>(gun, out var wield) && wield.Wielded;

    // ---------------------------------------------------------------- pulling the trigger

    private void OnShotAttempt(Entity<GunAttachmentsComponent> gun, ref ShotAttemptedEvent args)
    {
        if (gun.Comp.BoltSlot.Item is { } bolt && HasComp<GunLightBoltComponent>(bolt)
            && _timing.CurTime < gun.Comp.BoltJammedUntil)
        {
            Refuse(gun, args.User, "gun-attachment-bolt-jammed");
            args.Cancel();
            return;
        }

        if (SightRefuses(gun, args.User, args.Used.Comp.ShootCoordinates))
            args.Cancel();
    }

    /// <summary>
    /// The Institute sight's two rules: dead in an outsider's hands, and it will not fire down a
    /// line with a living Institute body in it. Anyone behind a wall is not in the line.
    /// </summary>
    public bool SightRefuses(Entity<GunAttachmentsComponent> gun, EntityUid user, EntityCoordinates? aim)
    {
        if (gun.Comp.HoloSlot.Item is not { } sight || !TryComp<GunIffSightComponent>(sight, out var iff))
            return false;

        if (iff.LockedToInstitute && !_institute.KnowsTech(user))
        {
            Refuse(gun, user, "gun-attachment-iff-locked");
            return true;
        }

        if (aim is not { } coordinates || !FriendlyInLine(user, coordinates, iff))
            return false;
        Refuse(gun, user, "gun-attachment-iff-friendly");
        return true;
    }

    private bool FriendlyInLine(EntityUid user, EntityCoordinates aim, GunIffSightComponent iff)
    {
        var from = _transform.GetMapCoordinates(user);
        var to = _transform.ToMapCoordinates(aim);
        var line = to.Position - from.Position;
        if (from.MapId != to.MapId || line.LengthSquared() < 0.0001f)
            return false;
        var direction = Vector2.Normalize(line);

        foreach (var (uid, mob) in _lookup.GetEntitiesInRange<MobStateComponent>(from, iff.Range))
        {
            if (uid == user || _mobState.IsDead(uid, mob) || !_institute.KnowsTech(uid))
                continue;
            var where = _transform.GetMapCoordinates(uid);
            var offset = where.Position - from.Position;
            if (Vector2.Dot(offset, direction) <= 0f)
                continue;
            if (MathF.Abs(offset.X * direction.Y - offset.Y * direction.X) > iff.Clearance)
                continue;
            if (_examine.InRangeUnOccluded(from, where, iff.Range, null))
                return true;
        }
        return false;
    }

    private void Refuse(Entity<GunAttachmentsComponent> gun, EntityUid user, string message)
    {
        // The server is the only one that knows everybody's side, so it does the talking.
        if (_net.IsClient || _timing.CurTime < gun.Comp.NextRefusal)
            return;
        gun.Comp.NextRefusal = _timing.CurTime + TimeSpan.FromSeconds(1);
        _popup.PopupEntity(Loc.GetString(message), user, user);
    }

    // ---------------------------------------------------------------- bolt

    private void OnLightBolt(EntityUid uid, GunLightBoltComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        // A shorter wait between shots is a higher rate.
        if (component.FireRateMultiplier > 0f)
            args.Args.FireRate /= component.FireRateMultiplier;
    }

    private void OnMatchBolt(EntityUid uid, GunMatchBoltComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        if (component.FireRateMultiplier > 0f)
            args.Args.FireRate /= component.FireRateMultiplier;
        Accuracy(ref args.Args, component.AccuracyMultiplier);
    }

    private void OnMatchBoltAmmo(EntityUid uid, GunMatchBoltComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= component.AccuracyMultiplier;

    private void OnSquadBolt(EntityUid uid, GunSquadBoltComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        if (!TryComp<GunPlatformComponent>(args.Holder, out var platform) ||
            platform.Fitted.Values.All(fitted => fitted.Part.Id != component.NeedsPart))
            return;
        args.Args.FireRate = Math.Clamp(args.Args.FireRate * component.FireRateMultiplier, component.MinRate, component.MaxRate);
        args.Args.AngleIncrease *= component.ClimbMultiplier;
    }

    // ---------------------------------------------------------------- muzzle

    private void OnBrake(EntityUid uid, GunMuzzleBrakeComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        args.Args.CameraRecoilScalar *= component.RecoilMultiplier;
        Accuracy(ref args.Args, component.RecoilMultiplier);
        if (args.Args.SoundGunshot is not { } sound)
            return;
        var parameters = sound.Params.WithVolume(sound.Params.Volume + component.ExtraVolume);
        args.Args.SoundGunshot = sound switch
        {
            SoundPathSpecifier path => new SoundPathSpecifier(path.Path, parameters),
            SoundCollectionSpecifier collection when collection.Collection != null
                => new SoundCollectionSpecifier(collection.Collection.Value.Id, parameters),
            _ => sound,
        };
    }

    private void OnBrakeAmmo(EntityUid uid, GunMuzzleBrakeComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= component.RecoilMultiplier;

    private void OnFouling(EntityUid uid, GunFoulingSuppressorComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        var fouled = component.RoundsFired >= component.RoundsBeforeFouling;
        args.Args.ProjectileSpeed *= fouled ? component.FouledVelocityMultiplier : 0.94f;
        if (fouled || args.Args.SoundGunshot is not { } sound)
            return;
        if (_quiet.Get(args.Holder) is { } quiet)
        {
            args.Args.SoundGunshot = quiet;
            return;
        }
        // Keep the gun's own sound and its variation; only take the volume down.
        var parameters = sound.Params.WithVolume(sound.Params.Volume - 18f);
        args.Args.SoundGunshot = sound switch
        {
            SoundPathSpecifier path => new SoundPathSpecifier(path.Path, parameters),
            SoundCollectionSpecifier collection when collection.Collection != null
                => new SoundCollectionSpecifier(collection.Collection.Value.Id, parameters),
            _ => sound,
        };
    }

    private void OnFoulingFlash(EntityUid uid, GunFoulingSuppressorComponent component,
        ref GunAttachmentRelayedEvent<GunMuzzleFlashAttemptEvent> args)
    {
        if (component.RoundsFired < component.RoundsBeforeFouling)
            args.Args.Cancelled = true;
    }

    // ---------------------------------------------------------------- optic

    private void OnRedDot(EntityUid uid, GunRedDotComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        Accuracy(ref args.Args, component.AccuracyMultiplier);
        args.Args.AngleDecay *= component.DecayMultiplier;
    }

    private void OnRedDotAmmo(EntityUid uid, GunRedDotComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= component.AccuracyMultiplier;

    private void OnScope(EntityUid uid, GunScopeComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
        => Accuracy(ref args.Args, Wielded(args.Holder)
            ? component.WieldedAccuracyMultiplier
            : component.HipAccuracyMultiplier);

    private void OnScopeAmmo(EntityUid uid, GunScopeComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= Wielded(args.Holder)
            ? component.WieldedAccuracyMultiplier
            : component.HipAccuracyMultiplier;

    // ---------------------------------------------------------------- stock

    private void OnFixedStock(EntityUid uid, GunFixedStockComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        args.Args.MinAngle *= component.Spread;
        args.Args.MaxAngle *= component.Spread;
        args.Args.AngleIncrease *= component.Climb;
        args.Args.AngleDecay *= component.Settle;
        args.Args.CameraRecoilScalar *= component.Recoil;
        args.Args.FireRate *= component.FireRate;
    }

    private void OnFixedStockAmmo(EntityUid uid, GunFixedStockComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= component.Spread;

    private float FoldMultiplier(EntityUid gun, GunFoldingStockComponent component)
        => TryComp<GunAttachmentsComponent>(gun, out var attachments) && attachments.StockFolded
            ? component.FoldedControlMultiplier
            : component.UnfoldedControlMultiplier;

    private void OnFolding(EntityUid uid, GunFoldingStockComponent component,
        ref GunAttachmentRelayedEvent<GunRefreshModifiersEvent> args)
    {
        var multiplier = FoldMultiplier(args.Holder, component);
        args.Args.CameraRecoilScalar *= multiplier;
        Accuracy(ref args.Args, multiplier);
    }

    private void OnFoldingAmmo(EntityUid uid, GunFoldingStockComponent component,
        ref GunAttachmentRelayedEvent<GunGetAmmoSpreadEvent> args)
        => args.Args.Spread *= FoldMultiplier(args.Holder, component);
}
