using Content.Server._Misfits.Currency.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Implants;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Server.Store.Systems;

[UsedImplicitly]
public sealed partial class AddOperatorExchangeSpecial : JobSpecial
{
    [DataField(required: true)]
    public List<ProtoId<StoreCategoryPrototype>> Stock = new();

    public override void AfterEquip(EntityUid mob)
    {
        IoCManager.Resolve<IEntityManager>().System<StoreSystem>().IssueOperatorExchange(mob, Stock);
    }
}

public sealed partial class StoreSystem
{
    private const string OperatorCaps = "OperatorCaps";

    public void IssueOperatorExchange(EntityUid owner, List<ProtoId<StoreCategoryPrototype>> stock)
    {
        var implants = EntityManager.System<SharedSubdermalImplantSystem>();
        if (implants.AddImplant(owner, "OperatorExchangeImplant") is not { } implant)
            return;

        var store = Comp<StoreComponent>(implant);
        store.AccountOwner = owner;
        // Stock is assigned by the starting job. Trading dog tags cannot change it.
        store.Categories.UnionWith(stock);
        // Like HunterUplinkSystem, avoid resolving the NC store's similarly named UI key in YAML.
        _ui.SetUi(implant, StoreUiKey.Key, new InterfaceData("StoreBoundUserInterface", 0f, false));
    }

    private void RefreshOperatorCaps(StoreComponent store)
    {
        if (!store.CurrencyWhitelist.Contains(OperatorCaps) || store.AccountOwner is not { } owner)
            return;

        var caps = EntityManager.System<PersistentCurrencySystem>().GetCaps(owner);
        store.Balance[OperatorCaps] = Math.Min(caps, FixedPoint2.MaxValue.Int());
    }

    // The displayed balance is a snapshot. Debit the loaded wallet only after all purchase checks.
    private bool TryPayOperatorCaps(StoreComponent store, EntityUid buyer,
        IReadOnlyDictionary<ProtoId<CurrencyPrototype>, FixedPoint2> cost)
    {
        if (store.AccountOwner != buyer || cost.Count != 1 ||
            !cost.TryGetValue(OperatorCaps, out var price) || price <= 0 || price != price.Int())
            return false;

        return EntityManager.System<PersistentCurrencySystem>().TryAdjustContractBottlecaps(buyer, -price.Int());
    }
}
