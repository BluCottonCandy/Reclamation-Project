using System.Linq;
using Content.Shared.Verbs;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Server.Nutrition.Components;
using Content.Server.Popups;
using Content.Server.Stack;
using Content.Server.Store.Systems;
using Content.Server.StoreDiscount.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Roles;
using Content.Shared.Stacks;
using Content.Shared.Store.Components;
using Content.Shared.Store;
using Robust.Server.GameObjects;
using Robust.Shared.Utility;
using JetBrains.Annotations;

namespace Content.Server._ReclamationProject.Cryptids;

[UsedImplicitly]
public sealed partial class AddHunterUplinkSpecial : JobSpecial
{
    public override void AfterEquip(EntityUid mob)
    {
        IoCManager.Resolve<IEntityManager>().System<HunterUplinkSystem>().Issue(mob);
    }
}

[RegisterComponent]
public sealed partial class HunterUplinkComponent : Component { }

[RegisterComponent]
public sealed partial class ZetanBlasterComponent : Component { }

[RegisterComponent]
public sealed partial class HunterBountyComponent : Component
{
    public int Units;
    public int Value;
}

[ByRefEvent]
public readonly record struct QuarryButcheredEvent(IReadOnlyList<EntityUid> Drops);

public sealed partial class HunterUplinkSystem : EntitySystem
{
    [Dependency] private readonly BatterySystem _battery = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private StoreSystem _stores = default!;
    [Dependency] private StoreDiscountSystem _discounts = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private StackSystem _stacks = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private PopupSystem _popup = default!;

