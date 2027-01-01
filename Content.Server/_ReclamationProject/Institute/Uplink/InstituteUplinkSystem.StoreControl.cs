using System.Linq;
using System.Text.Json;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Institute.Uplink;

// #Reclamation Project - store control (user, 2026-12-22):
//   - the Director locks items; buying a locked item asks the Director, who approves or denies it. No points are taken
//     until the item is really bought, and one approval is good for one purchase;
//   - the Director and Division Heads read a log of what everyone bought this round;
//   - the Director race trades caps for Research Points from the network window.
// The list of locked items is saved to the server's data folder, like the Director's stock.
public sealed partial class InstituteUplinkSystem
{
    [Dependency] private readonly InstituteResearchDataSystem _research = default!;

    public static readonly ResPath LocksPath = new("/institute_store_locks.json");
    private const int MaxLog = 300;

    /// <summary>Items that start out locked (user, 2026-12-29). Once the Director frees one, it stays free.</summary>
    private static readonly string[] LockedByDefault = { "InstituteUplinkCloakChip" };

    // How the saved list remembers that the Director freed one of those.
    private const string FreedMark = "freed:";

    private HashSet<string>? _locks;
    private readonly List<PurchaseRequest> _purchaseRequests = new();
    private readonly HashSet<(EntityUid Mind, string Listing)> _purchaseApprovals = new();
    private readonly List<InstituteBuyLogEntry> _buyLog = new();
    private int _nextPurchaseRequest = 1;

    private sealed record PurchaseRequest(int Id, EntityUid Mind, string Listing, string Item, int Price);

