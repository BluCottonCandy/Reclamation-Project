// Adapted from Space Wizards' Changeling devour and identity mechanics. See SkinWalker-NOTICE.txt.
using System.Linq;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Content.Server.Actions;
using Content.Server.Administration.Managers;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Events;
using Content.Server.NPC.HTN;
using Content.Server.Players.JobWhitelist;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared.Players.PlayTimeTracking;
using Content.Server.Popups;
using Content.Server.Roles;
using Content.Server.Store.Systems;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.Pack;
using Content.Shared._ReclamationProject.Pack;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.SkinWalker;

[RegisterComponent]
public sealed partial class SkinWalkerRollComponent : Component;

[RegisterComponent]
public sealed partial class AntAgonizerRoleComponent : AntagonistRoleComponent;

[RegisterComponent]
public sealed partial class MechanistRoleComponent : AntagonistRoleComponent;

[RegisterComponent]
public sealed partial class SkinWalkerRoleComponent : AntagonistRoleComponent;

[RegisterComponent]
public sealed partial class SkinWalkerOrganComponent : Component;

[RegisterComponent]
public sealed partial class SkinWalkerConsumedComponent : Component;

[RegisterComponent]
public sealed partial class SkinWalkerPredatorComponent : Component
{
    public EntityUid? FeedAction;
    public EntityUid? ShiftAction;
    public EntityUid? WakeAction;
    public EntityUid? LastResortAction;
    public EntityUid? DrawAction;
    public EntityUid? QuietDrawAction;
    public EntityUid? SenseAction; // only after Evolution
    public EntityUid? RegrowAction;
    public EntityUid? StingAction;
    public EntityUid? BlindingStingAction;
    public EntityUid? PoisonStingAction;
    public EntityUid? ChameleonAction;
    public EntityUid? CentaurAction;
    public bool GrantedShop;
    public EntityUid? DeerAction;
    public EntityUid? Organ;
    public bool Armored;
    public bool Evolved; // Evolution makes them an advanced one (user, 2026-12-24)
    public bool Regeneration;
    public bool Sleeping;
    public bool ElixirDeath;
    public TimeSpan SuppressedUntil;
    public TimeSpan NextGunWarning;
    public int Current;
    public readonly List<Face> Faces = new();
    public readonly List<string> Forms = new(); // creatures eaten; usable once Creature shapes is bought
    public sealed record Face(string Name, Sex Sex, Color Skin, Color Eyes, List<Marking> Markings);
}

