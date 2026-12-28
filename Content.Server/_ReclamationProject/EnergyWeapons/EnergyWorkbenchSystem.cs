using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Lathe;
using Content.Server.Materials;
using Content.Server.Popups;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.ScribeResearch;
using Content.Shared.Access.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Destructible;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Content.Shared.NPC.Systems;
using Content.Shared.Research.Prototypes;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.EnergyWeapons;

/// <summary>
/// #Reclamation Project - the all-in-one energy weapon desk. Parts are made by its lathe and fitted
/// here. The client plays the soldering, this makes the board and checks what comes back.
/// </summary>
public sealed class EnergyWorkbenchSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly EnergyWeaponSystem _weapons = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly LatheSystem _lathe = default!;
    [Dependency] private readonly MaterialStorageSystem _materials = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private static readonly SoundSpecifier FitSound = new SoundPathSpecifier("/Audio/Items/ratchet.ogg");
    private static readonly SoundSpecifier RuinSound = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    /// <summary>Nobody can heat, fill and leave a joint faster than this.</summary>
    private const float SecondsPerJoint = 0.6f;

    private sealed class Job
    {
        public EntityUid User;
        public EntityUid Gun;
        public ProtoId<EnergyPartPrototype> Part;
        public bool Institute;
        public bool Plasma;
        public SolderBoard Board = default!;
        public TimeSpan Started;
        public int Burns;
    }

    private readonly Dictionary<EntityUid, Job> _jobs = new();
    private TimeSpan _nextArmCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<EnergyWorkbenchComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<EnergyWorkbenchComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<EnergyWorkbenchComponent, InteractUsingEvent>(OnInteractUsing, before: [typeof(ItemSlotsSystem), typeof(SharedMaterialStorageSystem)]);
        SubscribeLocalEvent<EnergyWorkbenchComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<EnergyWorkbenchComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<EnergyWorkbenchComponent, MaterialAmountChangedEvent>((uid, comp, _) => UpdateUi((uid, comp)));
        SubscribeLocalEvent<EnergyWorkbenchComponent, LatheFinishedEvent>(OnLatheFinished);
        SubscribeLocalEvent<EnergyWorkbenchComponent, FieldPlacementAttemptEvent>(OnFold);
        SubscribeLocalEvent<EnergyWorkbenchComponent, FieldModuleChangedFormEvent>(OnFolded);
        SubscribeLocalEvent<EnergyWorkbenchComponent, DestructionEventArgs>(OnDestroyed);

        Subs.BuiEvents<EnergyWorkbenchComponent>(EnergyWorkbenchUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((uid, comp, _) => UpdateUi((uid, comp)));
            subs.Event<BoundUIClosedEvent>(OnClosed);
            subs.Event<EnergyFitPartMessage>(OnFit);
            subs.Event<EnergyRemovePartMessage>(OnRemovePart);
            subs.Event<EnergyTakePartMessage>(OnTakePart);
            subs.Event<EnergyTakeAllPartsMessage>(OnTakeAll);
            subs.Event<EnergyMakePartMessage>(OnMake);
            subs.Event<EnergyOpenLatheMessage>(OnOpenLathe);
            subs.Event<EnergyEjectGunMessage>(OnEject);
            subs.Event<EnergySideMessage>(OnSide);
            subs.Event<EnergyScrapGunMessage>(OnScrap);
            subs.Event<EnergySolderBurnMessage>(OnBurn);
            subs.Event<EnergySolderCancelMessage>(OnCancel);
            subs.Event<EnergySolderFinishMessage>(OnFinish);
        });
    }

    private void OnInit(Entity<EnergyWorkbenchComponent> ent, ref ComponentInit args)
    {
        _slots.AddItemSlot(ent, EnergyWorkbenchComponent.GunSlotId, ent.Comp.GunSlot);
        _containers.EnsureContainer<Container>(ent, EnergyWorkbenchComponent.PartsContainerId);
    }

    private void OnShutdown(Entity<EnergyWorkbenchComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.Arm = null;
        _jobs.Remove(ent);
        _slots.RemoveItemSlot(ent, ent.Comp.GunSlot);
    }

    #region Helpers

    private Container Parts(EntityUid desk) => _containers.EnsureContainer<Container>(desk, EnergyWorkbenchComponent.PartsContainerId);

    private Entity<EnergyWeaponComponent>? Gun(Entity<EnergyWorkbenchComponent> desk) =>
        (desk.Comp.GunSlot.Item ?? (ArmIsHere(desk) ? desk.Comp.Arm : null)) is { } gun && TryComp<EnergyWeaponComponent>(gun, out var comp) ? (gun, comp) : null;

    /// <summary>The arm laser is still out, and its owner is still at the desk.</summary>
    private bool ArmIsHere(Entity<EnergyWorkbenchComponent> desk) =>
        desk.Comp.Arm is { } arm && !TerminatingOrDeleted(arm) && Transform(arm).ParentUid is var owner &&
        _hands.IsHolding(owner, arm) && _interaction.InRangeUnobstructed(owner, desk.Owner);

    private void LetGoOfArm(Entity<EnergyWorkbenchComponent> desk)
    {
        if (desk.Comp.Arm is not { } arm)
            return;

        desk.Comp.Arm = null;
        if (_jobs.TryGetValue(desk, out var job) && job.Gun == arm)
            _jobs.Remove(desk);
        UpdateUi(desk);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextArmCheck)
            return;

        _nextArmCheck = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        var query = EntityQueryEnumerator<EnergyWorkbenchComponent>();
        while (query.MoveNext(out var uid, out var desk))
        {
            if (desk.Arm != null && !ArmIsHere((uid, desk)))
                LetGoOfArm((uid, desk));
        }
    }

    private int Intelligence(EntityUid user) =>
        _special.UsesSpecialStats(user) ? _special.GetEffective(user, SpecialStat.Intelligence) : 5;

    /// <summary>The desk's owners and wastelanders know how these work. Anyone else has to be very smart, or the Director.</summary>
    public bool MayFit(Entity<EnergyWorkbenchComponent> desk, EntityUid user) =>
        DirectorRace.Is(user, EntityManager) || _access.IsAllowed(user, desk) || _factions.IsMemberOfAny(user, desk.Comp.Factions) || Intelligence(user) >= desk.Comp.SmartEnough;

    private bool CheckFit(Entity<EnergyWorkbenchComponent> desk, EntityUid user)
    {
        if (MayFit(desk, user))
            return true;

        _popup.PopupEntity(Loc.GetString("energy-workbench-not-smart"), desk, user);
        return false;
    }

    private EntityUid? FindLoose(EntityUid desk, ProtoId<EnergyPartPrototype> part, bool institute)
    {
        foreach (var item in Parts(desk).ContainedEntities)
        {
            if (TryComp<EnergyPartComponent>(item, out var comp) && comp.Part == part && comp.Institute == institute)
                return item;
        }

        return null;
    }

    private void UpdateUi(Entity<EnergyWorkbenchComponent> desk)
    {
        if (!_ui.IsUiOpen(desk.Owner, EnergyWorkbenchUiKey.Key))
            return;

        var state = new EnergyWorkbenchState { MaxParts = desk.Comp.MaxParts };
        if (Gun(desk) is { } gun && TryComp<GunComponent>(gun, out var gunComp))
        {
            var side = _weapons.Side(gun, desk.Comp.ArmPlasma);
            state.Gun = GetNetEntity(gun);
            state.Dual = side.Dual;
            state.Plasma = side.Plasma;
            state.Bolts = side.Bolts;
            state.Stuns = side.Stuns;
            state.Fitted = new Dictionary<EnergyPartSlot, FittedEnergyPart>(side.Parts);
            state.Now = EnergyWeaponMath.Stats(side, gunComp.FireRate, _prototypes);
            state.Stock = new EnergyWeaponStats(side.Damage, gunComp.FireRate,
                (int) (side.CellCharge / side.ShotCost + 0.0001f), 1f, EnergyWeaponMath.BaseHeat, 1f);
        }

        foreach (var item in Parts(desk).ContainedEntities)
        {
            if (!TryComp<EnergyPartComponent>(item, out var part))
                continue;

            var count = state.Loose.GetValueOrDefault(part.Part);
            state.Loose[part.Part] = part.Institute ? count + new Vector2i(0, 1) : count + new Vector2i(1, 0);
        }

        if (TryComp<LatheComponent>(desk, out var lathe))
        {
            foreach (var part in _prototypes.EnumeratePrototypes<EnergyPartPrototype>())
            {
                if (_prototypes.TryIndex<LatheRecipePrototype>(part.Item, out var recipe) && _lathe.CanProduce(desk, recipe, 1, lathe))
                    state.CanMake.Add(part.ID);
            }
        }

        _ui.SetUiState(desk.Owner, EnergyWorkbenchUiKey.Key, state);
    }

    #endregion

    #region Putting things in

    private void OnInteractUsing(Entity<EnergyWorkbenchComponent> desk, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (TryComp<EnergyWeaponComponent>(args.Used, out var arm) && arm.Dual)
        {
            args.Handled = true;
            HoldArmHere(desk, (args.Used, arm), args.User);
            return;
        }

        if (!HasComp<EnergyPartComponent>(args.Used))
        {
            TipIn(desk, ref args);
            return;
        }

        args.Handled = true;
        var parts = Parts(desk);
        if (parts.Count >= desk.Comp.MaxParts)
        {
            _popup.PopupEntity(Loc.GetString("energy-workbench-full"), desk, args.User);
            return;
        }

        if (_hands.TryDropIntoContainer(args.User, args.Used, parts))
            _popup.PopupEntity(Loc.GetString("energy-workbench-part-stored"), desk, args.User);
    }

    /// <summary>An arm laser can't be put down, so its owner holds it at the desk.</summary>
    private void HoldArmHere(Entity<EnergyWorkbenchComponent> desk, Entity<EnergyWeaponComponent> arm, EntityUid user)
    {
        if (desk.Comp.GunSlot.Item != null)
        {
            _popup.PopupEntity(Loc.GetString("energy-workbench-arm-gun-first"), desk, user);
            return;
        }

        if (desk.Comp.Arm != arm.Owner)
        {
            if (_jobs.ContainsKey(desk))
            {
                _popup.PopupEntity(Loc.GetString("energy-workbench-busy"), desk, user);
                return;
            }

            desk.Comp.Arm = arm;
            desk.Comp.ArmPlasma = arm.Comp.Plasma;
        }

        _ui.TryOpenUi(desk.Owner, EnergyWorkbenchUiKey.Key, user);
        UpdateUi(desk);
    }

    /// <summary>A box or bag with parts in it: they all go in the drawer.</summary>
    private void TipIn(Entity<EnergyWorkbenchComponent> desk, ref InteractUsingEvent args)
    {
        if (!TryComp<StorageComponent>(args.Used, out var storage))
            return;

        var inside = storage.Container.ContainedEntities.Where(HasComp<EnergyPartComponent>).ToList();
        if (inside.Count == 0)
            return;

        args.Handled = true;
        var parts = Parts(desk);
        var moved = 0;
        foreach (var item in inside)
        {
            if (parts.Count < desk.Comp.MaxParts && _containers.Insert(item, parts))
                moved++;
        }

        _popup.PopupEntity(moved == 0
            ? Loc.GetString("energy-workbench-full")
            : Loc.GetString("energy-workbench-parts-stored", ("count", moved)), desk, args.User);
    }

    private void OnInserted(Entity<EnergyWorkbenchComponent> desk, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == EnergyWorkbenchComponent.GunSlotId)
            LetGoOfArm(desk);
        UpdateUi(desk);
    }

    private void OnRemoved(Entity<EnergyWorkbenchComponent> desk, ref EntRemovedFromContainerMessage args)
    {
        if (TerminatingOrDeleted(desk))
            return;

        if (_jobs.TryGetValue(desk, out var job) && args.Entity == job.Gun)
            _jobs.Remove(desk);
        UpdateUi(desk);
    }

    /// <summary>Parts made here go straight into the desk.</summary>
    private void OnLatheFinished(Entity<EnergyWorkbenchComponent> desk, ref LatheFinishedEvent args)
    {
        if (HasComp<EnergyPartComponent>(args.Result) && Parts(desk).Count < desk.Comp.MaxParts)
            _containers.Insert(args.Result, Parts(desk));
        UpdateUi(desk);
    }

    #endregion

    #region Folding up

    private void OnFold(Entity<EnergyWorkbenchComponent> desk, ref FieldPlacementAttemptEvent args)
    {
        if (desk.Comp.GunSlot.Item == null && Parts(desk).Count == 0)
            return;

        args.Popup = "energy-workbench-empty-first";
        args.Cancel();
    }

    private void OnFolded(Entity<EnergyWorkbenchComponent> desk, ref FieldModuleChangedFormEvent args) => _materials.EjectAllMaterial(desk);

    private void OnDestroyed(Entity<EnergyWorkbenchComponent> desk, ref DestructionEventArgs args)
    {
        _containers.EmptyContainer(Parts(desk), true);
        _materials.EjectAllMaterial(desk);
    }

    #endregion

    #region Buttons

    private void OnMake(Entity<EnergyWorkbenchComponent> desk, ref EnergyMakePartMessage args)
    {
        if (!CheckFit(desk, args.Actor) || !_prototypes.TryIndex(args.Part, out var part) ||
            !_prototypes.TryIndex<LatheRecipePrototype>(part.Item, out var recipe) || !TryComp<LatheComponent>(desk, out var lathe))
            return;

        if (!_lathe.TryAddToQueue(desk, recipe, lathe))
        {
            _popup.PopupEntity(Loc.GetString("energy-workbench-no-materials"), desk, args.Actor);
            return;
        }

        _lathe.TryStartProducing(desk, lathe);
        UpdateUi(desk);
    }

    private void OnOpenLathe(Entity<EnergyWorkbenchComponent> desk, ref EnergyOpenLatheMessage args)
    {
        if (!CheckFit(desk, args.Actor))
            return;

        _lathe.UpdateUserInterfaceState(desk);
        _ui.TryOpenUi(desk.Owner, LatheUiKey.Key, args.Actor);
    }

    private void OnEject(Entity<EnergyWorkbenchComponent> desk, ref EnergyEjectGunMessage args)
    {
        LetGoOfArm(desk);
        _slots.TryEjectToHands(desk, desk.Comp.GunSlot, args.Actor);
    }

    private void OnSide(Entity<EnergyWorkbenchComponent> desk, ref EnergySideMessage args)
    {
        if (!CheckNotSoldering(desk, args.Actor))
            return;

        desk.Comp.ArmPlasma = args.Plasma;
        UpdateUi(desk);
    }

    /// <summary>The part someone is soldering stays put.</summary>
    private bool CheckNotSoldering(EntityUid desk, EntityUid user)
    {
        if (!_jobs.ContainsKey(desk))
            return true;

        _popup.PopupEntity(Loc.GetString("energy-workbench-busy"), desk, user);
        return false;
    }

    private void OnTakePart(Entity<EnergyWorkbenchComponent> desk, ref EnergyTakePartMessage args)
    {
        if (!CheckNotSoldering(desk, args.Actor) || FindLoose(desk, args.Part, args.Institute) is not { } item)
            return;

        if (_containers.Remove(item, Parts(desk)))
            _hands.PickupOrDrop(args.Actor, item);
    }

    private void OnTakeAll(Entity<EnergyWorkbenchComponent> desk, ref EnergyTakeAllPartsMessage args)
    {
        if (CheckNotSoldering(desk, args.Actor))
            _containers.EmptyContainer(Parts(desk), true, Transform(args.Actor).Coordinates);
    }

    private void OnFit(Entity<EnergyWorkbenchComponent> desk, ref EnergyFitPartMessage args)
    {
        if (!CheckFit(desk, args.Actor) || Gun(desk) is not { } gun || !_prototypes.TryIndex(args.Part, out var part) ||
            !EnergyWeaponMath.FitsGun(part, _weapons.Side(gun, desk.Comp.ArmPlasma)))
            return;

        if (_jobs.TryGetValue(desk, out var busy) && busy.User != args.Actor)
        {
            _popup.PopupEntity(Loc.GetString("energy-workbench-busy"), desk, args.Actor);
            return;
        }

        if (FindLoose(desk, args.Part, args.Institute) is not { } item)
            return;

        if (part.Joints > 0)
        {
            var board = SolderBoard.Make(SolderBoard.WiresFor(part.Joints), Intelligence(args.Actor), _random, DirectorRace.Is(args.Actor, EntityManager));
            _jobs[desk] = new Job
            {
                User = args.Actor,
                Gun = gun,
                Part = args.Part,
                Institute = args.Institute,
                Plasma = desk.Comp.ArmPlasma,
                Board = board,
                Started = _timing.CurTime,
            };
            _ui.ServerSendUiMessage(desk.Owner, EnergyWorkbenchUiKey.Key, new EnergySolderStartMessage(args.Part, args.Institute, board), args.Actor);
            return;
        }

        Fit(desk, gun, item, part, SolderGrade.Good, args.Actor, desk.Comp.ArmPlasma);
    }

    private void Fit(Entity<EnergyWorkbenchComponent> desk, Entity<EnergyWeaponComponent> gun, EntityUid item, EnergyPartPrototype part, SolderGrade grade, EntityUid user, bool plasma)
    {
        var institute = Comp<EnergyPartComponent>(item).Institute;
        // #Reclamation Project - the Director's own hands: hardly any bad side, and a bigger good one (user, 2026-12-28).
        var director = DirectorRace.Is(user, EntityManager);
        Del(item);
        ReturnPart(desk, _weapons.SetPart(gun, part.Slot,
            new FittedEnergyPart { Part = part.ID, Institute = institute, Director = director, Grade = grade }, plasma));
        _audio.PlayPvs(FitSound, desk);
        _log.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(user):player} fitted {part.ID} (Institute: {institute}, Director: {director}, solder: {grade}) to {ToPrettyString(gun):gun}");
        UpdateUi(desk);
    }

    private void ReturnPart(Entity<EnergyWorkbenchComponent> desk, FittedEnergyPart? fitted)
    {
        if (fitted == null)
            return;

        var part = _prototypes.Index(fitted.Part);
        var item = Spawn(fitted.Institute ? part.InstituteItem ?? part.Item : part.Item, Transform(desk).Coordinates);
        if (Parts(desk).Count < desk.Comp.MaxParts)
            _containers.Insert(item, Parts(desk));
    }

    private void OnRemovePart(Entity<EnergyWorkbenchComponent> desk, ref EnergyRemovePartMessage args)
    {
        if (!CheckFit(desk, args.Actor) || Gun(desk) is not { } gun || _jobs.ContainsKey(desk))
            return;

        ReturnPart(desk, _weapons.SetPart(gun, args.Slot, null, desk.Comp.ArmPlasma));
        _audio.PlayPvs(FitSound, desk);
        UpdateUi(desk);
    }

    private void OnScrap(Entity<EnergyWorkbenchComponent> desk, ref EnergyScrapGunMessage args)
    {
        if (!CheckFit(desk, args.Actor) || Gun(desk) is not { } gun || gun.Comp.Dual || _jobs.ContainsKey(desk))
            return;

        foreach (var fitted in gun.Comp.Parts.Values.ToList())
        {
            ReturnPart(desk, fitted);
        }

        // The cell isn't scrap.
        if (_containers.TryGetContainer(gun, "gun_magazine", out var cell))
            _containers.EmptyContainer(cell, true, Transform(desk).Coordinates);

        var found = _random.Prob(desk.Comp.ScrapPartChance);
        if (found)
        {
            var choices = _prototypes.EnumeratePrototypes<EnergyPartPrototype>()
                .Where(p => EnergyWeaponMath.FitsGun(p.Slot, gun.Comp)).OrderBy(p => p.ID).ToList();
            ReturnPart(desk, new FittedEnergyPart { Part = _random.Pick(choices).ID });
        }

        _log.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(args.Actor):player} scrapped {ToPrettyString(gun):gun} at {ToPrettyString(desk):desk}");
        Del(gun);
        _audio.PlayPvs(FitSound, desk);
        _popup.PopupEntity(Loc.GetString(found ? "energy-workbench-scrap-part" : "energy-workbench-scrap-nothing"), desk, args.Actor);
        UpdateUi(desk);
    }

    #endregion

    #region Soldering

    private bool TryGetJob(EntityUid desk, EntityUid user, out Job job) => _jobs.TryGetValue(desk, out job!) && job.User == user;

    private void OnClosed(Entity<EnergyWorkbenchComponent> desk, ref BoundUIClosedEvent args)
    {
        if (TryGetJob(desk, args.Actor, out _))
            _jobs.Remove(desk);
    }

    private void OnCancel(Entity<EnergyWorkbenchComponent> desk, ref EnergySolderCancelMessage args)
    {
        if (TryGetJob(desk, args.Actor, out _))
            _jobs.Remove(desk);
    }

    private void OnBurn(Entity<EnergyWorkbenchComponent> desk, ref EnergySolderBurnMessage args)
    {
        if (!TryGetJob(desk, args.Actor, out var job) || ++job.Burns < SolderBoard.MaxBurns)
            return;

        _jobs.Remove(desk);
        if (FindLoose(desk, job.Part, job.Institute) is { } item)
            Del(item);
        _audio.PlayPvs(RuinSound, desk);
        _ui.ServerSendUiMessage(desk.Owner, EnergyWorkbenchUiKey.Key, new EnergySolderResultMessage(0, null), args.Actor);
        UpdateUi(desk);
    }

    private void OnFinish(Entity<EnergyWorkbenchComponent> desk, ref EnergySolderFinishMessage args)
    {
        if (!TryGetJob(desk, args.Actor, out var job))
            return;

        var joints = job.Board.Wires.Count * 2;
        if (args.Solder.Count != joints || args.Cold.Count != joints || !job.Board.ValidRoutes(args.Routes) ||
            !float.IsFinite(args.Match) || args.Match < SolderBoard.MinMatch ||
            _timing.CurTime - job.Started < TimeSpan.FromSeconds(joints * SecondsPerJoint))
            return;

        var results = new List<SolderJoint>(joints);
        for (var i = 0; i < joints; i++)
        {
            var result = job.Board.Judge(args.Solder[i], args.Cold[i]);
            if (result == SolderJoint.Empty || !float.IsFinite(args.Solder[i]))
                return;
            results.Add(result);
        }

        _jobs.Remove(desk);
        if (Gun(desk) is not { } gun || gun.Owner != job.Gun || FindLoose(desk, job.Part, job.Institute) is not { } item)
            return;

        var score = SolderBoard.Score(results, job.Burns, Math.Min(100f, args.Match));
        var grade = SolderBoard.Grade(score);
        Fit(desk, gun, item, _prototypes.Index(job.Part), grade, args.Actor, job.Plasma);
        _ui.ServerSendUiMessage(desk.Owner, EnergyWorkbenchUiKey.Key, new EnergySolderResultMessage(score, grade), args.Actor);
    }

    #endregion
}

/// <summary>Raised on a lathe when it has made something.</summary>
[ByRefEvent]
public readonly record struct LatheFinishedEvent(EntityUid Result);