    private void InitializeStoreControl()
    {
        SubscribeLocalEvent<InstituteUplinkComponent, StoreBuyAttemptEvent>(OnBuyAttempt);
        SubscribeLocalEvent<InstituteUplinkComponent, StoreGetLocksEvent>(OnGetLocks);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _purchaseRequests.Clear();
            _purchaseApprovals.Clear();
            _buyLog.Clear();
        });
        SubscribeNetworkEvent<InstituteLockItemEvent>(OnLockItem);
        SubscribeNetworkEvent<InstituteAnswerPurchaseEvent>(OnAnswerPurchase);
        SubscribeNetworkEvent<InstituteTradeCapsEvent>(OnTradeCaps);
    }

    /// <summary>The Director job, or the Director race in any job.</summary>
    private bool IsDirectorViewer(ICommonSession session, InstituteMemberComponent member)
    {
        return member.Job == Director || session.AttachedEntity is { } body && IsDirectorRace(body);
    }

    private bool IsDirectorMind(EntityUid mind)
    {
        return TryComp<InstituteMemberComponent>(mind, out var member) && member.Job == Director ||
               TryComp<Content.Shared.Mind.MindComponent>(mind, out var comp) && comp.OwnedEntity is { } body && IsDirectorRace(body);
    }

    #region Locks and approval

    private HashSet<string> Locks()
    {
        if (_locks != null)
            return _locks;

        _locks = new HashSet<string>();
        try
        {
            if (_resources.UserData.Exists(LocksPath))
            {
                using var reader = _resources.UserData.OpenText(LocksPath);
                _locks = JsonSerializer.Deserialize<HashSet<string>>(reader.ReadToEnd()) ?? new();
            }
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't read the Institute's locked items from {LocksPath}: {e}");
        }

        foreach (var listing in LockedByDefault)
        {
            if (!_locks.Remove(FreedMark + listing))
                _locks.Add(listing);
        }
        return _locks;
    }

    public bool IsLocked(string listing) => Locks().Contains(listing);

    public void SetLocked(string listing, bool locked)
    {
        if (!(locked ? Locks().Add(listing) : Locks().Remove(listing)))
            return;

        // Freed: nobody has to wait for it anymore.
        if (!locked)
            _purchaseRequests.RemoveAll(r => r.Listing == listing);

        try
        {
            using var writer = _resources.UserData.OpenWriteText(LocksPath);
            writer.Write(JsonSerializer.Serialize(Locks().Concat(LockedByDefault.Where(l => !IsLocked(l)).Select(l => FreedMark + l))));
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't save the Institute's locked items to {LocksPath}: {e}");
        }
        RefreshStoreWindows();
    }

    private void RefreshStoreWindows()
    {
        var query = EntityQueryEnumerator<InstituteUplinkComponent, StoreComponent>();
        while (query.MoveNext(out var uid, out _, out var store))
            _store.UpdateUserInterface(null, uid, store);
    }

    private bool NeedsApproval(EntityUid buyer, string listing, out EntityUid mind)
    {
        mind = default;
        if (!IsLocked(listing) || IsDirectorRace(buyer))
            return false;
        return !_minds.TryGetMind(buyer, out mind, out _) ||
               !IsDirectorMind(mind) && !_purchaseApprovals.Contains((mind, listing));
    }

    private void OnGetLocks(Entity<InstituteUplinkComponent> ent, ref StoreGetLocksEvent args)
    {
        if (!TryComp<StoreComponent>(ent, out var store) || store.AccountOwner is not { } owner)
            return;
        foreach (var listing in Locks())
        {
            if (NeedsApproval(owner, listing, out _))
                args.Locked.Add(listing);
        }
    }

    private void OnBuyAttempt(Entity<InstituteUplinkComponent> ent, ref StoreBuyAttemptEvent args)
    {
        var id = args.Listing.ID;
        if (!NeedsApproval(args.Buyer, id, out var mind))
            return;

        args.Cancelled = true;
        if (!mind.Valid)
            return;
        if (_purchaseRequests.Any(r => r.Mind == mind && r.Listing == id))
        {
            _popup.PopupEntity(Loc.GetString("institute-store-already-asked"), args.Buyer, args.Buyer);
            return;
        }

        var item = ListingLocalisationHelpers.GetLocalisedNameOrEntityName(args.Listing, _proto);
        var price = Price(args.Listing);
        _purchaseRequests.Add(new PurchaseRequest(_nextPurchaseRequest++, mind, id, item, price));
        _popup.PopupEntity(Loc.GetString("institute-store-asked", ("item", item)), args.Buyer, args.Buyer);

        var text = Loc.GetString("institute-store-request", ("name", MindName(mind)), ("item", item), ("price", price));
        var query = EntityQueryEnumerator<InstituteMemberComponent>();
        while (query.MoveNext(out var other, out _))
        {
            if (IsDirectorMind(other))
                Message(other, text);
        }
    }

    private void OnLockItem(InstituteLockItemEvent msg, EntitySessionEventArgs args)
    {
        if (!TryGetViewer(args.SenderSession, out var mind, out var viewer) || !IsDirectorViewer(args.SenderSession, viewer) ||
            MemberStore(mind, out _) is not { } store || ShopItems(store).FirstOrDefault(l => l.ID == msg.Listing) is not { } listing)
            return;

        SetLocked(listing.ID, msg.Locked);
        SendState(args.SenderSession, Loc.GetString(msg.Locked ? "institute-store-now-locked" : "institute-store-now-free",
            ("item", ListingLocalisationHelpers.GetLocalisedNameOrEntityName(listing, _proto))));
    }

    private void OnAnswerPurchase(InstituteAnswerPurchaseEvent msg, EntitySessionEventArgs args)
    {
        if (!TryGetViewer(args.SenderSession, out _, out var viewer) || !IsDirectorViewer(args.SenderSession, viewer))
            return;
        AnswerPurchase(msg.Id, msg.Approve);
        SendState(args.SenderSession);
    }

    /// <summary>Approve (good for one purchase) or deny a request, and tell whoever asked.</summary>
    public bool AnswerPurchase(int id, bool approve)
    {
        if (_purchaseRequests.FirstOrDefault(r => r.Id == id) is not { } request)
            return false;

        _purchaseRequests.Remove(request);
        if (approve)
            _purchaseApprovals.Add((request.Mind, request.Listing));
        Message(request.Mind, Loc.GetString(approve ? "institute-store-approved" : "institute-store-denied", ("item", request.Item)));
        RefreshStoreWindows();
        return true;
    }

    public IReadOnlyList<(int Id, string Listing)> PurchaseRequests => _purchaseRequests.Select(r => (r.Id, r.Listing)).ToList();

    #endregion

    #region Buy log

    public IReadOnlyList<InstituteBuyLogEntry> BuyLog => _buyLog;

    private void LogPurchase(StoreBuyFinishedEvent args)
    {
        var name = Name(args.Buyer);
        if (_minds.TryGetMind(args.Buyer, out var mind, out _))
        {
            name = MindName(mind);
            _purchaseApprovals.Remove((mind, args.PurchasedItem.ID)); // one approval, one purchase
        }

        _buyLog.Add(new InstituteBuyLogEntry
        {
            Time = _ticker.RoundDuration(),
            Buyer = name,
            Item = ListingLocalisationHelpers.GetLocalisedNameOrEntityName(args.PurchasedItem, _proto),
            Price = Price(args.PurchasedItem),
        });
        if (_buyLog.Count > MaxLog)
            _buyLog.RemoveAt(0);
    }

    #endregion

    private static int Price(ListingDataWithCostModifiers listing)
        => listing.Cost.TryGetValue(Currency, out var cost) ? cost.Int() : 0;

    private string MindName(EntityUid mind)
        => CompOrNull<Content.Shared.Mind.MindComponent>(mind)?.CharacterName ?? Loc.GetString("institute-uplink-unknown");

    private static IEnumerable<ListingDataWithCostModifiers> ShopItems(StoreComponent store)
        => store.FullListingsCatalog.Where(l => l.ProductEvent is not OpenInstituteNetworkEvent && l.Categories.Overlaps(store.Categories));

    private void OnTradeCaps(InstituteTradeCapsEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } body)
            return;
        var points = _research.TradeAnyCaps(body, msg.Caps);
        SendState(args.SenderSession, points > 0
            ? Loc.GetString("institute-trade-caps-done", ("caps", points * InstituteResearchDataSystem.CapsPerResearchPoint), ("points", points))
            : Loc.GetString("institute-trade-caps-failed", ("rate", InstituteResearchDataSystem.CapsPerResearchPoint)));
    }

    private void FillStoreState(InstituteNetworkStateEvent state, ICommonSession session, EntityUid mind, InstituteMemberComponent viewer)
    {
        if (session.AttachedEntity is { } body && Content.Shared._ReclamationProject.Institute.Director.DirectorRace.Is(body, EntityManager))
        {
            state.CanTradeCaps = true;
            state.CapsPerPoint = InstituteResearchDataSystem.CapsPerResearchPoint;
            (state.CapsCarried, state.CapsSaved) = _research.CountCaps(body);
        }

        state.CanReadBuyLog = state.IsDirector || IsDivisionHead(viewer.Job.Id);
        if (state.CanReadBuyLog)
            state.BuyLog = Enumerable.Reverse(_buyLog).ToList();

        if (!state.IsDirector || MemberStore(mind, out _) is not { } store)
            return;

        state.Locks = ShopItems(store).Select(l => new InstituteLockEntry
            {
                Listing = l.ID,
                Name = ListingLocalisationHelpers.GetLocalisedNameOrEntityName(l, _proto),
                Price = Price(l),
                Locked = IsLocked(l.ID),
            })
            .OrderByDescending(e => e.Locked).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        state.PurchaseRequests = _purchaseRequests.Select(r => new InstitutePurchaseRequestEntry
        {
            Id = r.Id,
            Buyer = MindName(r.Mind),
            Item = r.Item,
            Price = r.Price,
        }).ToList();
    }
}
