using System.Linq;
using Robust.Shared.Prototypes;
using Content.Server._NC.Trade;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Shared._NC.Trade;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.IdentityManagement;
using Content.Shared.Lock;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Verbs;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeRelicBuyerComponent : Component
{
    [DataField] public List<EntProtoId> CatalogRelics = new();
    public readonly List<ScribeRelicOffer> Offers = new();
    [DataField] public int BasePrice = 25;
    [DataField] public int FullyResearchedPrice = 250;
}

public readonly record struct ScribeRelicOffer(NetEntity Relic, string Prototype, int Price)
{
    public const string Prefix = "scribe-relic/";
    public string ListingId => $"{Prefix}{Relic}/{Price}";
}

public sealed class ScribeRelicBuyerSystem : EntitySystem
{
    [Dependency] private readonly ArtifactSystem _artifacts = default!;
    [Dependency] private readonly NcStoreCurrencySystem _currency = default!;
    [Dependency] private readonly NcStoreSystem _store = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeRelicBuyerComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(EntityUid uid, ScribeRelicBuyerComponent buyer, GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract ||
            !TryComp<NcStoreComponent>(uid, out var store) || !_store.CanUseStore(uid, store, args.User) ||
            !_hands.TryGetActiveItem(args.User, out var held) || !TryQuote(held.Value, buyer, out var offer))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("bos-scribe-relic-sell", ("relic", Identity.Entity(GetEntity(offer.Relic), EntityManager)), ("caps", offer.Price)),
            Act = () => TrySell(uid, buyer, args.User, offer.ListingId),
        });
    }

    private bool TryQuote(EntityUid item, ScribeRelicBuyerComponent buyer, out ScribeRelicOffer offer)
    {
        offer = default;
        if (HasComp<ScribeRelicCaseComponent>(item))
        {
            if (!TryComp<LockComponent>(item, out var latch) || latch.Locked ||
                !TryComp<StorageComponent>(item, out var storage) || storage.Container.ContainedEntities.Count != 1)
                return false;

            item = storage.Container.ContainedEntities[0];
        }

        if (!HasComp<ScribeRelicComponent>(item) || !TryComp<ArtifactComponent>(item, out var artifact))
            return false;

        if (MetaData(item).EntityPrototype is not {} prototype)
            return false;

        var total = _artifacts.GetLifetimeResearchPointValue(item, artifact);
        var price = buyer.BasePrice;
        if (total > 0)
        {
            var earned = Math.Clamp((long) artifact.ConsumedPoints, 0, total);
            price += (int) ((earned * (buyer.FullyResearchedPrice - buyer.BasePrice) + total / 2) / total);
        }

        offer = new ScribeRelicOffer(GetNetEntity(item), prototype.ID, price);
        return true;
    }

    private IEnumerable<ScribeRelicOffer> HeldOffers(EntityUid seller, ScribeRelicBuyerComponent buyer)
    {
        foreach (var item in _hands.EnumerateHeld(seller))
        {
            if (TryQuote(item, buyer, out var offer))
                yield return offer;
        }
    }

    public bool RefreshOffers(EntityUid seller, ScribeRelicBuyerComponent buyer)
    {
        var current = HeldOffers(seller, buyer).ToList();
        if (buyer.Offers.SequenceEqual(current))
            return false;

        buyer.Offers.Clear();
        buyer.Offers.AddRange(current);
        return true;
    }

    public void AddCatalogListings(ScribeRelicBuyerComponent buyer, List<StoreListingStaticData> listings)
    {
        var category = Loc.GetString("bos-scribe-relic-category");
        foreach (var offer in buyer.Offers)
            listings.Add(new(offer.ListingId, StoreMode.Sell, category, offer.Prototype, offer.Price, "Caps", 1));

        // Keep the three standard models visible even when the shopper has nothing to sell.
        foreach (var model in buyer.CatalogRelics)
        {
            if (!buyer.Offers.Any(offer => offer.Prototype == model.Id))
                listings.Add(new($"{ScribeRelicOffer.Prefix}{model.Id}", StoreMode.Sell, category, model.Id, buyer.BasePrice, "Caps", 1));
        }
    }

    public bool TrySell(EntityUid vendor, ScribeRelicBuyerComponent buyer, EntityUid seller, string listingId)
    {
        if (!_interaction.InRangeUnobstructed(seller, vendor) || !TryComp<NcStoreComponent>(vendor, out var store) ||
            !_store.CanUseStore(vendor, store, seller))
            return false;

        foreach (var offer in HeldOffers(seller, buyer))
        {
            if (offer.ListingId != listingId)
                continue;

            Del(GetEntity(offer.Relic));
            _currency.GiveCurrency(seller, "Caps", offer.Price);
            _popup.PopupEntity(Loc.GetString("bos-scribe-relic-sold", ("caps", offer.Price)), vendor, seller);
            return true;
        }

        return false;
    }
}
