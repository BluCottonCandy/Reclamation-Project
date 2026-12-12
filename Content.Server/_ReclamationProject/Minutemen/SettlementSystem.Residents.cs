using Content.Server._NC.Trade;
using Content.Server.Power.Components;
using Content.Shared._NC.Trade;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Verbs;
using Robust.Shared.Map;

namespace Content.Server._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class SettlementResidentComponent : Component
{
    [DataField] public EntityUid? Home;
    [DataField] public EntityCoordinates HomePosition;
    [DataField] public bool Branded;
    [DataField] public bool FreedWithKnife;
    [DataField] public EntityCoordinates Post;
    [DataField] public EntityUid? Leader;
    public EntityUid? Attacker;
    public DoAfterId? BrandingAttempt;
    public TimeSpan AggroUntil;
    public TimeSpan NextPunch;
    public EntityCoordinates? WanderDestination;
    public TimeSpan NextWalk;
}

public sealed partial class SettlementSystem
{
    private const int ResidentLimit = 10;
    private const int HomeRadius = 20;
    private const int RescueSupport = 20;
    private readonly Dictionary<EntityUid, int> _livingResidents = new();
    private readonly Dictionary<EntityUid, int> _presentResidents = new();

    private void OnRescueHandIn(Entity<SettlementBeaconComponent> relay, ref InteractHandEvent args)
    {
        if (args.Handled || !_pulling.TryGetPulledEntity(args.User, out var pulled) ||
            !HasComp<SettlementResidentComponent>(pulled) || !HasSettlementJob(args.User, "Minutemen"))
            return;
        args.Handled = true;
        HandInResident(relay, args.User, pulled.Value);
    }

