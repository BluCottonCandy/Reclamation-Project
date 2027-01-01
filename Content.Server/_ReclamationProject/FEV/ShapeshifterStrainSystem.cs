// #Reclamation Project - FEV (shapeshifter strain) (user, 2026-12-22): 20u kills a Shapeshifter for good, after 30 seconds
// of tripping. (user, 2026-12-24): it kills every changeling, evolved ones and injector users too, whatever body, shape or slug
// they hide in. Only a Director survives it. It does nothing to anyone who isn't a changeling.
using Content.Server._ReclamationProject.Institute.Changeling;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Body.Components;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Shared._ReclamationProject.Hallucinations;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Drugs;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.FEV;

/// <summary>On a changeling's own body, whatever form they are in: they die when the time is up.</summary>
[RegisterComponent]
public sealed partial class ShapeshifterStrainComponent : Component
{
    [ViewVariables] public float Metabolized;
    [ViewVariables] public TimeSpan? DiesAt;
}

/// <summary>On the own body of a changeling the strain or a Hunter elixir killed: Last Resort and slug surgery don't work any more.</summary>
[RegisterComponent]
public sealed partial class ShapeshifterStrainDeathComponent : Component;

public sealed class ShapeshifterStrainSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedJitteringSystem _jitter = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly PolymorphSystem _morph = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;

    public const string Reagent = "FEVShapeshifterStrain";
    public static readonly TimeSpan TripTime = TimeSpan.FromSeconds(30);
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        // A full dose counts the moment it is in their blood, so changing shape right away doesn't help.
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SolutionContainerChangedEvent>(OnBlood);
        SubscribeLocalEvent<ChangelingCellsComponent, SolutionContainerChangedEvent>(OnBlood);
        SubscribeLocalEvent<ChangelingSlugComponent, SolutionContainerChangedEvent>(OnBlood);
        SubscribeLocalEvent<PolymorphedEntityComponent, SolutionContainerChangedEvent>(OnBlood);
        SubscribeLocalEvent<ShapeshifterStrainDeathComponent, MobStateChangedEvent>(OnRevived);
    }

    private void OnBlood<T>(Entity<T> ent, ref SolutionContainerChangedEvent args) where T : IComponent
    {
        if (TryComp<BloodstreamComponent>(ent, out var blood) && args.SolutionId == blood.ChemicalSolutionName &&
            args.Solution.GetTotalPrototypeQuantity(Reagent) > 0)
            Dose(ent, 0f);
    }

    private void OnRevived(Entity<ShapeshifterStrainDeathComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            RemCompDeferred<ShapeshifterStrainDeathComponent>(ent);
    }

    public bool Killed(EntityUid uid) => HasComp<ShapeshifterStrainDeathComponent>(OwnBody(uid));

    /// <summary>A changeling's own body, also when they are a slug, a creature, or in a borrowed body. Null for everyone else.</summary>
    public EntityUid? OwnBody(EntityUid uid)
    {
        if (HasComp<SkinWalkerPredatorComponent>(uid))
            return uid;
        if (TryComp<SkinWalkerCentaurComponent>(uid, out var centaur))
            return centaur.Original;
        if ((CompOrNull<ChangelingCellsComponent>(uid)?.State ?? CompOrNull<ChangelingSlugComponent>(uid)?.State) is { } state)
            return state.Original is { } real && !TerminatingOrDeleted(real) ? real : uid;
        return TryComp<PolymorphedEntityComponent>(uid, out var morph) && morph.Parent != uid ? OwnBody(morph.Parent) : null;
    }

    /// <summary>One metabolism tick. It starts as soon as a full dose is in them, not after all of it has been used up.</summary>
    public void Dose(EntityUid uid, float metabolized)
    {
        if (OwnBody(uid) is not { } own || TerminatingOrDeleted(own) || DirectorRace.Is(own, EntityManager))
            return;

        var strain = EnsureComp<ShapeshifterStrainComponent>(own);
        var left = 0f;
        if (TryComp<BloodstreamComponent>(uid, out var blood) &&
            _solutions.ResolveSolution(uid, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var chemicals))
            left = chemicals.GetTotalPrototypeQuantity(Reagent).Float(); // still includes this tick's share

        var full = strain.Metabolized + MathF.Max(left, metabolized) >= FEVStrainSystem.DoseSize - 0.01f;
        strain.Metabolized += metabolized;
        if (!full || strain.DiesAt != null)
            return;

        strain.DiesAt = _timing.CurTime + TripTime;
        _popup.PopupEntity(Loc.GetString("fev-strain-shapeshifter-start"), uid, uid, PopupType.LargeCaution);
        Trip(uid, strain.DiesAt.Value);
    }

    private void Trip(EntityUid uid, TimeSpan until)
    {
        EnsureComp<DrugHighComponent>(uid).Expires = until;
        _status.TryAddStatusEffect<SeeingRainbowsComponent>(uid, "SeeingRainbows", until - _timing.CurTime, true);
        _jitter.DoJitter(uid, TimeSpan.FromSeconds(2), true, 20f, 4f, true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _next)
            return;
        _next = now + TimeSpan.FromSeconds(1);

        // Their own body waits on a paused map while they are a deer or centaur, so look there too.
        var query = AllEntityQuery<ShapeshifterStrainComponent>();
        while (query.MoveNext(out var own, out var strain))
        {
            if (strain.DiesAt is not { } end)
                continue;

            var form = CurrentForm(own);
            if (now < end)
            {
                Trip(form, end);
                continue;
            }

            Kill(own, form);
            RemCompDeferred<ShapeshifterStrainComponent>(own);
        }
    }

    /// <summary>The body they are in right now. Bodies they left are paused, so these queries skip them.</summary>
    private EntityUid CurrentForm(EntityUid own)
    {
        var shapes = EntityQueryEnumerator<PolymorphedEntityComponent>();
        while (shapes.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && OwnBody(uid) == own)
                return uid;
        }

        var borrowed = EntityQueryEnumerator<ChangelingCellsComponent>();
        while (borrowed.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && OwnBody(uid) == own)
                return uid;
        }

        var slugs = EntityQueryEnumerator<ChangelingSlugComponent>();
        while (slugs.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && OwnBody(uid) == own)
                return uid;
        }
        return own;
    }

    /// <summary>A real death: no Hybernate, Last Resort or Restore afterwards (the same as a failed Hunter elixir).</summary>
    private void Kill(EntityUid own, EntityUid form)
    {
        // Out of a creature shape first. That can lead to a borrowed body or their own.
        if (HasComp<PolymorphedEntityComponent>(form))
            form = _morph.Revert((form, null)) ?? own;

        _popup.PopupEntity(Loc.GetString("fev-strain-shapeshifter-end"), form, form, PopupType.LargeCaution);
        var predator = CompOrNull<SkinWalkerPredatorComponent>(form);
        if (predator != null)
            predator.ElixirDeath = true;
        try
        {
            _mobs.ChangeMobState(form, MobState.Dead);
            Lethal(form);
        }
        finally
        {
            if (predator != null)
            {
                predator.ElixirDeath = false;
                predator.Sleeping = false;
            }
        }
        RemComp<SkinWalkerFeigningComponent>(form);
        EnsureComp<ShapeshifterStrainDeathComponent>(own);
    }

    /// <summary>
    /// Past their death limit even after their 20% armor, or the next hit would "revive" them. Cellular, because
    /// poison is capped at 100 on people.
    /// </summary>
    private void Lethal(EntityUid uid)
    {
        var lethal = _thresholds.TryGetDeadThreshold(uid, out var limit) ? limit.Value.Float() : 300f;
        _damage.TryChangeDamage(uid, new DamageSpecifier { DamageDict = { ["Cellular"] = lethal * 1.5f } }, ignoreResistances: true,
            canSever: false, doPartDamage: false);
    }
}
