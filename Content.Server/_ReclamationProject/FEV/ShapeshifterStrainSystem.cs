// #Reclamation Project - FEV (shapeshifter strain) (user, 2026-12-22): 20u kills a Shapeshifter for good, after 30 seconds
// of tripping. It does nothing to anyone else, and nothing to people using the Institute's changeling injector.
using Content.Server._ReclamationProject.Institute.Changeling;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Body.Components;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Shared._ReclamationProject.Hallucinations;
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

/// <summary>On a Shapeshifter's own body, whatever form they are in: they die when the time is up.</summary>
[RegisterComponent]
public sealed partial class ShapeshifterStrainComponent : Component
{
    [ViewVariables] public float Metabolized;
    [ViewVariables] public TimeSpan? DiesAt;
}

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
    [Dependency] private readonly ChangelingCellsSystem _cells = default!;

    public const string Reagent = "FEVShapeshifterStrain";
    public static readonly TimeSpan TripTime = TimeSpan.FromSeconds(30);
    private TimeSpan _next;

    /// <summary>The Shapeshifter's own body, also when they are a deer or a centaur. Null for everyone else.</summary>
    private EntityUid? OwnBody(EntityUid uid)
    {
        if (HasComp<SkinWalkerPredatorComponent>(uid))
            return uid;
        if (TryComp<SkinWalkerCentaurComponent>(uid, out var centaur))
            return centaur.Original;
        if (_cells.AwayFrom(uid) is { } away) // a slug, or in a borrowed body
            return away;
        return TryComp<PolymorphedEntityComponent>(uid, out var morph) && HasComp<SkinWalkerPredatorComponent>(morph.Parent) ? morph.Parent : null;
    }

    /// <summary>One metabolism tick. It starts as soon as a full dose is in them, not after all of it has been used up.</summary>
    public void Dose(EntityUid uid, float metabolized)
    {
        if (OwnBody(uid) is not { } own || TerminatingOrDeleted(own))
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
        var query = AllEntityQuery<ShapeshifterStrainComponent, SkinWalkerPredatorComponent>();
        while (query.MoveNext(out var own, out var strain, out var predator))
        {
            if (strain.DiesAt is not { } end)
                continue;

            var form = CurrentForm(own);
            if (now < end)
            {
                Trip(form, end);
                continue;
            }

            Kill(own, form, predator);
            RemCompDeferred<ShapeshifterStrainComponent>(own);
        }
    }

    private EntityUid CurrentForm(EntityUid own)
    {
        var query = EntityQueryEnumerator<PolymorphedEntityComponent>();
        while (query.MoveNext(out var uid, out var morph))
        {
            if (morph.Parent == own && !TerminatingOrDeleted(uid))
                return uid;
        }

        var borrowed = EntityQueryEnumerator<ChangelingCellsComponent>();
        while (borrowed.MoveNext(out var uid, out _))
        {
            if (_cells.AwayFrom(uid) == own && !TerminatingOrDeleted(uid))
                return uid;
        }
        var slugs = EntityQueryEnumerator<ChangelingSlugComponent>();
        while (slugs.MoveNext(out var uid, out _))
        {
            if (_cells.AwayFrom(uid) == own && !TerminatingOrDeleted(uid))
                return uid;
        }
        return own;
    }

    /// <summary>A real death: no Hybernate afterwards (the same as a failed Hunter elixir).</summary>
    private void Kill(EntityUid own, EntityUid form, SkinWalkerPredatorComponent predator)
    {
        if (_cells.AwayFrom(form) == own)
        {
            // Dead in a borrowed body or as a slug: Restore and Last Resort don't work for the dead.
            _popup.PopupEntity(Loc.GetString("fev-strain-shapeshifter-end"), form, form, PopupType.LargeCaution);
            _mobs.ChangeMobState(form, MobState.Dead);
            Lethal(form);
            return;
        }

        if (form != own)
            _morph.Revert((form, null));

        _popup.PopupEntity(Loc.GetString("fev-strain-shapeshifter-end"), own, own, PopupType.LargeCaution);
        predator.ElixirDeath = true;
        try
        {
            _mobs.ChangeMobState(own, MobState.Dead);
            Lethal(own);
        }
        finally
        {
            predator.ElixirDeath = false;
        }
        predator.Sleeping = false;
        RemComp<SkinWalkerFeigningComponent>(own);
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
