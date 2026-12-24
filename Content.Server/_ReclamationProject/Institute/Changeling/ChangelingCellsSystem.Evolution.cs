// #Reclamation Project - Evolution (user, 2026-12-24): a normal Shapeshifter pays 1000 DNA to become an advanced one.
// They keep everything they already bought, gain what the injector gives, and lose the normal one's weaknesses.
using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.FEV;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared._Misfits.Genetics.Abilities;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem
{
    /// <summary>What they haven't bought yet costs a quarter afterwards: the injector's own prices.</summary>
    public const float EvolvedPrice = 0.25f;

    private void InitializeEvolution()
    {
        SubscribeLocalEvent<SkinWalkerPredatorComponent, SkinWalkerBuyEvolutionEvent>(OnEvolve);
        // Being Hunter quarry also let them ignore slowdowns. They keep that part.
        SubscribeLocalEvent<SkinWalkerPredatorComponent, RefreshMovementSpeedModifiersEvent>(OnEvolvedSpeed);
        SubscribeLocalEvent<ChangelingCellsComponent, RefreshMovementSpeedModifiersEvent>(OnEvolvedSpeedAway);
    }

    /// <summary>An injector user, or a Shapeshifter who evolved.</summary>
    public bool IsAdvanced(EntityUid uid) =>
        TryComp<ChangelingCellsComponent>(uid, out var cells) ? !cells.State.Weak : CompOrNull<SkinWalkerPredatorComponent>(uid)?.Evolved == true;

    private void OnEvolvedSpeed(Entity<SkinWalkerPredatorComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Evolved)
            args.IgnoreSlowdowns = true;
    }

    private void OnEvolvedSpeedAway(Entity<ChangelingCellsComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.State is { Shapeshifter: true, Evolved: true })
            args.IgnoreSlowdowns = true;
    }

    private void OnEvolve(Entity<SkinWalkerPredatorComponent> ent, ref SkinWalkerBuyEvolutionEvent args)
    {
        var (uid, predator) = ent;
        if (predator.Evolved)
            return;

        _shifters.DropCloak(predator);
        _actions.ClearCooldown(predator.ChameleonAction);
        _shifters.BecomeEvolved(uid, predator);

        var bought = EnsureComp<ChangelingAdaptationsComponent>(uid).Bought;
        bought.Add(SkinWalkerSystem.ShapesAbility);
        Adapt(uid, bought);
        Strengthen(uid, EnsureComp<PoisonGlandComponent>(uid).Store);
        _actions.AddAction(uid, ref predator.SenseAction, "ActionChangelingCellsSense");
        if (TryComp<StoreComponent>(predator.Organ, out var store))
            EvolveShop(store, predator);

        _audio.PlayPvs(Shift, uid);
        _popup.PopupEntity(Loc.GetString("skin-walker-evolved"), uid, uid, PopupType.Large);
    }

    /// <summary>Bought in a borrowed body: their real body and this one both evolve.</summary>
    private void OnEvolveAway(Entity<ChangelingCellsComponent> ent, ref SkinWalkerBuyEvolutionEvent args)
    {
        var state = ent.Comp.State;
        if (AwayFrom(ent) is not { } original || state.Evolved || !TryComp<SkinWalkerPredatorComponent>(original, out var predator))
            return;
        RaiseLocalEvent(original, args);

        if (ent.Comp.Actions.TryGetValue("Chameleon", out var action) && TryComp<ChameleonInvisibilityActionComponent>(action, out var cloak))
        {
            EntityManager.System<ChameleonInvisibilityActionSystem>().Deactivate((action, cloak), recharge: false);
            _actions.ClearCooldown(action);
        }
        state.Evolved = true;
        (state.Faces, state.Forms, state.Current) = (predator.Faces, predator.Forms, 0);
        Strengthen(ent, state.Gland);
        Grant(ent);
        _popup.PopupEntity(Loc.GetString("skin-walker-evolved"), ent, ent, PopupType.Large);
    }

    private void Strengthen(EntityUid uid, GlandStore gland)
    {
        RemComp<CryptidQuarryComponent>(uid); // Hunter weapons do nothing special to them any more
        EnsureComp<EffortlessInvisibilityComponent>(uid);
        // The bigger gland that chems go straight into, and that never overflows.
        gland.Size = PoisonGlandSystem.InjectorSize;
        RemComp<PoisonGlandComponent>(uid);
        _gland.Give(uid, gland);
        EntityManager.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(uid);
    }

    private void EvolveShop(StoreComponent store, SkinWalkerPredatorComponent predator)
    {
        foreach (var listing in store.FullListingsCatalog)
        {
            // Evolution already gives these two, and better.
            if (listing.ID is "SkinWalkerBuyRegeneration" or "SkinWalkerBuyShapes" && listing.PurchaseAmount == 0)
                listing.PurchaseAmount = 1;
            if (listing.ID == "SkinWalkerBuyChameleon")
                listing.Description = "skin-walker-chameleon-evolved-desc";
            // What only advanced ones can buy already has its final price.
            if (listing.ProductEvent == null || !listing.Categories.Contains("SkinWalkerEvolution") ||
                listing.Conditions?.Any(condition => condition is AdvancedChangelingCondition) == true ||
                !listing.OriginalCost.TryGetValue(Dna, out var cost))
                continue;
            listing.AddCostModifier("Evolution", new Dictionary<ProtoId<CurrencyPrototype>, FixedPoint2> { [Dna] = -cost * (1f - EvolvedPrice) });
        }
    }

    /// <summary>After turning into a creature, a deer or a centaur: a normal Shapeshifter stays quarry, an advanced one keeps the gland.</summary>
    internal void FinishForm(EntityUid body, EntityUid form)
    {
        KeepLanguages(form, _languages.GetUnderstoodLanguages(body), []);
        if (!IsAdvanced(body))
        {
            if (HasComp<SkinWalkerPredatorComponent>(body))
                EnsureComp<CryptidQuarryComponent>(form); // Hunter weapons still know what they are
            return;
        }
        RemComp<CryptidQuarryComponent>(form);
        if (TryComp<PoisonGlandComponent>(body, out var gland))
            _gland.Give(form, gland.Store); // poison doesn't hurt an advanced changeling in any shape
    }

    /// <summary>The Shapeshifter strain killed them. No changeling power brings them back from that.</summary>
    private bool StrainKilled(EntityUid uid) => EntityManager.System<ShapeshifterStrainSystem>().Killed(uid);
}