public sealed partial class SkinWalkerSystem : EntitySystem
{
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly JobWhitelistManager _whitelist = default!;
    [Dependency] private readonly PlayTimeTrackingManager _playtime = default!;
    [Dependency] private readonly IBanManager _bans = default!;
    [Dependency] private readonly AntagSelectionSystem _selection = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly RoleSystem _roles = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly MarkingManager _markings = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly PackTamingSystem _pack = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly ThirstSystem _thirst = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly Dictionary<ICommonSession, PlayerSpawnCompleteEvent> _volunteers = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<RoundStartingEvent>(_ =>
        {
            _volunteers.Clear();
            AntAgonizerSpawned = false;
            MechanistSpawned = false;
        });
        SubscribeLocalEvent<RoundStartedEvent>(OnStarted);
        SubscribeLocalEvent<SkinWalkerRollComponent, AfterAntagEntitySelectedEvent>(OnSelected);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, ShotAttemptedEvent>(OnGunAttempt);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerFeedEvent>(OnFeed<SkinWalkerPredatorComponent>);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerFeedEvent>(OnFeed<SkinWalkerCentaurComponent>);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerWindupEvent>(OnWindup<SkinWalkerCentaurComponent>);
        SubscribeLocalEvent<SkinWalkerCentaurComponent, SkinWalkerConsumeEvent>(OnConsume<SkinWalkerCentaurComponent>);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerWindupEvent>(OnWindup<SkinWalkerPredatorComponent>);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerConsumeEvent>(OnConsume<SkinWalkerPredatorComponent>);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerShiftEvent>(OnShift);
        SubscribeLocalEvent<SkinWalkerOrganComponent, MapInitEvent>(OnOrganInit);
        SubscribeLocalEvent<SkinWalkerOrganComponent, SkinWalkerShopEvent>(OnShop);
        SubscribeLocalEvent<SkinWalkerOrganComponent, FaceRequest>(OnFaceRequest);
        InitializeAbilities();
        InitializeCentaur();
    }

    private void OnGunAttempt(Entity<SkinWalkerPredatorComponent> ent, ref ShotAttemptedEvent args) => BlockGun(ent, ent.Comp, ref args);

    /// <summary>Also used for a body a Shapeshifter has borrowed; then the component is on their real one.</summary>
    internal void BlockGun(EntityUid uid, SkinWalkerPredatorComponent comp, ref ShotAttemptedEvent args)
    {
        // Bows share the gun firing pipeline. Leave their normal wield and agility checks intact.
        if (comp.Evolved || args.Cancelled || args.User != uid || HasComp<PackCompoundBowComponent>(args.Used.Owner))
            return;

        args.Cancel();
        if (_timing.CurTime < comp.NextGunWarning)
            return;

        comp.NextGunWarning = _timing.CurTime + TimeSpan.FromSeconds(2);
        _popup.PopupEntity(Loc.GetString("skin-walker-gun-blocked"), uid, uid);
    }

    public static bool CanRoll(bool optedIn, bool whitelisted, bool banned, bool lateJoin,
        string? job, string species, TimeSpan overall = default) =>
        optedIn && (whitelisted || overall >= TimeSpan.FromHours(30)) &&
        !banned && !lateJoin && species == "Human" &&
        job is not (null or "SkinWalker" or "CryptidHunter" or "AntAgonizer" or "Mechanist");

    public bool AntAgonizerSpawned { get; private set; }

    public bool MechanistSpawned { get; private set; }

    public (ICommonSession Ant, ICommonSession Mechanist)? PickCommanderPair(List<ICommonSession> ready,
        Dictionary<NetUserId, HumanoidCharacterProfile> profiles)
    {
        var ants = new List<ICommonSession>();
        var mechanists = new List<ICommonSession>();
        var hasShifter = false;
        foreach (var player in ready)
        {
            if (!profiles.TryGetValue(player.UserId, out var profile) ||
                _bans.GetJobBans(player.UserId) is not { } bans)
                continue;

            if (profile.AntagPreferences.Contains("AntAgonizer") && !bans.Contains("AntAgonizer"))
                ants.Add(player);
            if (profile.AntagPreferences.Contains("Mechanist") && !bans.Contains("Mechanist"))
                mechanists.Add(player);

            if (profile.AntagPreferences.Contains("SkinWalkerPredator"))
                hasShifter |= CanRoll(true, _whitelist.IsWhitelisted(player.UserId, "SkinWalker"),
                    bans.Contains("SkinWalker"), false, "Wastelander", profile.Species,
                    _playtime.TryGetTrackerTime(player, PlayTimeTrackingShared.TrackerOverall, out var time)
                        ? time.GetValueOrDefault() : TimeSpan.Zero);
        }

        var pairs = CommanderPairs(ants, mechanists);
        if (pairs.Count == 0 || (hasShifter && _random.Prob(0.5f)))
            return null;
        return _random.Pick(pairs);
    }

    public static List<(T Ant, T Mechanist)> CommanderPairs<T>(List<T> ants, List<T> mechanists)
    {
        return (from ant in ants
                from mechanist in mechanists
                where !EqualityComparer<T>.Default.Equals(ant, mechanist)
                select (ant, mechanist)).ToList();
    }

    private void OnStarted(RoundStartedEvent args)
    {
        if (AntAgonizerSpawned || MechanistSpawned)
        {
            _volunteers.Clear();
            return;
        }

        var pool = _volunteers.Where(pair =>
            pair.Key.AttachedEntity == pair.Value.Mob && !TerminatingOrDeleted(pair.Value.Mob) &&
            _mobs.IsAlive(pair.Value.Mob) && !Protected(pair.Value.Mob) &&
            TryComp<HumanoidAppearanceComponent>(pair.Value.Mob, out var body) &&
            CanRoll(pair.Value.Profile.AntagPreferences.Contains("SkinWalkerPredator"),
                _whitelist.IsWhitelisted(pair.Key.UserId, "SkinWalker"),
                _bans.GetJobBans(pair.Key.UserId)?.Contains("SkinWalker") != false,
                pair.Value.LateJoin, pair.Value.JobId, body.Species.Id,
                _playtime.TryGetTrackerTime(pair.Key, PlayTimeTrackingShared.TrackerOverall, out var overall)
                    ? overall.GetValueOrDefault() : TimeSpan.Zero))
            .Select(pair => pair.Key).ToList();
        _volunteers.Clear();
        if (pool.Count == 0)
            return;

        var rule = _ticker.AddGameRule("SkinWalkerRoll");
        if (!_ticker.StartGameRule(rule))
            return;
        var selection = Comp<AntagSelectionComponent>(rule);
        _random.Shuffle(pool);
        foreach (var player in pool)
        {
            if (_selection.TryMakeAntag((rule, selection), player, selection.Definitions.Single()))
                break;
        }
    }

    private void OnSelected(Entity<SkinWalkerRollComponent> rule, ref AfterAntagEntitySelectedEvent args)
    {
        Issue(args.EntityUid, EnsureComp<SkinWalkerPredatorComponent>(args.EntityUid));
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        var uid = args.Mob;
        if (args.JobId == "AntAgonizer")
        {
            AntAgonizerSpawned = true;
            if (_minds.TryGetMind(uid, out var antId, out var antMind) &&
                !_roles.MindHasRole<AntAgonizerRoleComponent>(antId))
                _roles.MindAddRole(antId, new AntAgonizerRoleComponent { PrototypeId = "AntAgonizer" }, antMind, true);
            _popup.PopupEntity(Loc.GetString("antagonizer-briefing"), uid, uid);
            return;
        }

        if (args.JobId == "Mechanist")
        {
            MechanistSpawned = true;
            if (_minds.TryGetMind(uid, out var mechId, out var mechMind) &&
                !_roles.MindHasRole<MechanistRoleComponent>(mechId))
                _roles.MindAddRole(mechId, new MechanistRoleComponent { PrototypeId = "Mechanist" }, mechMind, true);
            _popup.PopupEntity(Loc.GetString("mechanist-briefing"), uid, uid);
            return;
        }

        if (args.JobId != "SkinWalker")
        {
            if (!args.LateJoin && args.Profile.AntagPreferences.Contains("SkinWalkerPredator"))
                _volunteers[args.Player] = args;
            return;
        }

        if (!TryComp<SkinWalkerPredatorComponent>(uid, out var predator) ||
            !_minds.TryGetMind(uid, out var mindId, out var mind))
            return;
        if (!_roles.MindHasRole<SkinWalkerRoleComponent>(mindId))
            _roles.MindAddRole(mindId, new SkinWalkerRoleComponent { PrototypeId = "SkinWalkerPredator" }, mind, true);
        Issue(uid, predator);
    }

    public void Issue(EntityUid uid, SkinWalkerPredatorComponent predator)
    {
        EnsureComp<CryptidQuarryComponent>(uid);
        EnsureComp<Content.Shared._ReclamationProject.SkinWalker.SkinWalkerCrawlComponent>(uid);
        EnsureComp<Content.Shared.Standing.LayingDownComponent>(uid);
        EntityManager.System<Content.Shared.Movement.Systems.MovementSpeedModifierSystem>()
            .RefreshMovementSpeedModifiers(uid);
        if (predator.Organ != null || _implants.AddImplant(uid, "SkinWalkerOrgan") is not { } organ)
            return;
        predator.Organ = organ;
        Comp<StoreComponent>(organ).AccountOwner = uid;
        _pack.GiveAnimalStomach(uid);
        _hunger.ScaleHungerDecay(uid, 2f);
        _actions.AddAction(uid, ref predator.FeedAction, "ActionSkinWalkerFeed");
        _actions.AddAction(uid, ref predator.ShiftAction, "ActionSkinWalkerShift");
        _actions.AddAction(uid, ref predator.WakeAction, "ActionSkinWalkerWake");
        // #Reclamation Project - the Shapeshifter has a poison gland and Last Resort too (user, 2026-12-23).
        EntityManager.System<Content.Server._ReclamationProject.Institute.Changeling.PoisonGlandSystem>().Give(uid, overflows: true);
        _actions.AddAction(uid, ref predator.LastResortAction, "ActionChangelingCellsLastResort");
        _actions.AddAction(uid, ref predator.DrawAction, "ActionChangelingCellsDraw");
        _actions.AddAction(uid, ref predator.QuietDrawAction, "ActionChangelingCellsDrawQuiet");
        Remember(predator, uid);
        _popup.PopupEntity(Loc.GetString("skin-walker-objective"), uid, uid);
    }

    private void OnOrganInit(Entity<SkinWalkerOrganComponent> organ, ref MapInitEvent args)
    {
        _ui.SetUi(organ.Owner, StoreUiKey.Key, new InterfaceData("StoreBoundUserInterface", 0f, false));
        _ui.SetUi(organ.Owner, FaceWheelKey.Choose, new InterfaceData("FaceWheelBoundUserInterface", 0f, false));
    }

    private void OnShop(Entity<SkinWalkerOrganComponent> organ, ref SkinWalkerShopEvent args)
    {
        if (args.Handled || !TryComp<SkinWalkerPredatorComponent>(args.Performer, out var predator) ||
            predator.Organ != organ.Owner || Comp<SubdermalImplantComponent>(organ.Owner).ImplantedEntity != args.Performer)
            return;
        args.Handled = true;
        _store.ToggleUi(args.Performer, organ.Owner);
    }

    internal bool Protected(EntityUid target) =>
        HasComp<CryptidHunterComponent>(target) ||
        TryComp<HumanoidAppearanceComponent>(target, out var body) && body.Species.Id == "Hunter";

    private bool IsPlayerPrey(EntityUid target) =>
        HasComp<ActorComponent>(target) ||
        TryComp<MindContainerComponent>(target, out var mind) && (mind.Mind != null || mind.OriginalMind != null);

    public bool IsNpcPrey(EntityUid target) => HasComp<HTNComponent>(target) && !IsPlayerPrey(target);

    internal int DnaReward(EntityUid target)
    {
        // A player may already have ghosted or been controlling a Raider.
        if (IsPlayerPrey(target))
            return 50;
        if (!HasComp<HTNComponent>(target))
            return 0;

        return EntityManager.System<NpcFactionSystem>().IsMember(target, "Raider") ? 25 : 10;
    }

    public bool CanDevour(EntityUid user, EntityUid target) =>
        user != target && !TerminatingOrDeleted(target) && !EntityManager.IsQueuedForDeletion(target) &&
        (HasComp<SkinWalkerPredatorComponent>(user) || HasComp<SkinWalkerCentaurComponent>(user)) &&
        _mobs.IsAlive(user) &&
        HasComp<MobStateComponent>(target) && _mobs.IsDead(target) &&
        !Protected(target) && !HasComp<SkinWalkerConsumedComponent>(target) &&
        _interaction.InRangeUnobstructed(user, target, 1.5f);

    private void OnFeed<T>(Entity<T> predator, ref SkinWalkerFeedEvent args) where T : Component
    {
        var uid = predator.Owner;
        if (args.Handled || args.Performer != uid)
            return;
        args.Handled = true;
        if (!CanDevour(uid, args.Target))
        {
            _popup.PopupEntity(Loc.GetString(Protected(args.Target) ? "skin-walker-hunter" : "skin-walker-failed"), uid, uid);
            return;
        }
        Stage(uid, args.Target, new SkinWalkerWindupEvent(), 2);
    }

    private void Stage(EntityUid uid, EntityUid target, DoAfterEvent ev, int seconds)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, TimeSpan.FromSeconds(seconds), ev, uid, target: target)
        {
            BreakOnMove = true,
            BreakOnDamage = !Cells.IsAdvanced(uid),
            DistanceThreshold = 1.5f,
        });
    }

    private void OnWindup<T>(EntityUid uid, T comp, SkinWalkerWindupEvent args) where T : Component
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target || !CanDevour(uid, target))
            return;
        args.Handled = true;
        _audio.PlayPvs(Content.Server._ReclamationProject.Institute.Changeling.ChangelingCellsSystem.EatStart, uid);
        _popup.PopupEntity(Loc.GetString("skin-walker-windup"), uid, uid);
        Stage(uid, target, new SkinWalkerConsumeEvent(), 10);
    }

    private void OnConsume<T>(EntityUid uid, T comp, SkinWalkerConsumeEvent args) where T : Component
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target)
            return;
        args.Handled = true;
        Consume(uid, target);
    }

    public bool Consume(EntityUid uid, EntityUid target)
    {
        var owner = TryComp<SkinWalkerCentaurComponent>(uid, out var form) ? form.Original : uid;
        if (!CanDevour(uid, target) || !TryComp<SkinWalkerPredatorComponent>(owner, out var comp) ||
            comp.Organ is not { } organ || !TryComp<StoreComponent>(organ, out var account) ||
            account.AccountOwner != owner || !TryComp<SubdermalImplantComponent>(organ, out var implant) ||
            implant.ImplantedEntity != owner)
            return false;

        var reward = DnaReward(target);
        EnsureComp<SkinWalkerConsumedComponent>(target);
        if (Remember(comp, target))
            _popup.PopupEntity(Loc.GetString("skin-walker-face"), uid, uid);
        else if (Cells.LearnForm(comp.Forms, target) is { } shape && HasShapes(owner))
            _popup.PopupEntity(Loc.GetString("changeling-cells-form-learned", ("form", shape)), uid, uid);
        if (reward > 0)
            _store.TryAddCurrency(new Dictionary<string, FixedPoint2> { ["SkinWalkerDNA"] = reward }, organ, account);

        _damage.TryChangeDamage(target, new DamageSpecifier { DamageDict = { ["Poison"] = 200 } },
            ignoreResistances: true, origin: uid, canSever: false, doPartDamage: false, damageSource: organ);
        _hunger.SetHunger(uid, float.MaxValue);
        if (TryComp<ThirstComponent>(uid, out var thirst))
            _thirst.SetThirst(uid, thirst, float.MaxValue);
        _audio.PlayPvs(Content.Server._ReclamationProject.Institute.Changeling.ChangelingCellsSystem.EatEnd, uid);
        _popup.PopupEntity(reward > 0
            ? Loc.GetString("skin-walker-fed", ("amount", reward))
            : Loc.GetString("skin-walker-no-dna"), uid, uid);
        return true;
    }

    // #Reclamation Project - the injector's creature shapes, bought with DNA here (user, 2026-12-23).
    public const string ShapesAbility = "Shapes";

    private Content.Server._ReclamationProject.Institute.Changeling.ChangelingCellsSystem Cells =>
        EntityManager.System<Content.Server._ReclamationProject.Institute.Changeling.ChangelingCellsSystem>();

    private bool HasShapes(EntityUid uid) =>
        TryComp<Content.Server._ReclamationProject.Institute.Changeling.ChangelingAdaptationsComponent>(uid, out var bought) &&
        bought.Bought.Contains(ShapesAbility);

    /// <summary>Everything in the wheel: faces first, then creatures.</summary>
    private string[] Shapes(EntityUid uid, SkinWalkerPredatorComponent predator) =>
        predator.Faces.Select(face => face.Name)
            .Concat(HasShapes(uid) ? predator.Forms.Select(Cells.FormName) : Enumerable.Empty<string>()).ToArray();

    internal bool ChooseForm(EntityUid uid, SkinWalkerPredatorComponent predator, int index, string name, bool forget)
    {
        var shapes = Shapes(uid, predator);
        if (index < predator.Faces.Count || index >= shapes.Length || shapes[index] != name ||
            predator.Sleeping || HasComp<CentaurTransitionComponent>(uid))
            return false;
        var form = predator.Forms[index - predator.Faces.Count];
        if (forget)
            return predator.Forms.Remove(form);
        DropCloak(predator);
        return Cells.BecomeCreature(uid, form) != null;
    }

    internal bool Remember(SkinWalkerPredatorComponent predator, EntityUid target)
    {
        if (!TryComp<HumanoidAppearanceComponent>(target, out var body) ||
            body.Species.Id != "Human" && !(predator.Evolved && Cells.HumanLooking(body)))
            return false;
        var name = MetaData(target).EntityName;
        if (predator.Faces.Any(face => face.Name == name))
            return false;
        predator.Faces.Add(new(name, body.Sex, body.SkinColor, body.EyeColor,
            body.MarkingSet.GetForwardEnumerator().Select(marking => new Marking(marking)).ToList()));
        return true;
    }

    private void OnShift(Entity<SkinWalkerPredatorComponent> predator, ref SkinWalkerShiftEvent args)
    {
        var uid = predator.Owner;
        if (args.Handled || args.Performer != uid || !_mobs.IsAlive(uid))
            return;
        args.Handled = true;
        if (predator.Comp.Organ is { } organ && predator.Comp.Faces.Count > 0)
            _ui.TryOpenUi(organ, FaceWheelKey.Choose, uid);
    }

    private void OnFaceRequest(EntityUid organ, SkinWalkerOrganComponent component, FaceRequest args)
    {
        var uid = args.Actor;
        if (!_ui.IsUiOpen(organ, FaceWheelKey.Choose, uid) ||
            !_mobs.IsAlive(uid) || !TryComp<SkinWalkerPredatorComponent>(uid, out var predator) ||
            predator.Organ != organ || !TryComp<SubdermalImplantComponent>(organ, out var implant) ||
            implant.ImplantedEntity != uid || predator.Faces.Count == 0)
            return;

        if (args.Index >= 0 && (ChooseFace(uid, predator, args.Index, args.Name, args.Forget) ||
                                ChooseForm(uid, predator, args.Index, args.Name, args.Forget)) && !args.Forget)
        {
            _ui.CloseUi(organ, FaceWheelKey.Choose, uid);
            return;
        }

        _ui.ServerSendUiMessage(organ, FaceWheelKey.Choose,
            new FaceWheelPage(Shapes(uid, predator), predator.Current), uid);
    }

    internal bool ChooseFace(EntityUid uid, SkinWalkerPredatorComponent predator, int index, string name, bool forget)
    {
        // A stale wheel must never delete the next face after a removal.
        if ((uint) index >= (uint) predator.Faces.Count || predator.Faces[index].Name != name ||
            (forget && index == 0))
            return false;

        if (forget)
        {
            predator.Faces.RemoveAt(index);
            if (index != predator.Current)
            {
                if (index < predator.Current)
                    predator.Current--;
                return true;
            }
            index = 0;
        }

        predator.Current = index;
        ApplyFace(uid, predator.Faces[index]);
        return true;
    }

    internal void ApplyFace(EntityUid uid, SkinWalkerPredatorComponent.Face face)
    {
        var body = Comp<HumanoidAppearanceComponent>(uid);
        _appearance.SetSex(uid, face.Sex, false);
        _appearance.SetSkinColor(uid, face.Skin, false);
        body.EyeColor = face.Eyes;
        body.MarkingSet = new(face.Markings.Select(marking => new Marking(marking)).ToList(), _prototypes.Index(body.Species).MarkingPoints, _markings, _prototypes);
        Dirty(uid, body);
        _metadata.SetEntityName(uid, face.Name);
        _popup.PopupEntity(Loc.GetString("skin-walker-shift", ("name", face.Name)), uid, uid);
    }
}
