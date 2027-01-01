// #Reclamation Project - keeps a platform gun's look, name and numbers in step with what is fitted.
using Content.Shared.Containers.ItemSlots;
using System.Linq;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Item;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.GunPlatforms;

public abstract class SharedGunPlatformSystem : EntitySystem
{
    [Dependency] protected readonly IPrototypeManager Protos = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedItemSystem _item = default!;
    [Dependency] private readonly ClothingSystem _clothing = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] protected readonly SharedContainerSystem Containers = default!;

    protected const string MagazineSlot = "gun_magazine";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunPlatformComponent, ItemSlotInsertAttemptEvent>(OnSlotInsert);
        SubscribeLocalEvent<GunPlatformComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<GunPlatformComponent, GunRefreshModifiersEvent>(OnRefresh,
            // This sets the gun's own numbers, so everything that multiplies them has to come after.
            before: new[] { typeof(WieldableSystem), typeof(GunAttachmentsSystem) });
        SubscribeLocalEvent<GunPlatformComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<GunPlatformComponent, ShotAttemptedEvent>(OnShotAttempt);
        SubscribeLocalEvent<GunPlatformComponent, ItemWieldedEvent>(OnWielded, after: new[] { typeof(WieldableSystem) });
        SubscribeLocalEvent<GunPlatformComponent, ItemUnwieldedEvent>(OnUnwielded, after: new[] { typeof(WieldableSystem) });
    }

    private void OnMapInit(Entity<GunPlatformComponent> ent, ref MapInitEvent args)
    {
        ReadStock(ent);
        Refresh(ent);
    }

    /// <summary>Remembers the receiver's own numbers, so parts always multiply the same base.</summary>
    protected void ReadStock(Entity<GunPlatformComponent> ent)
    {
        if (ent.Comp.StockRead || !TryComp<GunComponent>(ent, out var gun))
            return;

        ent.Comp.StockRead = true;
        ent.Comp.StockFireRate = gun.FireRate;
        ent.Comp.StockMinAngle = gun.MinAngle;
        ent.Comp.StockMaxAngle = gun.MaxAngle;
        ent.Comp.StockAngleIncrease = gun.AngleIncrease;
        ent.Comp.StockAngleDecay = gun.AngleDecay;
        ent.Comp.StockVelocity = gun.ProjectileSpeed;
        ent.Comp.StockModes = gun.AvailableModes;

        if (TryComp<BallisticAmmoProviderComponent>(ent, out var ballistic))
            ent.Comp.StockCapacity = ballistic.Capacity;

        ReadStockFeed(ent);
    }

    /// <summary>The magazine slot is the server's to touch, so the server fills these in.</summary>
    protected virtual void ReadStockFeed(Entity<GunPlatformComponent> ent) { }

    /// <summary>Lets the magazine slot take whatever the fitted feed takes, and nothing more.</summary>
    protected virtual void RefreshFeed(Entity<GunPlatformComponent> ent) { }

    /// <summary>Puts in or takes out the stock the build comes with.</summary>
    protected virtual void RefreshStock(Entity<GunPlatformComponent> ent) { }

    /// <summary>The magazine in the gun, if it is one that handles differently.</summary>
    protected PlatformMagazineComponent? FittedMagazine(EntityUid uid, out EntityUid? magazine)
    {
        magazine = Containers.TryGetContainer(uid, MagazineSlot, out var slot) && slot.ContainedEntities.Count > 0
            ? slot.ContainedEntities[0]
            : null;
        return CompOrNull<PlatformMagazineComponent>(magazine);
    }

    /// <summary>What is fitted in one place on the gun, if anything is.</summary>
    protected BallisticPartPrototype? Part(GunPlatformComponent comp, BallisticPartSlot slot)
        => comp.Fitted.TryGetValue(slot, out var fitted) && Protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part)
            ? part
            : null;

    /// <summary>A barrel and a chamber have to be cut for the same round.</summary>
    public bool Mismatched(GunPlatformComponent comp)
        => Part(comp, BallisticPartSlot.Barrel)?.Cartridge != Part(comp, BallisticPartSlot.Chamber)?.Cartridge;

    private void OnShotAttempt(Entity<GunPlatformComponent> ent, ref ShotAttemptedEvent args)
    {
        if (!Mismatched(ent.Comp))
            return;
        args.Cancel();
        TellMismatched(ent, args.User);
    }

    protected virtual void TellMismatched(Entity<GunPlatformComponent> ent, EntityUid user) { }

    private void OnRefresh(Entity<GunPlatformComponent> ent, ref GunRefreshModifiersEvent args)
    {
        ReadStock(ent);

        var rate = GunPlatformMath.Total(ent.Comp, Protos, BallisticStat.FireRate);
        var spread = GunPlatformMath.Total(ent.Comp, Protos, BallisticStat.Spread) *
                     (FittedMagazine(ent, out _)?.Spread ?? 1f);
        var recoil = GunPlatformMath.Total(ent.Comp, Protos, BallisticStat.Recoil);
        var range = GunPlatformMath.Total(ent.Comp, Protos, BallisticStat.Range);

        args.FireRate = MathF.Max(0.1f, ent.Comp.StockFireRate * rate);
        args.MinAngle = ent.Comp.StockMinAngle * spread;
        args.MaxAngle = ent.Comp.StockMaxAngle * spread;
        // In two hands the parts multiply what is left after the second hand has steadied it. That bonus is a fixed amount
        // taken off later, so a tight barrel used to end up below zero, which shot wider than a bad one (2026-12-29).
        if (TryComp<GunWieldBonusComponent>(ent, out var bonus) && TryComp<WieldableComponent>(ent, out var wield) && wield.Wielded)
        {
            args.MinAngle = GunPlatformMath.Held(ent.Comp.StockMinAngle, bonus.MinAngle, spread) - bonus.MinAngle;
            args.MaxAngle = GunPlatformMath.Held(ent.Comp.StockMaxAngle, bonus.MaxAngle, spread) - bonus.MaxAngle;
        }
        args.AngleIncrease = ent.Comp.StockAngleIncrease * recoil;
        args.AngleDecay = ent.Comp.StockAngleDecay / MathF.Max(0.1f, recoil);
        args.CameraRecoilScalar *= recoil;

        if (Part(ent.Comp, BallisticPartSlot.Chamber)?.Gunshot is { } gunshot)
            args.SoundGunshot = gunshot;

        if (ent.Comp.StockVelocity > 0f)
            args.ProjectileSpeed = ent.Comp.StockVelocity * range;
    }

    /// <summary>Where the pictures of the gun as it is built are, without the ending.</summary>
    protected static string PicturePath(GunPlatformComponent platform)
        => "_ReclamationProject/Objects/Weapons/Guns/Platforms/" + (GunPlatformMath.Resolve(platform).Folder ?? platform.Platform);

    /// <summary>Puts the right look, name and held sprite on the gun.</summary>
    public void Refresh(Entity<GunPlatformComponent> ent)
    {
        var look = GunPlatformMath.Resolve(ent.Comp);
        ent.Comp.Look = look.State;
        Dirty(ent);

        RefreshPicture(ent);

        var wielded = TryComp<WieldableComponent>(ent, out var w) && w.Wielded;
        _item.SetHeldPrefix(ent, wielded ? $"{look.State}-wielded" : look.State);
        _clothing.SetEquippedPrefix(ent, look.State);
        // The server sends which worn pictures to use, so it has to be the one to change them.
        _clothing.SetSprite(ent, $"{PicturePath(ent.Comp)}_equipped.rsi");

        if (look.Description != null)
            _meta.SetEntityDescription(ent, Loc.GetString(look.Description));

        if (TryComp<GunComponent>(ent, out var gun))
            RefreshGun(ent, gun);

        RefreshFeed(ent);
        RefreshStock(ent);
        RefreshScope(ent, look);

        var capacity = GunPlatformMath.Total(ent.Comp, Protos, BallisticStat.Capacity);
        if (ent.Comp.StockCapacity > 0 && TryComp<BallisticAmmoProviderComponent>(ent, out var ballistic))
            ballistic.Capacity = Math.Max(1, (int) MathF.Round(ent.Comp.StockCapacity * capacity));
    }

    /// <summary>
    /// Draws the gun as it is now: its look, the magazine that is really in it, and no butt of
    /// its own when there is a stock in the stock slot.
    /// </summary>
    protected void RefreshPicture(Entity<GunPlatformComponent> ent)
    {
        var stocked = Containers.TryGetContainer(ent, GunAttachmentsSystem.StockSlotId, out var stock) &&
                      stock.ContainedEntities.Count > 0;
        _appearance.SetData(ent, GunPlatformVisuals.State, stocked ? $"{ent.Comp.Look}-cut" : ent.Comp.Look);

        var look = GunPlatformMath.Resolve(ent.Comp);
        var name = look.Name;
        if (stocked && Prototype(stock!.ContainedEntities[0])?.ID is { } id && look.StockNames.TryGetValue(id, out var other))
            name = other;
        _meta.SetEntityName(ent, Loc.GetString(name));

        var kind = FittedMagazine(ent, out var magazine)?.Kind ?? MagazineKind(magazine);
        _appearance.SetData(ent, GunPlatformVisuals.Magazine, kind == null ? "none" : kind + look.MagazineSuffix);
    }

    /// <summary>Which picture an ordinary magazine uses.</summary>
    protected virtual string? MagazineKind(EntityUid? magazine) => magazine == null ? null : "762-30";

    /// <summary>Lets the gun zoom while there is a scope on it.</summary>
    protected virtual void RefreshScope(Entity<GunPlatformComponent> ent, GunPlatformLook look) { }

    /// <summary>A scope on the side rail hangs over the top of the gun, so there is no room for a small sight as well.</summary>
    private void OnSlotInsert(Entity<GunPlatformComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (args.Slot.ID == GunAttachmentsSystem.HoloSlotId && ent.Comp.Fitted.ContainsKey(BallisticPartSlot.Optic))
            args.Cancelled = true;
        if (args.Slot.ID == GunAttachmentsSystem.MuzzleSlotId && GunPlatformMath.Resolve(ent.Comp).NoMuzzle)
            args.Cancelled = true;
    }

    protected abstract void RefreshGun(EntityUid uid, GunComponent gun);

    private void OnWielded(Entity<GunPlatformComponent> ent, ref ItemWieldedEvent args)
        => _item.SetHeldPrefix(ent, $"{ent.Comp.Look}-wielded");

    private void OnUnwielded(Entity<GunPlatformComponent> ent, ref ItemUnwieldedEvent args)
        => _item.SetHeldPrefix(ent, ent.Comp.Look);

    private void OnExamined(Entity<GunPlatformComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using var group = args.PushGroup(nameof(GunPlatformComponent));

        if (ent.Comp.Fitted.Count == 0)
        {
            args.PushMarkup(Loc.GetString("gun-platform-bare"));
            return;
        }

        if (Mismatched(ent.Comp))
            args.PushMarkup(Loc.GetString("gun-platform-mismatched"), 1);

        foreach (var (slot, fitted) in ent.Comp.Fitted)
        {
            if (!Protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part))
                continue;

            args.PushMarkup(Loc.GetString("gun-platform-fitted",
                ("slot", Loc.GetString($"gun-platform-slot-{slot.ToString().ToLowerInvariant()}")),
                ("part", Loc.GetString(part.Name)),
                ("grade", Loc.GetString($"gun-platform-grade-{fitted.Grade.ToString().ToLowerInvariant()}"))));

            if (part.EffectText != null)
                args.PushMarkup(Loc.GetString(part.EffectText));
        }
    }
}
