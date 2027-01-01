// #Reclamation Project - the gunsmith bench: a gun goes in the clamp, parts and attachments go on, and loose ones wait in
// the drawer. Works the same way the energy weapon desk does, for guns that fire bullets (user, 2026-12-29).
using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.GunAttachments;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Access.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Destructible;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Content.Shared.Wieldable.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.GunPlatforms;

public sealed class GunsmithBenchSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly GunPlatformSystem _platforms = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private const string MagazineSlot = "gun_magazine";
    private const string BayonetTag = "CombatKnife";

    /// <summary>The gun's attachment slots, in the order the window lists them after the gun's own parts.</summary>
    private static readonly string[] ItemPlaces =
    {
        MagazineSlot, GunAttachmentsSystem.StockSlotId, GunAttachmentsSystem.BoltSlotId, GunAttachmentsSystem.MuzzleSlotId,
        GunAttachmentsSystem.HoloSlotId, GunAttachmentsSystem.GripSlotId, GunAttachmentsSystem.UnderSlotId,
        GunAttachmentsSystem.LaserSlotId, GunAttachmentsSystem.LightSlotId,
    };

    private static readonly BallisticPartSlot[] PartPlaces =
    {
        BallisticPartSlot.Barrel, BallisticPartSlot.Chamber, BallisticPartSlot.Action, BallisticPartSlot.Feed,
        BallisticPartSlot.Furniture, BallisticPartSlot.Stock, BallisticPartSlot.Optic,
    };

    /// <summary>Attachments that only go on energy guns. This bench is for guns that fire bullets.</summary>
    private const string EnergyOnlyTag = "ReclamationGunInstituteSight";

    /// <summary>Nobody presses and tightens a part faster than this, however good they are.</summary>
    private const float SecondsPerBolt = 0.7f;

    /// <summary>A fitting job somebody is in the middle of.</summary>
    private sealed class Job
    {
        public EntityUid User;
        public EntityUid Gun;
        public EntityUid Item;
        public BallisticPartPrototype Part = default!;
        public FitBoard Board = default!;
        public int Slips;
        public TimeSpan Started;
    }

    private readonly Dictionary<EntityUid, Job> _jobs = new();

    /// <summary>Benches whose window is out of date. Sent once a tick, after everything that changed has settled.</summary>
    private readonly HashSet<EntityUid> _changed = new();

    /// <summary>Everything in the game that carries each tag a gun slot asks for. Made the first time it is needed.</summary>
    private readonly Dictionary<string, List<EntityPrototype>> _byTag = new();

    /// <summary>Tags of everything that belongs in the drawer.</summary>
    private HashSet<ProtoId<TagPrototype>>? _partTags;

    private static readonly SoundSpecifier FitSound = new SoundPathSpecifier("/Audio/Items/ratchet.ogg");
    private static readonly SoundSpecifier RuinSound = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunsmithBenchComponent, InteractUsingEvent>(OnInteractUsing, before: new[] { typeof(ItemSlotsSystem) });
        SubscribeLocalEvent<GunsmithBenchComponent, EntInsertedIntoContainerMessage>((u, _, _) => _changed.Add(u));
        SubscribeLocalEvent<GunsmithBenchComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<GunsmithBenchComponent, ComponentShutdown>((u, _, _) => _jobs.Remove(u));
        SubscribeLocalEvent<GunsmithBenchComponent, DestructionEventArgs>(OnDestroyed);
        SubscribeLocalEvent<GunPlatformComponent, GunAttachmentChangedEvent>(OnAttachmentChanged);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ =>
        {
            _byTag.Clear();
            _partTags = null;
        });

        Subs.BuiEvents<GunsmithBenchComponent>(GunsmithBenchUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((u, c, _) => Update((u, c)));
            subs.Event<BoundUIClosedEvent>(OnClosed);
            subs.Event<GunsmithFitMessage>(OnFit);
            subs.Event<GunsmithRemoveMessage>(OnRemove);
            subs.Event<GunsmithTakePartMessage>(OnTakePart);
            subs.Event<GunsmithTakeAllMessage>(OnTakeAll);
            subs.Event<GunsmithEjectGunMessage>(OnEject);
            subs.Event<GunsmithFitSlipMessage>(OnSlip);
            subs.Event<GunsmithFitCancelMessage>(OnCancel);
            subs.Event<GunsmithFitFinishMessage>(OnFinish);
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_changed.Count == 0)
            return;

        var benches = _changed.ToArray();
        _changed.Clear();
        foreach (var uid in benches)
        {
            if (!TerminatingOrDeleted(uid) && TryComp<GunsmithBenchComponent>(uid, out var bench))
                Update((uid, bench));
        }
    }

    #region Helpers

    private Container Parts(Entity<GunsmithBenchComponent> bench) =>
        _containers.EnsureContainer<Container>(bench, bench.Comp.PartsContainerId);

    private Entity<GunPlatformComponent>? Gun(Entity<GunsmithBenchComponent> bench) =>
        _slots.TryGetSlot(bench, bench.Comp.GunSlotId, out var slot) && slot.Item is { } gun &&
        TryComp<GunPlatformComponent>(gun, out var platform) ? (gun, platform) : null;

    private int Intelligence(EntityUid user) =>
        _special.UsesSpecialStats(user) ? _special.GetEffective(user, SpecialStat.Intelligence) : 5;

    /// <summary>Whose bench it is, who was let in, and anyone clever enough to work it out.</summary>
    public bool MayFit(Entity<GunsmithBenchComponent> bench, EntityUid user) =>
        DirectorRace.Is(user, EntityManager) || _access.IsAllowed(user, bench) ||
        _factions.IsMemberOfAny(user, bench.Comp.Factions) || Intelligence(user) >= bench.Comp.SmartEnough;

    private bool CheckFit(Entity<GunsmithBenchComponent> bench, EntityUid user)
    {
        if (MayFit(bench, user))
            return true;

        _popup.PopupEntity(Loc.GetString("gunsmith-bench-not-smart"), bench, user);
        return false;
    }

    /// <summary>A really good gunsmith leaves a part with hardly any bad side at all.</summary>
    private bool CanTune(Entity<GunsmithBenchComponent> bench, EntityUid user) =>
        DirectorRace.Is(user, EntityManager) || Intelligence(user) >= bench.Comp.TunedAt;

    /// <summary>The part somebody is pressing in stays put, and so does the gun.</summary>
    private bool CheckNotBusy(EntityUid bench, EntityUid user)
    {
        if (!_jobs.ContainsKey(bench))
            return true;

        _popup.PopupEntity(Loc.GetString("gunsmith-bench-busy"), bench, user);
        return false;
    }

    private bool TagsOf(EntityPrototype prototype, out HashSet<ProtoId<TagPrototype>> tags)
    {
        tags = prototype.TryGetComponent<TagComponent>(out var comp, _factory) ? comp.Tags : new();
        return tags.Count > 0;
    }

    /// <summary>What a bench takes in its drawer: gun parts, attachments for bullet guns, and platform guns' magazines.</summary>
    public bool IsPart(EntityUid item)
    {
        if (HasComp<BallisticPartComponent>(item))
            return true;
        if (!TryComp<TagComponent>(item, out var tags) || _tags.HasTag(tags, EnergyOnlyTag) || HasComp<GunBuiltInStockComponent>(item))
            return false;
        // Any knife can go on a rifle by hand, but only the bayonet is a gun part.
        return _tags.HasAnyTag(tags, PartTags()) || _tags.HasTag(tags, BayonetTag) && HasComp<GunAttachmentVisualComponent>(item);
    }

    /// <summary>The magazine slot a gun is made with.</summary>
    private ItemSlot? MagazineSlotOf(EntityPrototype gun)
    {
        if (gun.TryGetComponent<ItemSlotsComponent>(out var slots, _factory))
        {
            foreach (var (id, slot) in slots.Slots)
            {
                if (id == MagazineSlot)
                    return slot;
            }
        }

        return null;
    }

    private HashSet<ProtoId<TagPrototype>> PartTags()
    {
        if (_partTags != null)
            return _partTags;

        _partTags = new HashSet<ProtoId<TagPrototype>>
        {
            "ReclamationGunBolt", "ReclamationGunMuzzleDevice", "ReclamationGunSuppressor", "ReclamationGunUnderbarrel", "ReclamationGunGrip",
            "ReclamationGunBipod", "ReclamationGunScope", "ReclamationGunHoloSight", "ReclamationGunLaserSight",
            "ReclamationGunLight", "ReclamationGunFoldingStock", "ReclamationGunStock", "RPGunStockAK",
        };
        foreach (var prototype in _prototypes.EnumeratePrototypes<EntityPrototype>())
        {
            if (!prototype.Abstract && prototype.HasComp<GunPlatformComponent>(_factory) && MagazineSlotOf(prototype)?.Whitelist?.Tags is { } tags)
                _partTags.UnionWith(tags);
        }

        foreach (var part in _prototypes.EnumeratePrototypes<BallisticPartPrototype>())
        {
            _partTags.UnionWith(part.Magazines.Select(m => new ProtoId<TagPrototype>(m)));
            if (part.MagazineTag != null)
                _partTags.Add(part.MagazineTag);
        }

        return _partTags;
    }

    /// <summary>Everything in the game that would go in a slot with this whitelist.</summary>
    private List<EntProtoId> Options(EntityWhitelist? whitelist)
    {
        if (whitelist?.Tags is not { } tags)
            return new List<EntProtoId>();

        if (_byTag.Count == 0)
        {
            foreach (var prototype in _prototypes.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || prototype.HideSpawnMenu || !prototype.HasComp<ItemComponent>(_factory) || !TagsOf(prototype, out var own))
                    continue;

                foreach (var tag in own)
                {
                    if (tag == BayonetTag && !prototype.HasComp<GunAttachmentVisualComponent>(_factory))
                        continue;
                    if (!_byTag.TryGetValue(tag, out var list))
                        _byTag[tag] = list = new List<EntityPrototype>();
                    list.Add(prototype);
                }
            }
        }

        return tags.Where(t => t != EnergyOnlyTag).SelectMany(t => _byTag.GetValueOrDefault(t) ?? new())
            .DistinctBy(p => p.ID).OrderBy(p => p.Name).Select(p => new EntProtoId(p.ID)).ToList();
    }

    /// <summary>What a loose thing is listed as: the part's own item, or whatever it was spawned from.</summary>
    private (EntProtoId Item, bool Match)? Kind(EntityUid item)
    {
        if (TryComp<BallisticPartComponent>(item, out var part) && _prototypes.TryIndex(part.Part, out var proto))
            return (proto.Item, part.Match);
        return Prototype(item) is { } prototype ? (prototype.ID, false) : null;
    }

    private int Rounds(EntityUid item)
    {
        var ev = new GetAmmoCountEvent();
        RaiseLocalEvent(item, ref ev);
        return ev.Count;
    }

    /// <summary>One loose thing of a kind. The fullest, if it is a magazine.</summary>
    private EntityUid? FindLoose(Entity<GunsmithBenchComponent> bench, EntProtoId item, bool match) =>
        Parts(bench).ContainedEntities.Where(e => Kind(e) == (item, match)).OrderByDescending(Rounds).Select(e => (EntityUid?) e).FirstOrDefault();

    /// <summary>Which of the gun's slots a loose thing goes in.</summary>
    private string? PlaceFor(Entity<GunPlatformComponent> gun, EntityUid item)
    {
        if (TryComp<BallisticPartComponent>(item, out var loose))
            return _prototypes.TryIndex(loose.Part, out var part) && part.Platforms.Contains(gun.Comp.Platform) ? part.Slot.ToString() : null;

        foreach (var id in ItemPlaces)
        {
            if (_slots.TryGetSlot(gun, id, out var slot) && slot.Whitelist != null && _whitelist.IsWhitelistPass(slot.Whitelist, item))
                return id;
        }

        return null;
    }

    /// <summary>Puts something in the drawer, or on the floor if the drawer is full. A clogged suppressor is cleaned on the way.</summary>
    private bool Store(Entity<GunsmithBenchComponent> bench, EntityUid item)
    {
        Clean(item);
        return Parts(bench).Count < bench.Comp.MaxParts && _containers.Insert(item, Parts(bench));
    }

    private bool Clean(EntityUid item)
    {
        if (!TryComp<GunFoulingSuppressorComponent>(item, out var suppressor) || suppressor.RoundsFired == 0)
            return false;

        suppressor.RoundsFired = 0;
        Dirty(item, suppressor);
        return true;
    }

    #endregion

    #region Putting things in

    private void OnInteractUsing(Entity<GunsmithBenchComponent> bench, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (!IsPart(args.Used))
        {
            TipIn(bench, ref args);
            return;
        }

        args.Handled = true;
        // A clogged suppressor is stripped and handed straight back.
        if (TryComp<GunFoulingSuppressorComponent>(args.Used, out var suppressor) && suppressor.RoundsFired > 0)
        {
            if (!CheckFit(bench, args.User) || !Clean(args.Used))
                return;
            _audio.PlayPvs(FitSound, bench);
            _popup.PopupEntity(Loc.GetString("gun-attachment-suppressor-stripped"), bench, args.User);
            return;
        }

        if (Parts(bench).Count >= bench.Comp.MaxParts)
        {
            _popup.PopupEntity(Loc.GetString("gunsmith-bench-full"), bench, args.User);
            return;
        }

        if (_hands.TryDropIntoContainer(args.User, args.Used, Parts(bench)))
            _popup.PopupEntity(Loc.GetString("gunsmith-bench-part-stored"), bench, args.User);
    }

    /// <summary>A box or bag with parts in it: they all go in the drawer.</summary>
    private void TipIn(Entity<GunsmithBenchComponent> bench, ref InteractUsingEvent args)
    {
        if (!TryComp<StorageComponent>(args.Used, out var storage))
            return;

        var inside = storage.Container.ContainedEntities.Where(IsPart).ToList();
        if (inside.Count == 0)
            return;

        args.Handled = true;
        var moved = inside.Count(item => Parts(bench).Count < bench.Comp.MaxParts && _containers.Insert(item, Parts(bench)));
        _popup.PopupEntity(moved == 0
            ? Loc.GetString("gunsmith-bench-full")
            : Loc.GetString("gunsmith-bench-parts-stored", ("count", moved)), bench, args.User);
    }

    private void OnRemoved(Entity<GunsmithBenchComponent> bench, ref EntRemovedFromContainerMessage args)
    {
        if (TerminatingOrDeleted(bench))
            return;

        if (_jobs.TryGetValue(bench, out var job) && args.Entity == job.Gun)
            _jobs.Remove(bench);
        _changed.Add(bench);
    }

    private void OnAttachmentChanged(Entity<GunPlatformComponent> gun, ref GunAttachmentChangedEvent args)
    {
        if (HasComp<GunsmithBenchComponent>(Transform(gun).ParentUid))
            _changed.Add(Transform(gun).ParentUid);
    }

    private void OnDestroyed(Entity<GunsmithBenchComponent> bench, ref DestructionEventArgs args) => _containers.EmptyContainer(Parts(bench), true);

    #endregion

    #region Buttons

    private void OnFit(Entity<GunsmithBenchComponent> bench, ref GunsmithFitMessage args)
    {
        var user = args.Actor;
        if (!CheckFit(bench, user) || Gun(bench) is not { } gun)
            return;

        if (_jobs.TryGetValue(bench, out var busy) && busy.User != user)
        {
            _popup.PopupEntity(Loc.GetString("gunsmith-bench-busy"), bench, user);
            return;
        }

        if (FindLoose(bench, args.Item, args.Match) is not { } item || PlaceFor(gun, item) is not { } place)
            return;

        _jobs.Remove(bench);
        if (!TryComp<BallisticPartComponent>(item, out var loose))
        {
            FitItem(bench, gun, item, place, user);
            return;
        }

        var part = _prototypes.Index(loose.Part);
        if (!part.BenchOnly)
        {
            FitPart(bench, gun, item, part, CanTune(bench, user) ? FitGrade.Tuned : FitGrade.Fitted, user);
            return;
        }

        // A barrel or a chamber is pressed in and tightened down. That is the job. Hand it over.
        var board = FitBoard.Make(part.Slot, Intelligence(user), _random, CanTune(bench, user));
        _jobs[bench] = new Job { User = user, Gun = gun, Item = item, Part = part, Board = board, Started = _timing.CurTime };
        _ui.ServerSendUiMessage(bench.Owner, GunsmithBenchUiKey.Key, new GunsmithFitStartMessage(part.ID, board), user);
    }

    /// <summary>A part of the gun itself. The old one goes in the drawer, and so does a magazine that no longer fits.</summary>
    private void FitPart(Entity<GunsmithBenchComponent> bench, Entity<GunPlatformComponent> gun, EntityUid item, BallisticPartPrototype part, FitGrade grade, EntityUid user)
    {
        var match = Comp<BallisticPartComponent>(item).Match;
        Del(item);
        // A scope and a small sight want the same place, so one goes in the drawer for the other.
        if (part.Slot == BallisticPartSlot.Optic)
            TakeOut(bench, gun, GunAttachmentsSystem.HoloSlotId);
        SetPart(bench, gun, part.Slot, new FittedBallisticPart { Part = part.ID, Match = match, Grade = grade });
        _audio.PlayPvs(FitSound, bench);
        _log.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(user):player} fitted {part.ID} ({grade}) to {ToPrettyString(gun):gun}");
    }

    private void SetPart(Entity<GunsmithBenchComponent> bench, Entity<GunPlatformComponent> gun, BallisticPartSlot slot, FittedBallisticPart? part)
    {
        var magazine = _slots.TryGetSlot(gun, MagazineSlot, out var magazines) ? magazines.Item : null;
        if (_platforms.SetPart(gun, slot, part) is { } old && _prototypes.TryIndex(old.Part, out var proto))
        {
            var item = Spawn(proto.Item, Transform(bench).Coordinates);
            if (TryComp<BallisticPartComponent>(item, out var loose))
                loose.Match = old.Match;
            Store(bench, item);
        }

        if (magazine is { } mag && magazines?.Item != mag)
            Store(bench, mag);
        _changed.Add(bench);
    }

    /// <summary>An attachment or a magazine: it goes in its slot, and whatever was there goes in the drawer.</summary>
    private void FitItem(Entity<GunsmithBenchComponent> bench, Entity<GunPlatformComponent> gun, EntityUid item, string place, EntityUid user)
    {
        // There is one rail under the barrel, so a grip and a launcher take each other's place.
        if (place == GunAttachmentsSystem.GripSlotId)
            TakeOut(bench, gun, GunAttachmentsSystem.UnderSlotId);
        else if (place == GunAttachmentsSystem.UnderSlotId)
            TakeOut(bench, gun, GunAttachmentsSystem.GripSlotId);
        else if (place == GunAttachmentsSystem.HoloSlotId && gun.Comp.Fitted.ContainsKey(BallisticPartSlot.Optic))
            SetPart(bench, gun, BallisticPartSlot.Optic, null);
        TakeOut(bench, gun, place);

        if (!_slots.TryInsert(gun, place, item, null))
            return;

        _audio.PlayPvs(FitSound, bench);
        _log.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(user):player} fitted {ToPrettyString(item):part} to {ToPrettyString(gun):gun}");
        _changed.Add(bench);
    }

    private void TakeOut(Entity<GunsmithBenchComponent> bench, EntityUid gun, string place)
    {
        // The stock a short build comes with is part of the gun: it is gone when it comes off.
        if (_slots.TryEject(gun, place, null, out var old) && !HasComp<GunBuiltInStockComponent>(old))
            Store(bench, old.Value);
    }

    private void OnRemove(Entity<GunsmithBenchComponent> bench, ref GunsmithRemoveMessage args)
    {
        if (!CheckFit(bench, args.Actor) || Gun(bench) is not { } gun || !CheckNotBusy(bench, args.Actor))
            return;

        if (Enum.TryParse<BallisticPartSlot>(args.Place, out var slot) && gun.Comp.Fitted.ContainsKey(slot))
            SetPart(bench, gun, slot, null);
        else if (ItemPlaces.Contains(args.Place) && _slots.TryGetSlot(gun, args.Place, out var from) && from.Item is { } item && !HasComp<GunBuiltInStockComponent>(item))
            TakeOut(bench, gun, args.Place);
        else
            return;

        _audio.PlayPvs(FitSound, bench);
        _changed.Add(bench);
    }

    private void OnTakePart(Entity<GunsmithBenchComponent> bench, ref GunsmithTakePartMessage args)
    {
        if (CheckNotBusy(bench, args.Actor) && FindLoose(bench, args.Item, args.Match) is { } loose && _containers.Remove(loose, Parts(bench)))
            _hands.PickupOrDrop(args.Actor, loose);
    }

    private void OnTakeAll(Entity<GunsmithBenchComponent> bench, ref GunsmithTakeAllMessage args)
    {
        if (CheckNotBusy(bench, args.Actor))
            _containers.EmptyContainer(Parts(bench), true, Transform(args.Actor).Coordinates);
    }

    private void OnEject(Entity<GunsmithBenchComponent> bench, ref GunsmithEjectGunMessage args)
    {
        if (_slots.TryGetSlot(bench, bench.Comp.GunSlotId, out var slot))
            _slots.TryEjectToHands(bench, slot, args.Actor);
    }

    #endregion

    #region The job

    /// <summary>The job somebody is doing at this bench, if anyone is.</summary>
    public FitBoard? JobBoard(EntityUid bench) => _jobs.GetValueOrDefault(bench)?.Board;

    private bool TryGetJob(EntityUid bench, EntityUid user, out Job job) => _jobs.TryGetValue(bench, out job!) && job.User == user;

    private void OnClosed(Entity<GunsmithBenchComponent> bench, ref BoundUIClosedEvent args)
    {
        if (TryGetJob(bench, args.Actor, out _))
            _jobs.Remove(bench);
    }

    private void OnCancel(Entity<GunsmithBenchComponent> bench, ref GunsmithFitCancelMessage args)
    {
        if (TryGetJob(bench, args.Actor, out _))
            _jobs.Remove(bench);
    }

    /// <summary>Three slips and the part is ruined. The gun is fine.</summary>
    private void OnSlip(Entity<GunsmithBenchComponent> bench, ref GunsmithFitSlipMessage args)
    {
        if (!TryGetJob(bench, args.Actor, out var job) || ++job.Slips < FitBoard.MaxSlips)
            return;

        _jobs.Remove(bench);
        if (Parts(bench).Contains(job.Item))
            Del(job.Item);
        _audio.PlayPvs(RuinSound, bench);
        _ui.ServerSendUiMessage(bench.Owner, GunsmithBenchUiKey.Key, new GunsmithFitResultMessage(0, null), args.Actor);
        _changed.Add(bench);
    }

    private void OnFinish(Entity<GunsmithBenchComponent> bench, ref GunsmithFitFinishMessage args)
    {
        if (!TryGetJob(bench, args.Actor, out var job))
            return;

        var board = job.Board;
        if (args.Bolts.Count != board.Bolts || args.Bolts.Any(x => !float.IsFinite(x) || x < 0f || board.Judge(x) == BoltTorque.Stretched) ||
            !float.IsFinite(args.Gauge) || board.Headspace > 0f && board.Call(args.Gauge) != GaugeCall.Go ||
            _timing.CurTime - job.Started < TimeSpan.FromSeconds(board.Bolts * SecondsPerBolt))
            return;

        _jobs.Remove(bench);
        if (Gun(bench) is not { } gun || gun.Owner != job.Gun || !Parts(bench).Contains(job.Item))
            return;

        var score = board.Score(args.Bolts, args.Gauge, job.Slips);
        var grade = FitBoard.Grade(score);
        FitPart(bench, gun, job.Item, job.Part, grade, args.Actor);
        _ui.ServerSendUiMessage(bench.Owner, GunsmithBenchUiKey.Key, new GunsmithFitResultMessage(score, grade), args.Actor);
    }

    #endregion

    #region The window

    /// <summary>Sends the window everything it shows: the gun, its places, the drawer, and the numbers.</summary>
    private void Update(Entity<GunsmithBenchComponent> bench)
    {
        if (_ui.IsUiOpen(bench.Owner, GunsmithBenchUiKey.Key))
            _ui.SetUiState(bench.Owner, GunsmithBenchUiKey.Key, BuildState(bench));
    }

    public GunsmithBenchState BuildState(Entity<GunsmithBenchComponent> bench)
    {
        var state = new GunsmithBenchState { MaxParts = bench.Comp.MaxParts };
        var gun = Gun(bench);
        if (gun is { } g)
        {
            state.Gun = GetNetEntity(g);
            state.Mismatched = _platforms.Mismatched(g);
            state.Now = Numbers(g);
            state.Stock = StockNumbers(g);
            AddPlaces(state.Places, g);
        }

        foreach (var kind in Parts(bench).ContainedEntities.Where(e => Kind(e) != null).GroupBy(e => Kind(e)!.Value))
        {
            state.Loose.Add(new GunsmithLoose
            {
                Item = kind.Key.Item,
                Match = kind.Key.Match,
                Count = kind.Count(),
                Place = gun is { } fits ? PlaceFor(fits, kind.First()) : null,
            });
        }

        return state;
    }

    private void AddPlaces(List<GunsmithPlace> places, Entity<GunPlatformComponent> gun)
    {
        foreach (var slot in PartPlaces)
        {
            var options = _prototypes.EnumeratePrototypes<BallisticPartPrototype>()
                .Where(p => p.Slot == slot && p.Platforms.Contains(gun.Comp.Platform)).OrderBy(p => Loc.GetString(p.Name)).ToList();
            if (options.Count == 0)
                continue;

            var place = new GunsmithPlace { Id = slot.ToString(), Options = options.Select(p => p.Item).ToList() };
            if (gun.Comp.Fitted.TryGetValue(slot, out var fitted) && _prototypes.TryIndex(fitted.Part, out var part))
            {
                place.Fitted = part.Item;
                place.Match = fitted.Match;
                place.Grade = fitted.Grade;
            }

            places.Add(place);
        }

        foreach (var id in ItemPlaces)
        {
            if (!_slots.TryGetSlot(gun, id, out var slot) || slot.Whitelist == null)
                continue;

            places.Add(new GunsmithPlace
            {
                Id = id,
                Fitted = slot.Item is { } item && Prototype(item) is { } prototype ? prototype.ID : null,
                BuiltIn = HasComp<GunBuiltInStockComponent>(slot.Item),
                Options = Options(slot.Whitelist),
            });
        }
    }

    /// <summary>
    /// The gun as it is now. In the vice nobody is holding it, so what it does in two hands is worked out the way
    /// the gun itself does when it is held, and a magnified scope is only a help when it is aimed.
    /// </summary>
    private GunsmithNumbers Numbers(Entity<GunPlatformComponent> gun)
    {
        if (!TryComp<GunComponent>(gun, out var comp))
            return default;

        var platform = gun.Comp;
        var magazine = _slots.TryGetSlot(gun, MagazineSlot, out var slot) ? slot.Item : null;
        var spread = GunPlatformMath.Total(platform, _prototypes, BallisticStat.Spread) *
                     (TryComp<PlatformMagazineComponent>(magazine, out var handling) ? handling.Spread : 1f);
        var bare = platform.StockMaxAngle.Degrees * spread;
        var attachments = bare > 0.001 ? comp.MaxAngleModified.Degrees / bare : 1;
        if (TryComp<GunAttachmentsComponent>(gun, out var slots) && TryComp<GunScopeComponent>(slots.HoloSlot.Item, out var scope))
            attachments *= scope.WieldedAccuracyMultiplier / scope.HipAccuracyMultiplier;
        var bonus = CompOrNull<GunWieldBonusComponent>(gun)?.MaxAngle ?? Angle.Zero;

        return new GunsmithNumbers(
            Damage(magazine, platform) * GunPlatformMath.Damage(platform, _prototypes),
            comp.FireRateModified,
            TryComp<BallisticAmmoProviderComponent>(magazine, out var ammo) ? ammo.Capacity : 0,
            (float) (GunPlatformMath.Held(platform.StockMaxAngle, bonus, spread).Degrees * attachments),
            (float) comp.MaxAngleModified.Degrees,
            comp.CameraRecoilScalar > 0f ? comp.CameraRecoilScalarModified / comp.CameraRecoilScalar : 1f,
            platform.StockVelocity > 0f ? comp.ProjectileSpeedModified / platform.StockVelocity : 1f,
            comp.FireRateModified >= GunPlatformMath.FastestRate(platform, _prototypes) - 0.001f);
    }

    /// <summary>The same gun with nothing fitted and the magazine it is sold with.</summary>
    private GunsmithNumbers StockNumbers(Entity<GunPlatformComponent> gun)
    {
        var platform = gun.Comp;
        var (damage, rounds) = (0f, 0);
        if (Prototype(gun) is { } prototype && MagazineSlotOf(prototype)?.StartingItem is { } start &&
            _prototypes.TryIndex<EntityPrototype>(start, out var magazine) && magazine.TryGetComponent<BallisticAmmoProviderComponent>(out var ammo, _factory))
        {
            rounds = ammo.Capacity;
            damage = CartridgeDamage(ammo.Proto) * platform.RoundDamage;
        }

        var held = TryComp<GunWieldBonusComponent>(gun, out var bonus) ? bonus.MaxAngle.Degrees : 0;
        return new GunsmithNumbers(damage, platform.StockFireRate, rounds,
            (float) Math.Max(0, platform.StockMaxAngle.Degrees + held), (float) platform.StockMaxAngle.Degrees, 1f, 1f);
    }

    /// <summary>What the next round does. Zero if there is nothing in the gun.</summary>
    private float Damage(EntityUid? magazine, GunPlatformComponent platform)
    {
        if (!TryComp<BallisticAmmoProviderComponent>(magazine, out var ammo))
            return 0f;
        if (ammo.Container.ContainedEntities.Count > 0 && TryComp<CartridgeAmmoComponent>(ammo.Container.ContainedEntities[^1], out var loaded))
            return ProjectileDamage(loaded.Prototype);
        return ammo.UnspawnedCount > 0 ? CartridgeDamage(ammo.Proto) : 0f;
    }

    private float CartridgeDamage(EntProtoId? cartridge) =>
        cartridge is { } id && _prototypes.TryIndex(id, out var prototype) && prototype.TryGetComponent<CartridgeAmmoComponent>(out var ammo, _factory)
            ? ProjectileDamage(ammo.Prototype)
            : 0f;

    /// <summary>All the pellets together, for a shell that throws more than one.</summary>
    private float ProjectileDamage(EntProtoId projectile)
    {
        if (!_prototypes.TryIndex(projectile, out var prototype) || !prototype.TryGetComponent<ProjectileComponent>(out var shot, _factory))
            return 0f;

        var pellets = prototype.TryGetComponent<ProjectileSpreadComponent>(out var spread, _factory) ? Math.Max(1, spread.Count) : 1;
        return (float) shot.Damage.GetTotal() * pellets;
    }

    #endregion
}
