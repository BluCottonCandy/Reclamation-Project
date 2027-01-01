// #Reclamation Project - the Institute changeling injector (user, 2026-12-22): fast healing, poison goes into a gland instead
// of hurting, eat corpses for DNA, faces and animal shapes, and leave the body as a slug when it is about to be lost.
// Adapted from Space Wizards' Changeling (MIT). See SkinWalker-NOTICE.txt.
using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Actions;
using Content.Server.Polymorph.Components;
using Content.Server.Popups;
using Content.Server.Store.Systems;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared._ReclamationProject.Medical;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Implants;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SkinWalkerSystem _shifters = default!;
    [Dependency] private readonly PoisonGlandSystem _gland = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    public const string Implant = "ChangelingCellsImplant";
    public const string Dna = "SkinWalkerDNA";
    private const string Sounds = "/Audio/_ReclamationProject/Changeling/";

    // The normal Shapeshifter eats with the same sounds (user, 2026-12-24).
    internal static readonly SoundSpecifier EatStart = new SoundPathSpecifier(Sounds + "devour_windup.ogg");
    internal static readonly SoundSpecifier EatEnd = new SoundPathSpecifier(Sounds + "devour_consume.ogg");
    private static readonly SoundSpecifier Shift = new SoundPathSpecifier(Sounds + "changeling_transform.ogg");

    /// <summary>Per second, for each damage type (user, 2026-12-22). The Shapeshifter heals 0.8 and 0.4.</summary>
    public static readonly DamageSpecifier Healing = new()
    {
        DamageDict =
        {
            ["Blunt"] = -2, ["Slash"] = -2, ["Piercing"] = -2, ["Heat"] = -2, ["Cold"] = -2, ["Shock"] = -2, ["Caustic"] = -2,
            ["Poison"] = -1, ["Radiation"] = -1, ["Bloodloss"] = -1,
        },
    };

    private TimeSpan _nextHeal;
    private readonly List<(EntityUid Slug, EntityUid Host)> _surgery = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AddImplantAttemptEvent>(OnInjectAttempt);
        SubscribeLocalEvent<ChangelingGlandComponent, MapInitEvent>(OnGlandInit);
        SubscribeLocalEvent<ChangelingGlandComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<ChangelingGlandComponent, SkinWalkerShopEvent>(OnShop);
        SubscribeLocalEvent<ChangelingGlandComponent, FaceRequest>(OnWheel);

        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerFeedEvent>(OnFeed);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerWindupEvent>(OnWindup);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerConsumeEvent>(OnConsume);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerShiftEvent>(OnShift);
        SubscribeLocalEvent<ChangelingCellsComponent, ChangelingBuyAbilityEvent>(OnBuy);
        SubscribeLocalEvent<SkinWalkerPredatorComponent, ChangelingBuyAbilityEvent>(OnShapeshifterBuy);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ComponentShutdown>(OnAdaptationsShutdown);
        InitializeBorrowedShop();
        InitializeAbilities();
        InitializeBodies();
        InitializeDraw();
        InitializeHead();
        InitializeEvolution();
        InitializeAdvanced();
        InitializeSense();
        InitializeLanguages();
    }

    // ---------------------------------------------------------------- injecting

    public bool CanTakeCells(EntityUid target) =>
        HasComp<HumanoidAppearanceComponent>(target) && HasComp<MobStateComponent>(target) &&
        !HasComp<ChangelingCellsComponent>(target) &&
        !HasComp<SkinWalkerPredatorComponent>(target) && !HasComp<SkinWalkerCentaurComponent>(target);

    private void OnInjectAttempt(AddImplantAttemptEvent args)
    {
        if (HasComp<ChangelingGlandComponent>(args.Implant) && !CanTakeCells(args.Target))
            args.Cancel();
    }

    private void OnGlandInit(Entity<ChangelingGlandComponent> ent, ref MapInitEvent args)
    {
        _ui.SetUi(ent.Owner, StoreUiKey.Key, new InterfaceData("StoreBoundUserInterface", 0f, false));
        _ui.SetUi(ent.Owner, FaceWheelKey.Choose, new InterfaceData("FaceWheelBoundUserInterface", 0f, false));
    }

    private void OnImplanted(Entity<ChangelingGlandComponent> ent, ref ImplantImplantedEvent args)
    {
        if (args.Implanted is not { } body)
            return;

        var fresh = !HasComp<ChangelingCellsComponent>(body);
        var cells = EnsureComp<ChangelingCellsComponent>(body);
        cells.Implant = ent.Owner;
        if (TryComp<StoreComponent>(ent, out var store))
            store.AccountOwner = body;
        if (cells.State.Faces.Count == 0)
            Remember(cells.State, body);

        LoadShop((body, cells));
        Grant((body, cells));
        if (fresh)
            _popup.PopupEntity(Loc.GetString("changeling-cells-injected"), body, body, PopupType.Large);
    }

    /// <summary>Puts somebody's cells, with everything they learned, into a body.</summary>
    private void AddCells(EntityUid body, ChangelingState state)
    {
        var cells = EnsureComp<ChangelingCellsComponent>(body);
        cells.State = state;
        KeepLanguages(body, state.Understood, state.Spoken);
        CarryInvisibility(body, state);
        if (state.Weak)
            EnsureComp<CryptidQuarryComponent>(body); // Hunter weapons still know what they are
        if (cells.Implant is { } old && !TerminatingOrDeleted(old))
        {
            LoadShop((body, cells));
            Grant((body, cells));
            return;
        }
        _implants.AddImplant(body, state.Shapeshifter ? BorrowedShop : Implant);
    }

    private void RemoveCells(Entity<ChangelingCellsComponent> ent)
    {
        SaveShop(ent);
        foreach (var action in ent.Comp.Actions.Values)
            _actions.RemoveAction(ent.Owner, action);
        if (ent.Comp.Implant is { } implant)
            QueueDel(implant);
        RemComp<PoisonGlandComponent>(ent);
        RemComp<EffortlessInvisibilityComponent>(ent);
        RemComp<ChangelingAdaptationsComponent>(ent);
        RemComp<ChangelingCellsComponent>(ent);
        ForgetLanguages(ent);
    }

    private void Grant(Entity<ChangelingCellsComponent> ent)
    {
        var weak = ent.Comp.State.Weak;
        Give(ent, "Feed", weak ? "ActionSkinWalkerFeed" : "ActionChangelingCellsFeed");
        Give(ent, "Draw", "ActionChangelingCellsDraw");
        Give(ent, "QuietDraw", "ActionChangelingCellsDrawQuiet");
        if (!weak)
        {
            Give(ent, "Shape", "ActionChangelingCellsShape");
            Give(ent, "Sense", "ActionChangelingCellsSense");
            ent.Comp.State.Gland.Size = PoisonGlandSystem.InjectorSize;
            EnsureComp<EffortlessInvisibilityComponent>(ent);
        }
        _gland.Give(ent, ent.Comp.State.Gland, weak);
        // Chameleon Skin they bought works in a borrowed body too (user, 2026-12-23).
        if (ent.Comp.State.Shapeshifter && CompOrNull<SkinWalkerPredatorComponent>(ent.Comp.State.Original)?.ChameleonAction != null)
            Give(ent, "Chameleon", "ActionSkinWalkerChameleon");
        Give(ent, "LastResort", "ActionChangelingCellsLastResort");
        Adapt(ent, ent.Comp.State.Bought);

        var away = ent.Comp.State.Original is { } original && original != ent.Owner && !TerminatingOrDeleted(original);
        if (away)
            Give(ent, "Restore", "ActionChangelingCellsRestore");
        else if (ent.Comp.Actions.Remove("Restore", out var restore))
            _actions.RemoveAction(ent.Owner, restore);
    }

    private void Give(Entity<ChangelingCellsComponent> ent, string key, string prototype)
    {
        if (ent.Comp.Actions.ContainsKey(key))
            return;
        EntityUid? action = null;
        if (_actions.AddAction(ent.Owner, ref action, prototype) && action != null)
            ent.Comp.Actions[key] = action.Value;
    }

    // ---------------------------------------------------------------- healing

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        FinishSurgery();

        var now = _timing.CurTime;
        if (now < _nextHeal)
            return;
        _nextHeal = now + TimeSpan.FromSeconds(1);

        var query = EntityQueryEnumerator<ChangelingCellsComponent, MobStateComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var cells, out var state, out var damage))
        {
            if (!cells.State.Weak && !_mobs.IsDead(uid, state) && damage.TotalDamage > 0)
                _damage.TryChangeDamage(uid, Healing, true, false, damage, doPartDamage: !HasComp<TraumaBodyComponent>(uid));
        }

        // A Shapeshifter who evolved heals the same way (user, 2026-12-24).
        var evolved = EntityQueryEnumerator<SkinWalkerPredatorComponent, MobStateComponent, DamageableComponent>();
        while (evolved.MoveNext(out var uid, out var predator, out var state, out var damage))
        {
            if (predator.Evolved && !_mobs.IsDead(uid, state) && damage.TotalDamage > 0)
                _damage.TryChangeDamage(uid, Healing, true, false, damage, doPartDamage: !HasComp<TraumaBodyComponent>(uid));
        }

        // The injector heals its user as a slug and in creature shapes too (user, 2026-12-23).
        var slugs = EntityQueryEnumerator<ChangelingSlugComponent, MobStateComponent, DamageableComponent>();
        while (slugs.MoveNext(out var uid, out var slug, out var state, out var damage))
        {
            if (!slug.State.Weak && !_mobs.IsDead(uid, state) && damage.TotalDamage > 0)
                _damage.TryChangeDamage(uid, Healing, true, false, damage);
        }
        var forms = EntityQueryEnumerator<PolymorphedEntityComponent, MobStateComponent, DamageableComponent>();
        while (forms.MoveNext(out var uid, out var form, out var state, out var damage))
        {
            if (IsAdvanced(form.Parent) &&
                !HasComp<ChangelingCellsComponent>(uid) && !_mobs.IsDead(uid, state) && damage.TotalDamage > 0)
                _damage.TryChangeDamage(uid, Healing, true, false, damage);
        }
    }

    // ---------------------------------------------------------------- eating corpses

    public bool CanEat(EntityUid user, EntityUid target) =>
        user != target && !TerminatingOrDeleted(target) && !EntityManager.IsQueuedForDeletion(target) && _mobs.IsAlive(user) &&
        HasComp<MobStateComponent>(target) && _mobs.IsDead(target) &&
        !_shifters.Protected(target) && !HasComp<SkinWalkerConsumedComponent>(target) &&
        _interaction.InRangeUnobstructed(user, target, 1.5f);

    private void OnFeed(Entity<ChangelingCellsComponent> ent, ref SkinWalkerFeedEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;
        args.Handled = true;
        if (!CanEat(ent, args.Target))
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-failed"), ent, ent);
            return;
        }
        Stage(ent, args.Target, new SkinWalkerWindupEvent(), 2);
    }

    private void Stage(EntityUid uid, EntityUid target, DoAfterEvent ev, int seconds)
    {
        // Being hurt doesn't stop an injector user (user, 2026-12-23).
        var state = CompOrNull<ChangelingCellsComponent>(uid)?.State ?? CompOrNull<ChangelingSlugComponent>(uid)?.State;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, TimeSpan.FromSeconds(seconds), ev, uid, target: target)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = state is not { Weak: false },
            DistanceThreshold = 1.5f,
        });
    }

    private void OnWindup(Entity<ChangelingCellsComponent> ent, ref SkinWalkerWindupEvent args)
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target || !CanEat(ent, target))
            return;
        args.Handled = true;
        _audio.PlayPvs(EatStart, ent);
        _popup.PopupEntity(Loc.GetString("skin-walker-windup"), ent, ent);
        Stage(ent, target, new SkinWalkerConsumeEvent(), 10);
    }

    private void OnConsume(Entity<ChangelingCellsComponent> ent, ref SkinWalkerConsumeEvent args)
    {
        if (args.Handled || args.Cancelled || args.Args.Target is not { } target)
            return;
        args.Handled = true;
        Eat(ent, target);
    }

    public bool Eat(Entity<ChangelingCellsComponent> ent, EntityUid target)
    {
        var state = ent.Comp.State;
        // A Shapeshifter in a borrowed body still earns DNA and faces for their real one.
        var predator = state.Shapeshifter ? CompOrNull<SkinWalkerPredatorComponent>(state.Original) : null;
        if (!CanEat(ent, target) || (ent.Comp.Implant ?? predator?.Organ) is not { } implant ||
            !TryComp<StoreComponent>(implant, out var store))
            return false;

        var reward = _shifters.DnaReward(target);
        EnsureComp<SkinWalkerConsumedComponent>(target);
        var forms = predator?.Forms ?? state.Forms;
        if (predator != null ? _shifters.Remember(predator, target) : Remember(state, target))
            _popup.PopupEntity(Loc.GetString("skin-walker-face"), ent, ent);
        else if (LearnForm(forms, target) is { } form)
            _popup.PopupEntity(Loc.GetString("changeling-cells-form-learned", ("form", form)), ent, ent, PopupType.Medium);

        if (reward > 0)
            _store.TryAddCurrency(new Dictionary<string, FixedPoint2> { [Dna] = reward }, implant, store);
        _damage.TryChangeDamage(target, new DamageSpecifier { DamageDict = { ["Poison"] = 200 } },
            ignoreResistances: true, origin: ent, canSever: false, doPartDamage: false, damageSource: implant);
        _audio.PlayPvs(EatEnd, ent);
        _popup.PopupEntity(reward > 0 ? Loc.GetString("skin-walker-fed", ("amount", reward)) : Loc.GetString("skin-walker-no-dna"), ent, ent);
        return true;
    }

    /// <summary>Learns a face. The first one is always their own, whatever their race; the rest have to be human.</summary>
    private bool Remember(ChangelingState state, EntityUid target)
    {
        if (!TryComp<HumanoidAppearanceComponent>(target, out var body) || state.Faces.Count > 0 && !HumanLooking(body))
            return false;
        var name = MetaData(target).EntityName;
        if (state.Faces.Any(face => face.Name == name))
            return false;
        state.Faces.Add(new(name, body.Sex, body.SkinColor, body.EyeColor,
            body.MarkingSet.GetForwardEnumerator().Select(marking => new Marking(marking)).ToList()));
        return true;
    }

    internal bool HumanLooking(HumanoidAppearanceComponent body) =>
        _proto.Index(body.Species).SpriteSet == _proto.Index<Content.Shared.Humanoid.Prototypes.SpeciesPrototype>("Human").SpriteSet;

    /// <summary>Any creature that isn't a person can be copied (user, 2026-12-22). Returns its name when it is new.</summary>
    internal string? LearnForm(List<string> forms, EntityUid target)
    {
        if (HasComp<HumanoidAppearanceComponent>(target) || HasComp<ChangelingSlugComponent>(target) ||
            !HasComp<Content.Shared.Movement.Components.MovementSpeedModifierComponent>(target) ||
            MetaData(target).EntityPrototype is not { } prototype || forms.Contains(prototype.ID))
            return null;
        forms.Add(prototype.ID);
        return prototype.Name;
    }

    // ---------------------------------------------------------------- DNA shop

    private void OnShop(Entity<ChangelingGlandComponent> ent, ref SkinWalkerShopEvent args)
    {
        if (args.Handled || !TryComp<ChangelingCellsComponent>(args.Performer, out var cells) || cells.Implant != ent.Owner)
            return;
        args.Handled = true;
        _store.ToggleUi(args.Performer, ent.Owner);
    }

    private void OnBuy(Entity<ChangelingCellsComponent> ent, ref ChangelingBuyAbilityEvent args)
    {
        if (ent.Comp.State.Bought.Add(args.Ability))
            Grant(ent);
    }

    private void OnShapeshifterBuy(Entity<SkinWalkerPredatorComponent> ent, ref ChangelingBuyAbilityEvent args)
    {
        var bought = EnsureComp<ChangelingAdaptationsComponent>(ent).Bought;
        bought.Add(args.Ability);
        Adapt(ent, bought);
    }

    /// <summary>Gives a body the buttons for everything that was bought.</summary>
    private void Adapt(EntityUid uid, HashSet<string> bought)
    {
        var comp = EnsureComp<ChangelingAdaptationsComponent>(uid);
        comp.Bought = bought;
        foreach (var ability in bought)
        {
            // Creature shapes are in the wheel and have no button of their own.
            if (ability == SkinWalkerSystem.ShapesAbility || comp.Actions.ContainsKey(ability))
                continue;
            EntityUid? action = null;
            if (_actions.AddAction(uid, ref action, "ActionChangelingCells" + ability) && action != null)
                comp.Actions[ability] = action.Value;
        }
    }

    private void OnAdaptationsShutdown(Entity<ChangelingAdaptationsComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;
        foreach (var action in ent.Comp.Actions.Values)
            _actions.RemoveAction(ent.Owner, action);
    }

    private void SaveShop(Entity<ChangelingCellsComponent> ent)
    {
        if (TryComp<StoreComponent>(ent.Comp.Implant, out var store))
            ent.Comp.State.Dna = store.Balance.GetValueOrDefault(Dna);
    }

    private void LoadShop(Entity<ChangelingCellsComponent> ent)
    {
        if (!TryComp<StoreComponent>(ent.Comp.Implant, out var store))
            return;
        if (ent.Comp.State.Shapeshifter)
        {
            ShareShop(ent, store);
            return;
        }
        store.Balance[Dna] = ent.Comp.State.Dna;
        foreach (var listing in store.FullListingsCatalog)
        {
            if (listing.ProductEvent is ChangelingBuyAbilityEvent buy && ent.Comp.State.Bought.Contains(buy.Ability))
                listing.PurchaseAmount = 1;
        }
    }
}
