using Content.Server._ReclamationProject.FEV;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Electrocution;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.StatusEffect;
using Content.Server.Nutrition;
using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Robust.Shared.Network;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class HunterElixirComponent : Component { }

[RegisterComponent]
public sealed partial class HunterElixirCourseComponent : Component
{
    public bool Healing;
    public int Pulses;
    public float Elapsed;
}

public sealed class HunterElixirSystem : EntitySystem
{
    [Dependency] private SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ElectrocutionSystem _shock = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private PopupSystem _popup = default!;

    [Dependency] private readonly SharedMindSystem _minds = default!;
    private readonly HashSet<NetUserId> _failedPlayers = new();
    private readonly HashSet<EntityUid> _failedUnowned = new();

    private void ResetFailures(RoundRestartCleanupEvent ev)
    {
        _failedPlayers.Clear();
        _failedUnowned.Clear();
    }

    private NetUserId? GetPlayer(EntityUid user, out EntityUid fallback)
    {
        if (_minds.TryGetMind(user, out var mindId, out var mind))
        {
            fallback = mindId;
            return mind.UserId ?? mind.OriginalOwnerUserId;
        }

        fallback = user;
        return null;
    }

    private void RecordFailure(EntityUid user)
    {
        if (GetPlayer(user, out var fallback) is { } player)
            _failedPlayers.Add(player);
        else
            _failedUnowned.Add(fallback);
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(ResetFailures);
        SubscribeLocalEvent<HunterElixirComponent, FoodSwallowedEvent>(OnSwallowed);
    }

    private void OnSwallowed(Entity<HunterElixirComponent> pill, ref FoodSwallowedEvent args)
    {
        var user = args.Consumer;
        if (!TryComp<HumanoidAppearanceComponent>(user, out var body) || _mobs.IsDead(user))
            return;

        if (HasComp<HunterElixirCourseComponent>(user))
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-busy"), user, user);
            return;
        }

        Begin(user, body.Species == "Hunter", _random.Next(100));
    }

    private bool TryKillShapeshifter(EntityUid user)
    {
        // #Reclamation Project - an evolved Shapeshifter has no Hunter weakness, and can't become a Hunter either (user, 2026-12-24).
        var cells = EntityManager.System<Content.Server._ReclamationProject.Institute.Changeling.ChangelingCellsSystem>();
        if (CompOrNull<SkinWalkerPredatorComponent>(cells.AwayFrom(user) ?? user)?.Evolved == true)
        {
            _popup.PopupEntity(Loc.GetString("skin-walker-elixir-nothing"), user, user);
            return true;
        }

        // Both job and random Shapeshifters retain this component through disguises.
        if (TryComp<SkinWalkerPredatorComponent>(user, out var predator))
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-fatal"), user, user);
            RecordFailure(user);
            predator.ElixirDeath = true;
            try
            {
                _mobs.ChangeMobState(user, MobState.Dead);
            }
            finally
            {
                predator.ElixirDeath = false;
            }
            EnsureComp<ShapeshifterStrainDeathComponent>(user); // no Last Resort out of this one
            return true;
        }

        // #Reclamation Project - a Shapeshifter in a borrowed body (user, 2026-12-23).
        if (cells.AwayFrom(user) is { } own)
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-fatal"), user, user);
            RecordFailure(user);
            _mobs.ChangeMobState(user, MobState.Dead);
            EnsureComp<ShapeshifterStrainDeathComponent>(own);
            return true;
        }

        return false;
    }

    internal void Begin(EntityUid user, bool hunter, int roll)
    {
        if (TryKillShapeshifter(user))
            return;

        // Check the consumer before Hunter healing so a new body cannot bypass a failed dose.
        var failed = GetPlayer(user, out var fallback) is { } player
            ? _failedPlayers.Contains(player)
            : _failedUnowned.Contains(fallback);
        if (failed || (!hunter && roll < 60))
        {
            RecordFailure(user);
            _popup.PopupEntity(Loc.GetString(failed ? "hunter-elixir-retry" : "hunter-elixir-fatal"), user, user);
            _mobs.ChangeMobState(user, MobState.Dead);
            return;
        }

        var course = AddComp<HunterElixirCourseComponent>(user);
        course.Healing = hunter;
        _popup.PopupEntity(Loc.GetString(hunter ? "hunter-elixir-healing" : "hunter-elixir-start"), user, user);
        Pulse(user, course);
    }

    private void Pulse(EntityUid user, HunterElixirCourseComponent course)
    {
        course.Pulses++;
        if (!course.Healing)
        {
            var duration = TimeSpan.FromSeconds(2);
            _shock.TryShockWithoutDamage(user, duration);
            _jitter.DoJitter(user, duration, true, 80f, 8f, true);
            return;
        }

        // Match Omnizine's four healing groups without introducing a reactive solution.
        var healing = new DamageSpecifier();
        foreach (var group in new[] { "Burn", "Toxin", "Airloss", "Brute" })
            healing += new DamageSpecifier(_prototypes.Index<DamageGroupPrototype>(group), -3);
        _damage.TryChangeDamage(user, healing, ignoreResistances: true, interruptsDoAfters: false, canSever: false);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<HunterElixirCourseComponent>();
        while (query.MoveNext(out var uid, out var course))
        {
            if (_mobs.IsDead(uid) || !HasComp<HumanoidAppearanceComponent>(uid))
            {
                RemCompDeferred<HunterElixirCourseComponent>(uid);
                continue;
            }

            // A role can be assigned during the 20-second conversion.
            if (TryKillShapeshifter(uid))
            {
                RemCompDeferred<HunterElixirCourseComponent>(uid);
                continue;
            }

            course.Elapsed += frameTime;
            if (course.Pulses < 10 && course.Elapsed >= course.Pulses * 2)
                Pulse(uid, course);
            if (course.Elapsed < 20)
                continue;

            if (!course.Healing)
            {
                _appearance.SetSpecies(uid, "Hunter");
                EntityManager.System<Content.Server.Language.LanguageSystem>().UpdateEntityLanguages(uid);
                _popup.PopupEntity(Loc.GetString("hunter-elixir-complete"), uid, uid);
            }
            RemCompDeferred<HunterElixirCourseComponent>(uid);
        }
    }
}

