using Content.Server.Store.Systems;

namespace Content.Server.Store.Components;

/// <summary>
///     Keeps track of entities bought from stores for refunds, especially useful if entities get deleted before they can be refunded.
/// </summary>
[RegisterComponent, Access(typeof(StoreSystem))]
public sealed partial class StoreRefundComponent : Component
{
    // A saved item may load without its store. The store restores this link from BoughtEntities.
    [ViewVariables]
    public EntityUid? StoreEntity;

    // Consume old map-local IDs as text so the loader never tries to resolve a missing store.
    [DataField("storeEntity", readOnly: true)]
    private string? LegacyStoreEntity
    {
        get => null;
        set { }
    }
}
