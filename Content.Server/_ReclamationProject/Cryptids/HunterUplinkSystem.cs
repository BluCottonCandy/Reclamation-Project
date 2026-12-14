using System.Linq;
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
    [Dependency] private StackSystem _stacks = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private PopupSystem _popup = default!;

    public const string Currency = "HunterPoint";

    public override void Initialize()
    {
        base.Initialize();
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

    public void Issue(EntityUid hunter)
    {
        if (Find(hunter) != null || _implants.AddImplant(hunter, "HunterUplinkImplant") is not { } implant)
            return;

        var store = Comp<StoreComponent>(implant);
        store.AccountOwner = hunter;
        store.Balance[Currency] = 120;
        var listings = _stores.GetAvailableListings(hunter, implant, store).ToArray();
        _discounts.InitializeStoreDiscounts(implant, listings, true);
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

        if (args.Item is { } net && TryGetEntity(net, out var item))
            Sell(args.Actor, item.Value);
        _ui.ServerSendUiMessage(uid, StoreUiKey.Key, GetOffers(args.Actor));
    }

    public HunterTradeOffers GetOffers(EntityUid hunter)
    {
        var offers = new HunterTradeOffers();
        if (Find(hunter) is not { } implant)
            return offers;

        offers.Points = Comp<StoreComponent>(implant).Balance[Currency];
        foreach (var item in _hands.EnumerateHeld(hunter))
        {
            if (TerminatingOrDeleted(item) || !TryComp<HunterBountyComponent>(item, out var bounty) || bounty.Units <= 0)
                continue;

            var units = Math.Min(_stacks.GetCount(item), bounty.Units);
            if (units > 0)
                offers.Items[GetNetEntity(item)] = Loc.GetString("hunter-uplink-offer",
                    ("item", Name(item)), ("count", units), ("amount", units * bounty.Value));
        }
        return offers;
    }

    public bool Sell(EntityUid hunter, EntityUid item)
    {
        if (TerminatingOrDeleted(item) || !TryComp<HunterBountyComponent>(item, out var bounty) ||
            bounty.Units <= 0 || !_hands.IsHolding(hunter, item) || Find(hunter) is not { } implant)
            return false;

        // Appending ordinary material to a certified stack cannot increase its payout.
        var count = _stacks.GetCount(item);
        var units = Math.Min(count, bounty.Units);
        var amount = units * bounty.Value;
        if (amount <= 0 || !_stores.TryAddCurrency(new Dictionary<string, FixedPoint2> { [Currency] = amount }, implant))
            return false;

        bounty.Units = 0;
        if (units == count)
            QueueDel(item);
        else
        {
            _stacks.SetCount(item, count - units);
            RemCompDeferred<HunterBountyComponent>(item);
        }
        _popup.PopupEntity(Loc.GetString("hunter-uplink-paid", ("amount", amount)), hunter, hunter);
        return true;
    }
}