[RegisterComponent]
public sealed partial class HunterCharcoalComponent : Component { }

[RegisterComponent]
public sealed partial class HunterCharcoalMonitorComponent : Component { }

public sealed class HunterCharcoalSystem : EntitySystem
{
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;

    private const string Charcoal = "HunterActivatedCharcoal";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HunterCharcoalComponent, FoodSwallowedEvent>(OnSwallowed);
        SubscribeLocalEvent<HunterCharcoalMonitorComponent, BeforeStatusEffectAddedEvent>(OnStatus);
        SubscribeLocalEvent<HunterCharcoalMonitorComponent, SolutionContainerChangedEvent>(OnSolutionChanged);
    }

    private void OnSwallowed(Entity<HunterCharcoalComponent> pill, ref FoodSwallowedEvent args)
    {
        if (!HasComp<BloodstreamComponent>(args.Consumer))
            return;

        EnsureComp<HunterCharcoalMonitorComponent>(args.Consumer);
        // Six units at the normal 0.1u medicine rate. The solution itself determines protection.
        EntityManager.System<BloodstreamSystem>().TryAddToChemicals(args.Consumer, new Solution(Charcoal, 6));
    }

    private void OnStatus(Entity<HunterCharcoalMonitorComponent> ent, ref BeforeStatusEffectAddedEvent args)
    {
        if (args.Key == "StingBlindness" &&
            TryComp<BloodstreamComponent>(ent.Owner, out var blood) &&
            _solutions.ResolveSolution(ent.Owner, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chemicals) &&
            chemicals.ContainsReagent(Charcoal, null))
            args.Cancelled = true;
    }

    private void OnSolutionChanged(Entity<HunterCharcoalMonitorComponent> ent, ref SolutionContainerChangedEvent args)
    {
        var chemicals = args.Solution;
        if (!chemicals.ContainsReagent(Charcoal, null) ||
            !TryComp<BloodstreamComponent>(ent.Owner, out var blood) ||
            args.SolutionId != blood.ChemicalSolutionName)
            return;

        _status.TryRemoveStatusEffect(ent.Owner, "StingBlindness");
        if (chemicals.GetTotalPrototypeQuantity("NightstalkerVenom") <= 0 ||
            !_solutions.ResolveSolution(ent.Owner, blood.ChemicalSolutionName, ref blood.ChemicalSolution))
            return;

        // Remove all Nightstalker venom before notifying listeners, so the next update has nothing left to remove.
        foreach (var (reagent, quantity) in chemicals.Contents.ToArray())
        {
            if (reagent.Prototype == "NightstalkerVenom")
                chemicals.RemoveReagent(reagent, quantity);
        }
        _solutions.UpdateChemicals(blood.ChemicalSolution.Value, needsReactionsProcessing: false);
    }
}