    private void OnRescueVerb(Entity<SettlementBeaconComponent> relay, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !_pulling.TryGetPulledEntity(user, out var pulled) ||
            !HasComp<SettlementResidentComponent>(pulled) || !HasSettlementJob(user, "Minutemen"))
            return;
        var settler = pulled.Value;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("mm-settler-hand-in"),
            Act = () => HandInResident(relay, user, settler)
        });
    }

    private void HandInResident(EntityUid relay, EntityUid user, EntityUid settler)
    {
        if (TerminatingOrDeleted(relay) || EntityManager.IsQueuedForDeletion(relay) ||
            TerminatingOrDeleted(settler) || EntityManager.IsQueuedForDeletion(settler) ||
            !HasSettlementJob(user, "Minutemen") || !_pulling.TryGetPulledEntity(user, out var pulled) ||
            pulled != settler || !TryComp<SettlementResidentComponent>(settler, out var resident) ||
            !_interaction.InRangeUnobstructed(user, relay))
            return;
        if (resident.Branded || !resident.FreedWithKnife || !TryComp<MobStateComponent>(settler, out var state) ||
            state.CurrentState is MobState.Dead or MobState.Invalid)
        {
            _popup.PopupEntity(Loc.GetString("mm-settler-rescue-ineligible"), relay, user);
            return;
        }
        if (!_interaction.InRangeUnobstructed(settler, relay, 2f))
        {
            _popup.PopupEntity(Loc.GetString("mm-settler-rescue-too-far"), relay, user);
            return;
        }
        if (!Working(relay) || !Award(relay, RescueSupport))
        {
            _popup.PopupEntity(Loc.GetString("mm-settler-rescue-offline"), relay, user);
            return;
        }
        resident.FreedWithKnife = false;
        _pulling.TryStopPull(settler);
        QueueDel(settler);
        _popup.PopupEntity(Loc.GetString("mm-settler-rescue-complete", ("points", RescueSupport)), relay, user);
    }

    private void CountResidents()
    {
        _livingResidents.Clear();
        _presentResidents.Clear();
        var residents = EntityQueryEnumerator<SettlementResidentComponent, MobStateComponent>();
        while (residents.MoveNext(out var uid, out var resident, out var state))
        {
            if (resident.Home is not {} home || TerminatingOrDeleted(home) || state.CurrentState == MobState.Dead)
                continue;
            _livingResidents[home] = _livingResidents.GetValueOrDefault(home) + 1;
            if (!resident.Branded && state.CurrentState == MobState.Alive && Near(uid, home, HomeRadius))
                _presentResidents[home] = _presentResidents.GetValueOrDefault(home) + 1;
        }
    }

    private void UpdateResidentProduction(EntityUid tower, SettlementBeaconComponent beacon, List<EntityUid> projects)
    {
        var present = _presentResidents.GetValueOrDefault(tower);
        if (present > 0)
        {
            beacon.ResidentSupportSeconds += Interval;
            if (beacon.ResidentSupportSeconds >= 60)
            {
                beacon.ResidentSupportSeconds -= 60;
                Award(tower, present);
            }
        }

        if (_livingResidents.GetValueOrDefault(tower) >= ResidentLimit)
            return;
        var farm = false;
        var water = false;
        var wind = false;
        foreach (var uid in projects)
        {
            var project = Comp<SettlementProjectComponent>(uid);
            farm |= project.Crops.Count > 0;
            water |= project.WaterPerMinute > 0;
            wind |= HasComp<SettlementWindPowerComponent>(uid) && TryComp<PowerSupplierComponent>(uid, out var supplier) && supplier.Enabled;
        }
        if (!farm || !water || !wind)
            return;
        beacon.ResidentSeconds = Math.Min(600, beacon.ResidentSeconds + Interval);
        if (beacon.ResidentSeconds < 600 ||
            EntityManager.System<MilitiaResponderSystem>().FindArrivalPosition(tower, 3) is not {} arrival)
            return;
        var settler = Spawn("MilitiaSettlementResident", arrival);
        var resident = Comp<SettlementResidentComponent>(settler);
        resident.Home = tower;
        resident.HomePosition = Transform(tower).Coordinates;
        beacon.ResidentSeconds = 0;
    }

    private void MoveResidentHome(EntityUid from, EntityUid to)
    {
        var residents = AllEntityQuery<SettlementResidentComponent>();
        while (residents.MoveNext(out _, out var resident))
        {
            if (resident.Home != from)
                continue;
            resident.Home = to;
            resident.HomePosition = Transform(to).Coordinates;
        }
    }

    private void SignalResidentDistress(EntityUid tower, SettlementBeaconComponent beacon)
    {
        if (beacon.DistressFlare is {} previous && !TerminatingOrDeleted(previous))
            return;
        var flare = Spawn("MilitiaRaidSOSFlare", Transform(tower).Coordinates);
        Comp<SettlementSignalComponent>(flare).DistressCallSign = BeaconName(tower);
        beacon.DistressFlare = flare;
    }

    private void UpdateResidentDiscount(EntityUid uid, CaravanDepotComponent depot)
    {
        if (!TryComp<NcStoreComponent>(uid, out var store))
            return;
        var discount = Working(uid) && FindBeacon(uid, out var tower) && _presentResidents.ContainsKey(tower);
        var changed = false;
        if (discount)
        {
            foreach (var listing in store.Listings)
            {
                if (listing.Mode != StoreMode.Buy || !listing.Cost.TryGetValue("Caps", out var regular) ||
                    !depot.RegularPrices.TryAdd(listing, regular))
                    continue;
                // Round the discount to the closest whole cap. One-cap supplies stay one cap.
                listing.Cost["Caps"] = Math.Max(1, regular - (regular + 5) / 10);
                changed |= listing.Cost["Caps"] != regular;
            }
        }
        else if (depot.RegularPrices.Count > 0)
        {
            foreach (var (listing, price) in depot.RegularPrices)
                listing.Cost["Caps"] = price;
            depot.RegularPrices.Clear();
            changed = true;
        }
        if (changed)
            EntityManager.System<StoreStructuredSystem>().RefreshCatalog(uid, store);
    }
}
