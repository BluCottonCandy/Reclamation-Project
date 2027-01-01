namespace Content.Shared.Store;


/// <summary>
/// Event of successfully finishing purchase in store (<see cref="StoreSystem"/>.
/// </summary>
/// <param name="StoreUid">EntityUid on which store is placed.</param>
/// <param name="PurchasedItem">ListingItem that was purchased.</param>
[ByRefEvent]
public readonly record struct StoreBuyFinishedEvent(
    EntityUid Buyer,
    EntityUid StoreUid,
    ListingDataWithCostModifiers PurchasedItem
);

/// <summary>
/// #Reclamation Project - raised on the store when everything is ready to buy, before any points are taken.
/// Cancelled = nothing is bought.
/// </summary>
[ByRefEvent]
public record struct StoreBuyAttemptEvent(EntityUid Buyer, EntityUid StoreUid, ListingDataWithCostModifiers Listing, bool Cancelled = false);

/// <summary>#Reclamation Project - raised on the store to fill in the listing ids that need approval for its owner.</summary>
[ByRefEvent]
public readonly record struct StoreGetLocksEvent(HashSet<string> Locked);