    public const string Currency = "HunterPoint";
    private const int SilverBarPrice = 15;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HunterBadgeComponent, Content.Shared._ReclamationProject.Cryptids.HunterBadgeRename>(RenameBadge);
        SubscribeLocalEvent<HunterBadgeComponent, GetVerbsEvent<Verb>>(BadgeVerbs);
        SubscribeLocalEvent<ZetanBlasterComponent, MapInitEvent>(OnBlasterInit);
        SubscribeLocalEvent<ZetanBlasterComponent, GunShotEvent>(OnBlasterFired);
        SubscribeLocalEvent<CryptidQuarryComponent, QuarryButcheredEvent>(OnButchered);
        SubscribeLocalEvent<HunterUplinkComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<HunterUplinkComponent, OpenHunterExchangeEvent>(OnOpen);
        SubscribeLocalEvent<HunterUplinkComponent, HunterTradeRequest>(OnTradeRequest);
    }

    private void OnBlasterInit(Entity<ZetanBlasterComponent> gun, ref MapInitEvent args)
    {
        var bounty = EnsureComp<HunterBountyComponent>(gun.Owner);
        bounty.Units = 1;
        bounty.Value = 25;
    }

    private void OnBlasterFired(Entity<ZetanBlasterComponent> gun, ref GunShotEvent args)
    {
        // Charge is restored per shot. The item itself never gains a passive recharger.
        if (!HasComp<CryptidQuarryComponent>(args.User) ||
            MetaData(args.User).EntityPrototype?.ID is not ("ReclamationCryptidZetan" or "CryptidCompanionZetan") ||
            !_mobs.IsAlive(args.User) || !_hands.IsHolding(args.User, gun.Owner))
            return;

        var cell = Comp<BatteryComponent>(gun.Owner);
        _battery.SetCharge(gun.Owner, cell.MaxCharge, cell);
    }

    public EntityUid? Find(EntityUid hunter)
    {
        if (!TryComp<ImplantedComponent>(hunter, out var implants))
            return null;
        foreach (var item in implants.ImplantContainer.ContainedEntities)
        {
            if (HasComp<HunterUplinkComponent>(item) && TryComp<StoreComponent>(item, out var store) &&
                store.AccountOwner == hunter)
                return item;
        }
        return null;
    }

    private void BadgeVerbs(EntityUid uid, HunterBadgeComponent badge, GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !_hands.IsHolding(user, uid))
            return;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("hunter-badge-rename"),
            Act = () =>
            {
                if (_hands.IsHolding(user, uid) && _mobs.IsAlive(user))
                    _ui.TryOpenUi(uid, Content.Shared._ReclamationProject.Cryptids.HunterBadgeUiKey.Rename, user);
            }
        });
    }

    private void RenameBadge(EntityUid uid, HunterBadgeComponent badge, Content.Shared._ReclamationProject.Cryptids.HunterBadgeRename args)
    {
        var name = args.NewName?.Trim();
        if (!_hands.IsHolding(args.Actor, uid) || !_mobs.IsAlive(args.Actor) || string.IsNullOrEmpty(name) ||
            name.Length > 32 || name.Any(c => char.IsControl(c) || c is '[' or ']' or '<' or '>'))
            return;
        EntityManager.System<Content.Server.Access.Systems.IdCardSystem>().TryChangeFullName(uid, name, player: args.Actor);
    }

    public void Issue(EntityUid hunter)
    {
        if (Find(hunter) != null || _implants.AddImplant(hunter, "HunterUplinkImplant") is not { } implant)
            return;

        var store = Comp<StoreComponent>(implant);
        store.AccountOwner = hunter;
        store.Balance[Currency] = 120;
        var listings = _stores.GetAvailableListings(hunter, implant, store).ToArray();
        _discounts.InitializeStoreDiscounts(implant, listings, true);
        var mount = Spawn("CryptidHunterBrahdo", Transform(hunter).Coordinates);
        EntityManager.System<Content.Server.NPC.Systems.NPCSystem>().BindHunterMount(mount, hunter);
    }

    private void OnButchered(Entity<CryptidQuarryComponent> quarry, ref QuarryButcheredEvent args)
    {
        var meatCount = args.Drops.Where(item => HasComp<FoodComponent>(item) && !HasComp<MobStateComponent>(item))
            .Sum(item => _stacks.GetCount(item));
        var meatPrice = meatCount > 2 ? 1 : 5;
        foreach (var item in args.Drops)
        {
            if (HasComp<MobStateComponent>(item))
                continue;

            var bounty = EnsureComp<HunterBountyComponent>(item);
            bounty.Units = _stacks.GetCount(item);
            var unitPrice = HasComp<FoodComponent>(item) ? meatPrice : HasComp<StackComponent>(item) ? 2 : 25;
            bounty.Value = unitPrice * quarry.Comp.BountyMultiplier;
        }
    }

    private void OnInit(Entity<HunterUplinkComponent> implant, ref MapInitEvent args)
    {
        // YAML resolves the identically named NC trade key instead of the uplink key.
        _ui.SetUi(implant.Owner, StoreUiKey.Key, new InterfaceData("StoreBoundUserInterface", 0f, false));
    }

    private void OnOpen(Entity<HunterUplinkComponent> implant, ref OpenHunterExchangeEvent args)
    {
        if (args.Handled || Find(args.Performer) != implant.Owner)
            return;

        args.Handled = true;
        _stores.UpdateUserInterface(args.Performer, implant.Owner);
        _ui.TryOpenUi(implant.Owner, StoreUiKey.Key, args.Performer);
    }

    private void OnTradeRequest(EntityUid uid, HunterUplinkComponent component, HunterTradeRequest args)
    {
        if (Find(args.Actor) != uid)
            return;

        if (args.SellAll && args.Item == null)
            SellAll(args.Actor);
        else if (args.Item is { } net && TryGetEntity(net, out var item))
            Sell(args.Actor, item.Value);
        _ui.ServerSendUiMessage(uid, StoreUiKey.Key, GetOffers(args.Actor));
    }

    public HunterTradeOffers GetOffers(EntityUid hunter)
    {
        var offers = new HunterTradeOffers();
        if (Find(hunter) is not { } implant)
            return offers;

        offers.Points = Comp<StoreComponent>(implant).Balance[Currency];
        foreach (var sale in GetSales(hunter))
        {
            offers.Items[GetNetEntity(sale.Item)] = Loc.GetString("hunter-uplink-offer",
                ("item", Name(sale.Item)), ("count", sale.Units), ("amount", sale.Amount));
        }
        return offers;
    }

    private readonly record struct Sale(EntityUid Item, HunterBountyComponent? Bounty, int Count, int Units, int Amount);

    private IEnumerable<Sale> GetSales(EntityUid hunter)
    {
        // Only follow inventory and ordinary storage, never implants, nearby containers or other mobs.
        var pending = new Stack<EntityUid>();
        foreach (var held in _hands.EnumerateHeld(hunter))
            pending.Push(held);

        var slots = _inventory.GetSlotEnumerator(hunter);
        while (slots.NextItem(out var equipped))
            pending.Push(equipped);

        var seen = new HashSet<EntityUid>();
        while (pending.TryPop(out var item))
        {
            if (!seen.Add(item) || TerminatingOrDeleted(item) || HasComp<MobStateComponent>(item))
                continue;

            if (TryComp<StorageComponent>(item, out var storage) && storage.Container.ContainedEntities.Count > 0)
            {
                foreach (var child in storage.Container.ContainedEntities)
                    pending.Push(child);

                // Selling a nonempty bag would also delete its unrelated contents.
                continue;
            }

            // Silver is traded by current stack count, independent of quarry bounties.
            if (TryComp<StackComponent>(item, out var stack) && stack.StackTypeId.Id == "Silver")
            {
                var bars = stack.Count;
                if (bars > 0 && !EntityManager.IsQueuedForDeletion(item))
                    yield return new Sale(item, null, bars, bars, bars * SilverBarPrice);
                continue;
            }

            if (!TryComp<HunterBountyComponent>(item, out var bounty) || bounty.Units <= 0 || bounty.Value <= 0)
                continue;

            var count = _stacks.GetCount(item);
            var units = Math.Min(count, bounty.Units);
            if (units > 0)
                yield return new Sale(item, bounty, count, units, units * bounty.Value);
        }
    }

    public bool Sell(EntityUid hunter, EntityUid item) => ProcessSale(hunter, item);

    public bool SellAll(EntityUid hunter) => ProcessSale(hunter, null);

    private bool ProcessSale(EntityUid hunter, EntityUid? selected)
    {
        if (Find(hunter) is not { } implant)
            return false;

        // Recheck possession on the server and snapshot before modifying any containers.
        var sales = GetSales(hunter).Where(s => selected == null || selected == s.Item).ToArray();
        var amount = sales.Sum(s => s.Amount);
        if (amount <= 0 || !_stores.TryAddCurrency(new Dictionary<string, FixedPoint2> { [Currency] = amount }, implant))
            return false;

        foreach (var sale in sales)
        {
            if (sale.Bounty is not { } bounty)
            {
                // Consume every bar immediately, before deferred deletion.
                _stacks.SetCount(sale.Item, 0);
                continue;
            }

            bounty.Units = 0;
            if (sale.Units == sale.Count)
                QueueDel(sale.Item);
            else
            {
                _stacks.SetCount(sale.Item, sale.Count - sale.Units);
                RemCompDeferred<HunterBountyComponent>(sale.Item);
            }
        }

        _popup.PopupEntity(Loc.GetString("hunter-uplink-paid", ("amount", amount)), hunter, hunter);
        return true;
    }
}

[RegisterComponent]
public sealed partial class HunterBadgeComponent : Component
{
    [DataField] public bool Deputy;
}

[RegisterComponent]
public sealed partial class HunterBrahdoComponent : Component
{
    public EntityUid? Keeper;
}
