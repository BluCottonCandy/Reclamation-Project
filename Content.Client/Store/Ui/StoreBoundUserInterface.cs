using Content.Shared.Store;
using JetBrains.Annotations;
using System.Linq;
using Content.Shared.Store.Components;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client.Store.Ui;

[UsedImplicitly]
public sealed class StoreBoundUserInterface : BoundUserInterface
{
    private IPrototypeManager _prototypeManager = default!;

    [ViewVariables]
    private StoreMenu? _menu;

    [ViewVariables]
    private string _search = string.Empty;

    [ViewVariables]
    private HashSet<ListingDataWithCostModifiers> _listings = new();

    public StoreBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        // The engine checks IsOpened before delivering state updates or sending a close.
        base.Open();
        _prototypeManager = IoCManager.Resolve<IPrototypeManager>();
        _menu = this.CreateWindow<StoreMenu>();
        _menu.SellAllRequested += () => SendMessage(new HunterTradeRequest(sellAll: true));
        _menu.TradeRequested += item => SendMessage(new HunterTradeRequest(item));
        if (EntMan.TryGetComponent<StoreComponent>(Owner, out var store))
            _menu.Title = Loc.GetString(store.Name);

        _menu.OnListingButtonPressed += (_, listing) =>
        {
            SendMessage(new StoreBuyListingMessage(listing.ID));
        };

        _menu.OnCategoryButtonPressed += (_, category) =>
        {
            _menu.CurrentCategory = category;
            _menu.SetSearch(null); // #Reclamation Project - clicking a tab shows just that tab
            if (category == StoreMenu.SellCategory)
                SendMessage(new HunterTradeRequest());
            _menu?.UpdateListing();
        };

        _menu.OnWithdrawAttempt += (_, type, amount) =>
        {
            SendMessage(new StoreRequestWithdrawMessage(type, amount));
        };

        _menu.SearchTextUpdated += (_, search) =>
        {
            _search = search.Trim().ToLowerInvariant();
            UpdateListingsWithSearchFilter();
        };

        _menu.OnRefundAttempt += (_) =>
        {
            SendMessage(new StoreRequestRefundMessage());
        };
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is HunterTradeOffers offers)
            _menu?.SetTradeOffers(offers);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        switch (state)
        {
            case StoreUpdateState msg:
                _listings = msg.Listings;
                _menu?.SetLocked(msg.Locked); // #Reclamation Project

                _menu?.UpdateBalance(msg.Balance);

                UpdateListingsWithSearchFilter();
                _menu?.SetFooterVisibility(msg.ShowFooter);
                _menu?.UpdateRefund(msg.AllowRefund);
                break;
        }
    }

    private void UpdateListingsWithSearchFilter()
    {
        if (_menu == null)
            return;

        // #Reclamation Project - Institute uplink search (user, 2026-12-22): looks in every tab at once, any word order,
        // tab names count too, and the best name matches come first.
        if (_menu.Balance.ContainsKey("ResearchPoint"))
        {
            var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = words.Length == 0 ? _listings.ToList() : _listings.Where(l => Matches(l, words)).ToList();
            _menu.SetSearch(words.Length == 0 ? null : l => Score(l, words));
            _menu.PopulateStoreCategoryButtons(words.Length == 0 ? _listings : found.ToHashSet());
            _menu.UpdateListing(found);
            return;
        }

        var filteredListings = new HashSet<ListingDataWithCostModifiers>(_listings);
        if (!string.IsNullOrEmpty(_search))
        {
            filteredListings.RemoveWhere(listingData => !ListingLocalisationHelpers.GetLocalisedNameOrEntityName(listingData, _prototypeManager).Trim().ToLowerInvariant().Contains(_search) &&
                                                        !ListingLocalisationHelpers.GetLocalisedDescriptionOrEntityDescription(listingData, _prototypeManager).Trim().ToLowerInvariant().Contains(_search));
        }
        _menu.PopulateStoreCategoryButtons(filteredListings);
        _menu.UpdateListing(filteredListings.ToList());
    }

    private string ListingName(ListingDataWithCostModifiers listing)
        => ListingLocalisationHelpers.GetLocalisedNameOrEntityName(listing, _prototypeManager).ToLowerInvariant();

    private bool Matches(ListingDataWithCostModifiers listing, string[] words)
    {
        var text = ListingName(listing) + " " +
                   ListingLocalisationHelpers.GetLocalisedDescriptionOrEntityDescription(listing, _prototypeManager).ToLowerInvariant() + " " +
                   string.Join(' ', listing.Categories.Select(c => Loc.GetString(_prototypeManager.Index(c).Name).ToLowerInvariant()));
        return words.All(text.Contains);
    }

    /// <summary>Lower comes first: name starts with the search, then every word is in the name, then the rest.</summary>
    private int Score(ListingDataWithCostModifiers listing, string[] words)
    {
        var name = ListingName(listing);
        return name.StartsWith(_search) ? 0 : words.All(name.Contains) ? 1 : 2;
    }
}
