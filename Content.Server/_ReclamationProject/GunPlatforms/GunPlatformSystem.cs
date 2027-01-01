// #Reclamation Project - fitting parts to a receiver, and what they do once fitted.
using Content.Server.Popups;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared._Misfits.Scope;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Tag;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Linq;

namespace Content.Server._ReclamationProject.GunPlatforms;

public sealed class GunPlatformSystem : SharedGunPlatformSystem
{
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    [Dependency] private readonly SharedItemSystem _items = default!;

    private const string ChamberSlot = "gun_chamber";

    /// <summary>Guns whose own stock has to be checked, once whatever moved it has finished.</summary>
    private readonly HashSet<EntityUid> _restock = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunPlatformComponent, InteractUsingEvent>(OnInteractUsing, before: new[] { typeof(ItemSlotsSystem) });
        SubscribeLocalEvent<GunPlatformComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<GunPlatformComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<GunPlatformComponent, GunPlatformFitDoAfterEvent>(OnFitFinished);
        SubscribeLocalEvent<GunPlatformComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<GunPlatformComponent, AmmoShotEvent>(OnShot);
        SubscribeLocalEvent<GunPlatformComponent, GunStockFoldedEvent>(OnFolded);
    }

    protected override void RefreshGun(EntityUid uid, GunComponent gun)
        => _gun.RefreshModifiers((uid, gun));

    /// <summary>Remembers what magazines the receiver took before any feed went on it.</summary>
    protected override void ReadStockFeed(Entity<GunPlatformComponent> ent)
    {
        if (ent.Comp.StockMagTags != null ||
            !_slots.TryGetSlot(ent, MagazineSlot, out var magSlot) ||
            magSlot.Whitelist?.Tags == null)
            return;

        ent.Comp.StockMagTags = new List<string>();
        foreach (var tag in magSlot.Whitelist.Tags)
            ent.Comp.StockMagTags.Add(tag.Id);

        if (_slots.TryGetSlot(ent, ChamberSlot, out var chamber) && chamber.Whitelist?.Tags != null)
            ent.Comp.StockChamberTags = chamber.Whitelist.Tags.Select(tag => tag.Id).ToList();
    }

    /// <summary>Lets the magazine slot take whatever the fitted feed takes, on top of what it always took.</summary>
    protected override void RefreshFeed(Entity<GunPlatformComponent> ent)
    {
        if (ent.Comp.StockMagTags == null ||
            !_slots.TryGetSlot(ent, MagazineSlot, out var magSlot) ||
            magSlot.Whitelist == null)
            return;

        // A chamber cut for another round changes everything that goes in the gun.
        var chamber = Part(ent.Comp, BallisticPartSlot.Chamber);
        var other = chamber?.Cartridge != null;

        var tags = new List<ProtoId<TagPrototype>>();
        foreach (var tag in other ? chamber!.Magazines : ent.Comp.StockMagTags)
            tags.Add(tag);

        foreach (var fitted in ent.Comp.Fitted.Values)
        {
            if (!other && Protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part) && part.MagazineTag != null)
                tags.Add(part.MagazineTag);
        }

        magSlot.Whitelist.Tags = tags;

        if (ent.Comp.StockChamberTags != null && _slots.TryGetSlot(ent, ChamberSlot, out var chamberSlot) &&
            chamberSlot.Whitelist != null)
        {
            chamberSlot.Whitelist.Tags = (other ? new List<string> { chamber!.Cartridge! } : ent.Comp.StockChamberTags)
                .Select(tag => new ProtoId<TagPrototype>(tag)).ToList();
            DropMisfit(ent, ChamberSlot, chamberSlot.Whitelist.Tags);
        }
        DropMisfit(ent, MagazineSlot, tags);
        if (GunPlatformMath.Resolve(ent.Comp).NoMuzzle)
            DropMisfit(ent, GunAttachmentsSystem.MuzzleSlotId, new List<ProtoId<TagPrototype>>());

        if (TryComp<ItemSlotsComponent>(ent, out var slots))
            Dirty(ent, slots);
        if (TryComp<GunComponent>(ent, out var gun))
            _gun.SetFireModes((ent, gun), chamber?.FireModes ?? ent.Comp.StockModes);
    }

    /// <summary>What was loaded before may not go in this gun any more, so it falls out.</summary>
    private void DropMisfit(EntityUid gun, string slot, List<ProtoId<TagPrototype>> tags)
    {
        if (!Containers.TryGetContainer(gun, slot, out var container))
            return;
        foreach (var item in container.ContainedEntities.ToArray())
        {
            if (!_tags.HasAnyTag(item, tags))
                Containers.Remove(item, container, force: true);
        }
    }

    protected override void TellMismatched(Entity<GunPlatformComponent> ent, EntityUid user)
    {
        if (_timing.CurTime < ent.Comp.NextRefusal)
            return;
        ent.Comp.NextRefusal = _timing.CurTime + TimeSpan.FromSeconds(2);
        _popup.PopupEntity(Loc.GetString("gun-platform-mismatched"), ent, user);
    }

    /// <summary>A heavier barrel and a tighter chamber put more behind each round.</summary>
    private void OnShot(Entity<GunPlatformComponent> ent, ref AmmoShotEvent args)
    {
        var mult = GunPlatformMath.Damage(ent.Comp, Protos);
        if (MathF.Abs(mult - 1f) < 0.005f)
            return;

        foreach (var shot in args.FiredProjectiles)
        {
            if (TryComp<ProjectileComponent>(shot, out var projectile))
                projectile.Damage *= mult;
        }
    }

    protected override void RefreshScope(Entity<GunPlatformComponent> ent, GunPlatformLook look)
    {
        if (ent.Comp.Scope.Count == 0)
            return;
        var scoped = look.Scoped || ent.Comp.Fitted.Values.Any(fitted => Protos.TryIndex(fitted.Part, out var part) && part.Scoped);
        if (scoped == HasComp<ScopeComponent>(ent))
            return;
        if (scoped)
            EntityManager.AddComponents(ent, ent.Comp.Scope);
        else
            EntityManager.RemoveComponents(ent, ent.Comp.Scope);
    }

    private bool SightFitted(EntityUid gun) => _slots.GetItemOrNull(gun, GunAttachmentsSystem.HoloSlotId) != null;

    protected override void RefreshStock(Entity<GunPlatformComponent> ent) => _restock.Add(ent);

    private void OnFolded(Entity<GunPlatformComponent> ent, ref GunStockFoldedEvent args) => _restock.Add(ent);

    /// <summary>
    /// A short build comes with a folding stock. It goes in when the slot is empty, and it is
    /// gone when another stock or another barrel goes on, so there is never a spare one.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_restock.Count == 0)
            return;
        var guns = _restock.ToArray();
        _restock.Clear();
        foreach (var uid in guns)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<GunPlatformComponent>(uid, out var comp) ||
                !_slots.TryGetSlot(uid, GunAttachmentsSystem.StockSlotId, out var slot) || slot.ContainerSlot == null)
                continue;

            var look = GunPlatformMath.Resolve(comp);
            if (slot.Item is { } old && HasComp<GunBuiltInStockComponent>(old) && Prototype(old)?.ID != look.Stock?.Id)
                Containers.Remove(old, slot.ContainerSlot, force: true);
            if (slot.Item == null && look.Stock is { } stock)
                Containers.Insert(Spawn(stock, Transform(uid).Coordinates), slot.ContainerSlot);

            var folded = TryComp<GunAttachmentsComponent>(uid, out var attachments) && attachments.StockFolded;
            if (Prototype(uid) is { } prototype && prototype.TryGetComponent<ItemComponent>(out var item, EntityManager.ComponentFactory))
                _items.SetSize(uid, folded && look.FoldedSize is { } small ? small : item.Size);
        }
    }

    private void OnInserted(Entity<GunPlatformComponent> ent, ref EntInsertedIntoContainerMessage args)
        => OnSlotChanged(ent, args.Container.ID);

    private void OnRemoved(Entity<GunPlatformComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (HasComp<GunBuiltInStockComponent>(args.Entity))
            QueueDel(args.Entity);
        OnSlotChanged(ent, args.Container.ID);
    }

    private void OnSlotChanged(Entity<GunPlatformComponent> ent, string slot)
    {
        if (TerminatingOrDeleted(ent) || slot != MagazineSlot && slot != GunAttachmentsSystem.StockSlotId)
            return;
        // Before map init there is no look yet, and Refresh draws the whole gun then.
        if (ent.Comp.Look == string.Empty)
            return;
        RefreshPicture(ent);
        if (slot == GunAttachmentsSystem.StockSlotId)
            _restock.Add(ent);
        if (slot == MagazineSlot && TryComp<GunComponent>(ent, out var gun))
            RefreshGun(ent, gun);
    }

    /// <summary>The server's ordinary magazines, and which picture each one uses under an AK.</summary>
    private static readonly (string Tag, string Kind)[] MagazineKinds =
    {
        ("N14Magazine762Short", "762-20"), ("N14Magazine762Belt", "762-75"),
        ("N14MagazineSMG9mm", "9-30"), ("N14MagazineSMG9mmDrum", "9-71"),
        ("N14MagazineShotgun12", "12-20"),
        ("N14Magazine308RifleSnipers", "308-10"), ("N14Magazine308Rifle", "308-21"), ("N14Magazine308RifleLong", "308-40"),
    };

    protected override string? MagazineKind(EntityUid? magazine)
    {
        if (magazine is not { } item)
            return null;
        foreach (var (tag, kind) in MagazineKinds)
        {
            if (_tags.HasTag(item, tag))
                return kind;
        }
        return "762-30";
    }

    private void OnInteractUsing(Entity<GunPlatformComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!TryComp<BallisticPartComponent>(args.Used, out var loose))
        {
            if (ent.Comp.Fitted.ContainsKey(BallisticPartSlot.Optic) &&
                _slots.TryGetSlot(ent, GunAttachmentsSystem.HoloSlotId, out var sights) && sights.Whitelist?.Tags is { } fits && _tags.HasAnyTag(args.Used, fits))
            {
                args.Handled = true;
                _popup.PopupEntity(Loc.GetString("gun-platform-one-sight"), ent, args.User);
            }
            else if (GunPlatformMath.Resolve(ent.Comp).NoMuzzle && _slots.TryGetSlot(ent, GunAttachmentsSystem.MuzzleSlotId, out var muzzle) &&
                     muzzle.Whitelist?.Tags is { } ends && _tags.HasAnyTag(args.Used, ends))
            {
                args.Handled = true;
                _popup.PopupEntity(Loc.GetString("gun-platform-no-muzzle"), ent, args.User);
            }
            return;
        }

        if (!Protos.TryIndex<BallisticPartPrototype>(loose.Part, out var part))
            return;

        args.Handled = true;

        if (!part.Platforms.Contains(ent.Comp.Platform))
        {
            _popup.PopupEntity(Loc.GetString("gun-platform-wrong-platform"), ent, args.User);
            return;
        }

        if (ent.Comp.Fitted.ContainsKey(part.Slot))
        {
            _popup.PopupEntity(Loc.GetString("gun-platform-slot-taken",
                ("slot", Loc.GetString($"gun-platform-slot-{part.Slot.ToString().ToLowerInvariant()}"))), ent, args.User);
            return;
        }

        if (part.Slot == BallisticPartSlot.Optic && SightFitted(ent))
        {
            _popup.PopupEntity(Loc.GetString("gun-platform-one-sight"), ent, args.User);
            return;
        }

        // A barrel is pinned and pressed into the trunnion, and it has to be headspaced after.
        // No amount of patience does that with your hands in a field.
        if (part.BenchOnly)
        {
            _popup.PopupEntity(Loc.GetString("gun-platform-bench-only",
                ("part", Loc.GetString(part.Name))), ent, args.User);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, TimeSpan.FromSeconds(part.FitTime),
            new GunPlatformFitDoAfterEvent(), ent, ent, args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        _doAfter.TryStartDoAfter(doAfter);
        _popup.PopupEntity(Loc.GetString("gun-platform-fitting", ("part", Loc.GetString(part.Name))), ent, args.User);
    }

    private void OnFitFinished(Entity<GunPlatformComponent> ent, ref GunPlatformFitDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used == null)
            return;

        args.Handled = true;

        if (!TryComp<BallisticPartComponent>(args.Used.Value, out var loose) ||
            !Protos.TryIndex<BallisticPartPrototype>(loose.Part, out var part) ||
            ent.Comp.Fitted.ContainsKey(part.Slot) || part.Slot == BallisticPartSlot.Optic && SightFitted(ent))
            return;

        // Fitted by hand in the field, so it is never better than a rough fit.
        ent.Comp.Fitted[part.Slot] = new FittedBallisticPart
        {
            Part = loose.Part,
            Match = loose.Match,
            Grade = FitGrade.Rough,
        };

        QueueDel(args.Used.Value);
        Refresh(ent);
        _popup.PopupEntity(Loc.GetString("gun-platform-fitted-popup",
            ("part", Loc.GetString(part.Name)), ("gun", Name(ent))), ent, args.User);
    }

    private void OnGetVerbs(Entity<GunPlatformComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Fitted.Count == 0)
            return;

        var user = args.User;
        foreach (var (slot, fitted) in ent.Comp.Fitted)
        {
            if (!Protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part))
                continue;

            var taken = slot;
            var proto = part;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("gun-platform-take-off", ("part", Loc.GetString(proto.Name))),
                Category = VerbCategory.Interaction,
                Act = () => TakeOff(ent, taken, user),
            });
        }
    }

    /// <summary>Pulls a part back off. It comes off in one piece.</summary>
    public void TakeOff(Entity<GunPlatformComponent> ent, BallisticPartSlot slot, EntityUid user)
    {
        if (!ent.Comp.Fitted.TryGetValue(slot, out var fitted) ||
            !Protos.TryIndex<BallisticPartPrototype>(fitted.Part, out var part))
            return;

        ent.Comp.Fitted.Remove(slot);
        Refresh(ent);

        var dropped = Spawn(part.Item, Transform(ent).Coordinates);
        if (TryComp<BallisticPartComponent>(dropped, out var loose))
            loose.Match = fitted.Match;

        _popup.PopupEntity(Loc.GetString("gun-platform-taken-off", ("part", Loc.GetString(part.Name))), ent, user);
    }

    /// <summary>Fits a part if its place is free.</summary>
    public bool FitAt(Entity<GunPlatformComponent> ent, BallisticPartPrototype part, bool match, FitGrade grade)
    {
        if (!part.Platforms.Contains(ent.Comp.Platform) || ent.Comp.Fitted.ContainsKey(part.Slot))
            return false;

        SetPart(ent, part.Slot, new FittedBallisticPart { Part = part.ID, Match = match, Grade = grade });
        return true;
    }

    /// <summary>Fits a part at a bench, or takes one off with null. Returns the part that was there before.</summary>
    public FittedBallisticPart? SetPart(Entity<GunPlatformComponent> ent, BallisticPartSlot slot, FittedBallisticPart? part)
    {
        ent.Comp.Fitted.Remove(slot, out var old);
        if (part != null)
            ent.Comp.Fitted[slot] = part;
        Refresh(ent);
        return old;
    }
}
