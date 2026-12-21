using Content.Server._NC.Trade;
using Content.Server._ReclamationProject.Supplies;
using Content.Shared._NC.Trade;
using Content.Shared.Cargo.Events;
using Content.Shared.Item;
using Content.Shared.Stacks;
using System.Linq;
using Content.Server.Cargo.Components;
using Content.Server.Construction;
using Content.Server.Paper;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Power;
using Robust.Shared.Audio;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem
{
    private void InitializeTelepad()
    {
        SubscribeLocalEvent<CargoTelepadComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<CargoTelepadComponent, RefreshPartsEvent>(OnRefreshParts);
        SubscribeLocalEvent<CargoTelepadComponent, UpgradeExamineEvent>(OnUpgradeExamine);
        SubscribeLocalEvent<CargoTelepadComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CargoTelepadComponent, PowerChangedEvent>(OnTelepadPowerChange);
        // Shouldn't need re-anchored event
        SubscribeLocalEvent<CargoTelepadComponent, AnchorStateChangedEvent>(OnTelepadAnchorChange);
        SubscribeLocalEvent<CargoOrderConsoleComponent, CargoPalletSellMessage>(OnSellPad);
        SubscribeLocalEvent<FulfillCargoOrderEvent>(OnTelepadFulfillCargoOrder);
    }

    private void OnSellPad(EntityUid uid, CargoOrderConsoleComponent console, CargoPalletSellMessage args)
    {
        if (!console.UsesCaps || args.Actor is not { Valid: true } user ||
            !_accessReaderSystem.IsAllowed(user, uid) ||
            !TryComp<CapRegisterComponent>(uid, out var register) ||
            !TryComp<NcStoreComponent>(uid, out var store) ||
            _station.GetOwningStation(uid) is not { } station)
            return;

        var pads = EntityQueryEnumerator<CargoTelepadComponent, TransformComponent>();
        while (pads.MoveNext(out var pad, out var tele, out var xform))
        {
            // Follow the same device link and station as deliveries, never a nearby unlinked pad.
            if (!xform.Anchored || tele.CurrentState != CargoTelepadState.Idle || tele.CurrentOrders.Count != 0 ||
                !this.IsPowered(pad, EntityManager) || _station.GetOwningStation(pad, xform) != station ||
                !TryComp<DeviceLinkSinkComponent>(pad, out var sink) || sink.LinkedSources.FirstOrNull() != uid)
                continue;

            var inventory = EntityManager.System<NcStoreInventorySystem>();
            var items = new List<EntityUid>();
            var size = Math.Clamp(tele.SalePadSize, 1, 2);
            var radius = size == 1 ? 0.75f : 2.13f;
            foreach (var item in _lookup.GetEntitiesInRange(xform.Coordinates, radius, LookupFlags.Dynamic | LookupFlags.Sundries))
            {
                if (TerminatingOrDeleted(item) || !HasComp<ItemComponent>(item) ||
                    !TryComp<TransformComponent>(item, out var transform) || transform.Anchored ||
                    transform.ParentUid != xform.ParentUid ||
                    HasComp<StackComponent>(item) && Comp<StackComponent>(item).Unlimited)
                    continue;

                var offset = transform.LocalPosition - xform.LocalPosition;
                if (offset.X < -0.5f || offset.X >= size - 0.5f ||
                    offset.Y < -0.5f || offset.Y >= size - 0.5f ||
                    !CanSell(item, transform) || inventory.IsProtectedFromDirectSale(pad, item))
                    continue;

                items.Add(item);
            }

            var caps = _protoMan.Index<StackPrototype>("Caps");
            var plan = EntityManager.System<NcStoreLogicSystem>()
                .ComputeMassSellPlanFromCachedItems(store, pad, items, user);
            var gross = 0;
            foreach (var step in plan.Steps)
            {
                if (step.CurrencyId != "Caps" || step.UnitPrice <= 0 || step.Count <= 0)
                    continue;

                var listing = step.Listing;
                var batches = step.Count / Math.Max(1, listing.UnitsPerPurchase);
                var value = Math.Max(10L, (long) step.UnitPrice * 3 / 4) * batches;
                if (value <= 0 || value > int.MaxValue - gross ||
                    (gross + value + register.SaleRemainder) / 10 > int.MaxValue - register.Proceeds)
                    continue;

                if (!inventory.TryTakeProductUnitsFromCachedList(pad, items, listing.ProductEntity,
                        step.Count, listing.MatchMode))
                    continue;

                if (listing.RemainingCount > 0)
                    listing.RemainingCount = Math.Max(0, listing.RemainingCount - step.Count);
                gross += (int) value;
            }

            if (gross == 0)
            {
                ConsolePopup(user, Loc.GetString("reclamation-cargo-no-goods"));
                return;
            }

            var fee = register.RecordSale(gross);
            _stack.SpawnMultiple(caps.Spawn, gross - fee, Transform(uid).Coordinates);
            _audio.PlayPvs(console.ConfirmSound, uid);
            ConsolePopup(user, Loc.GetString("reclamation-cargo-sold",
                ("gross", gross), ("fee", fee), ("amount", gross - fee)));
            return;
        }

        ConsolePopup(user, Loc.GetString("reclamation-cargo-no-pad"));
    }

    private void OnTelepadFulfillCargoOrder(ref FulfillCargoOrderEvent args)
    {
        var query = EntityQueryEnumerator<CargoTelepadComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tele, out var xform))
        {
            if (tele.CurrentState != CargoTelepadState.Idle)
                continue;

            if (!this.IsPowered(uid, EntityManager))
                continue;

            if (_station.GetOwningStation(uid, xform) != args.Station)
                continue;

            // todo cannot be fucking asked to figure out device linking rn but this shouldn't just default to the first port.
            if (!TryComp<DeviceLinkSinkComponent>(uid, out var sinkComponent) ||
                sinkComponent.LinkedSources.FirstOrNull() is not { } console ||
                console != args.OrderConsole.Owner)
                continue;

            for (var i = 0; i < args.Order.OrderQuantity; i++)
            {
                tele.CurrentOrders.Add(args.Order);
            }
            tele.Accumulator = tele.Delay;
            args.Handled = true;
            args.FulfillmentEntity = uid;
            return;
        }
    }

    private void UpdateTelepad(float frameTime)
    {
        var query = EntityQueryEnumerator<CargoTelepadComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            // Don't EntityQuery for it as it's not required.
            TryComp<AppearanceComponent>(uid, out var appearance);

            if (comp.CurrentState == CargoTelepadState.Unpowered)
            {
                comp.CurrentState = CargoTelepadState.Idle;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Idle, appearance);
                comp.Accumulator = comp.Delay;
                continue;
            }

            comp.Accumulator -= frameTime;

            // Uhh listen teleporting takes time and I just want the 1 float.
            if (comp.Accumulator > 0f)
            {
                comp.CurrentState = CargoTelepadState.Idle;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Idle, appearance);
                continue;
            }

            if (comp.CurrentOrders.Count == 0)
            {
                comp.Accumulator += comp.Delay;
                continue;
            }

            var xform = Transform(uid);
            var currentOrder = comp.CurrentOrders.First();
            if (FulfillOrder(currentOrder, xform.Coordinates, comp.PrinterOutput))
            {
                _audio.PlayPvs(_audio.GetSound(comp.TeleportSound), uid, AudioParams.Default.WithVolume(-8f));

                if (_station.GetOwningStation(uid) is { } station)
                    UpdateOrders(station);

                comp.CurrentOrders.Remove(currentOrder);
                comp.CurrentState = CargoTelepadState.Teleporting;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Teleporting, appearance);
            }

            comp.Accumulator += comp.Delay;
        }
    }

    private void OnInit(EntityUid uid, CargoTelepadComponent telepad, ComponentInit args)
    {
        _linker.EnsureSinkPorts(uid, telepad.ReceiverPort);

        // Mapped pallet pads lack the cable receiver inherited by powered machines.
        if (telepad.SalePadSize == 2 && HasComp<ApcPowerReceiverComponent>(uid))
            EnsureComp<ExtensionCableReceiverComponent>(uid);
    }

    private void OnRefreshParts(EntityUid uid, CargoTelepadComponent component, RefreshPartsEvent args)
    {
        var rating = args.PartRatings[component.MachinePartTeleportDelay] - 1;
        component.Delay = component.BaseDelay * MathF.Pow(component.PartRatingTeleportDelay, rating);
    }

    private void OnUpgradeExamine(EntityUid uid, CargoTelepadComponent component, UpgradeExamineEvent args)
    {
        args.AddPercentageUpgrade("cargo-telepad-delay-upgrade", component.Delay / component.BaseDelay);
    }

    private void OnShutdown(Entity<CargoTelepadComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.CurrentOrders.Count == 0)
            return;

        if (_station.GetStations().Count == 0)
            return;

        if (_station.GetOwningStation(ent) is not { } station)
        {
            station = _random.Pick(_station.GetStations().Where(HasComp<StationCargoOrderDatabaseComponent>).ToList());
        }

        if (!TryComp<StationCargoOrderDatabaseComponent>(station, out var db) ||
            !TryComp<StationDataComponent>(station, out var data))
            return;

        foreach (var order in ent.Comp.CurrentOrders)
        {
            TryFulfillOrder((station, data), order, db);
        }
    }

    private void SetEnabled(EntityUid uid, CargoTelepadComponent component, ApcPowerReceiverComponent? receiver = null,
        TransformComponent? xform = null)
    {
        // False due to AllCompsOneEntity test where they may not have the powerreceiver.
        if (!Resolve(uid, ref receiver, ref xform, false))
            return;

        var disabled = !receiver.Powered || !xform.Anchored;

        // Setting idle state should be handled by Update();
        if (disabled)
            return;

        TryComp<AppearanceComponent>(uid, out var appearance);
        component.CurrentState = CargoTelepadState.Unpowered;
        _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Unpowered, appearance);
    }

    private void OnTelepadPowerChange(EntityUid uid, CargoTelepadComponent component, ref PowerChangedEvent args)
    {
        SetEnabled(uid, component);
    }

    private void OnTelepadAnchorChange(EntityUid uid, CargoTelepadComponent component, ref AnchorStateChangedEvent args)
    {
        SetEnabled(uid, component);
    }
}
