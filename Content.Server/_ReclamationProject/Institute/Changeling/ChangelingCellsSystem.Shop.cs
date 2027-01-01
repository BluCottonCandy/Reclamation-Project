// #Reclamation Project - a Shapeshifter can open their DNA shop in a borrowed body too (user, 2026-12-23).
// It is the same shop: the DNA and what was already bought are shared with their real body.
using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Popups;
using Content.Shared.Store.Components;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem
{
    public const string BorrowedShop = "SkinWalkerBorrowedShop";

    private void InitializeBorrowedShop()
    {
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyDeerEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyChameleonEvent>(OnBuyChameleonAway);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyBlindingStingEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyPoisonStingEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyStingEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyRegrowEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyBladeEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyRegenerationEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyArmorEvent>(ForRealBody);
        SubscribeLocalEvent<ChangelingCellsComponent, SkinWalkerBuyEvolutionEvent>(OnEvolveAway);
    }

    private void ShareShop(Entity<ChangelingCellsComponent> ent, StoreComponent store)
    {
        if (CompOrNull<SkinWalkerPredatorComponent>(ent.Comp.State.Original)?.Organ is not { } organ ||
            !TryComp<StoreComponent>(organ, out var real))
            return;
        store.Balance = real.Balance;
        store.FullListingsCatalog = real.FullListingsCatalog;
    }

    /// <summary>These change the Shapeshifter's own body, so they wait there.</summary>
    private void ForRealBody<T>(Entity<ChangelingCellsComponent> ent, ref T args) where T : EntityEventArgs
    {
        if (AwayFrom(ent) is not { } original || !HasComp<SkinWalkerPredatorComponent>(original))
            return;
        RaiseLocalEvent(original, args);
        _popup.PopupEntity(Loc.GetString("changeling-cells-shop-waits"), ent, ent, PopupType.Medium);
    }

    private void OnBuyChameleonAway(Entity<ChangelingCellsComponent> ent, ref SkinWalkerBuyChameleonEvent args)
    {
        if (AwayFrom(ent) is not { } original || !HasComp<SkinWalkerPredatorComponent>(original))
            return;
        RaiseLocalEvent(original, args);
        Grant(ent); // Chameleon Skin works in a borrowed body right away
    }
}
