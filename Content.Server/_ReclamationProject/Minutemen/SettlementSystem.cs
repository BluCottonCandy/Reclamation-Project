using Content.Shared._ReclamationProject.ScribeResearch;
using System.Numerics;
using System.Linq;
using Content.Shared.Projectiles;
using Robust.Shared.Player;
using Content.Server._ReclamationProject.Encounters;
using Content.Server.Power.Components;
using Content.Server._NC.Trade;
using Content.Shared._NC.Trade;
using Content.Server.Research.Systems;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Access.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.DeviceLinking;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Labels.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.Physics;
using Content.Shared.Power;
using Content.Shared.Research.Components;
using Content.Shared.Stacks;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.UserInterface;
using Content.Shared._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Minutemen;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Minutemen;

public sealed partial class SettlementSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly ResearchSystem _research = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _delays = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly WastelandEncounterSystem _encounters = default!;

    [Dependency] private readonly RadioSystem _radio = default!;

    private const int DepotStockCap = 10;
    private const int Interval = 5;
    private float _elapsed;
    private readonly Dictionary<EntityUid, List<EntityUid>> _projects = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<OutpostMachineComponent, FieldModuleChangedFormEvent>(OnPacked);
        SubscribeLocalEvent<PackedSettlementEquipmentComponent, FieldModuleChangedFormEvent>(OnDeployed);
        SubscribeLocalEvent<ReliefCargoComponent, ExaminedEvent>(OnShipmentExamined);
        SubscribeLocalEvent<SettlementArchiveComponent, MapInitEvent>(OnArchiveReady);
        SubscribeLocalEvent<EmergencyFlareComponent, AmmoShotEvent>(OnFlareFired);
        InitializeHospital();
        InitializeResidents();
        SubscribeLocalEvent<CaravanDepotComponent, InteractHandEvent>(OnDepot);
        SubscribeLocalEvent<SettlementProjectComponent, InteractHandEvent>(OnHarvest);
        SubscribeLocalEvent<OutpostMachineComponent, InteractUsingEvent>(OnMaterial);
        SubscribeLocalEvent<OutpostMachineComponent, InteractHandEvent>(OnResumeRepair);
        SubscribeLocalEvent<OutpostMachineComponent, OutpostRepairDoAfterEvent>(OnRepaired);
        SubscribeLocalEvent<OutpostMachineComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<OutpostMachineComponent, ActivatableUIOpenAttemptEvent>(OnOpen);
        SubscribeLocalEvent<OutpostMachineComponent, DamageChangedEvent>(OnDamage);
    }

    private void OnPacked(Entity<OutpostMachineComponent> machine, ref FieldModuleChangedFormEvent args)
    {
        if (!TryComp<PackedSettlementEquipmentComponent>(args.NewForm, out var kit))
            return;
        kit.RepairSteel = machine.Comp.Steel;
        kit.RepairWood = machine.Comp.Wood;
        if (TryComp<SettlementProjectComponent>(machine, out var project))
        {
            kit.WorkSeconds = project.WorkSeconds;
            kit.GrowthSeconds = project.GrowthSeconds;
            kit.GrowthMinutes = project.GrowthMinutes;
            kit.Ripe = project.Ripe;
        }
        if (TryComp<SettlementBeaconComponent>(machine, out var beacon))
        {
            kit.ResidentSeconds = beacon.ResidentSeconds;
            kit.ResidentSupportSeconds = beacon.ResidentSupportSeconds;
            MoveResidentHome(machine, args.NewForm);
            kit.CallSign = Comp<HandLabelerComponent>(machine).AssignedLabel;
            kit.RaidSeconds = beacon.RaidSeconds;
            kit.PendingAttackers = beacon.PendingAttackers;
            kit.RaidMob = beacon.RaidMob;
        }
        if (TryComp<CaravanDepotComponent>(machine, out var depot))
        {
            kit.Shipment = depot.Outstanding;
            kit.DispatchCooldown = depot.CooldownSeconds;
            if (TryComp<NcStoreComponent>(machine, out var store))
                kit.DepotStock = store.Listings.ToDictionary(listing => listing.ProductEntity, listing => listing.RemainingCount);
        }
        TransferWater(machine, args.NewForm);
    }

    private void OnDeployed(Entity<PackedSettlementEquipmentComponent> kit, ref FieldModuleChangedFormEvent args)
    {
        var placed = args.NewForm;
        var machine = Comp<OutpostMachineComponent>(placed);
        machine.Steel = kit.Comp.RepairSteel;
        machine.Wood = kit.Comp.RepairWood;
        if (TryComp<SettlementProjectComponent>(placed, out var project))
        {
            project.WorkSeconds = kit.Comp.WorkSeconds;
            project.GrowthSeconds = kit.Comp.GrowthSeconds;
            project.GrowthMinutes = kit.Comp.GrowthMinutes;
            project.Ripe = kit.Comp.Ripe;
            if (project.Ripe)
                _appearance.SetData(placed, SettlementVisuals.Ripe, true);
        }
        if (kit.Comp.RaidSeconds is {} seconds && TryComp<SettlementBeaconComponent>(placed, out var beacon))
        {
            beacon.ResidentSeconds = kit.Comp.ResidentSeconds;
            beacon.ResidentSupportSeconds = kit.Comp.ResidentSupportSeconds;
            MoveResidentHome(kit, placed);
            beacon.RaidSeconds = seconds;
            beacon.PendingAttackers = kit.Comp.PendingAttackers;
            beacon.RaidMob = kit.Comp.RaidMob;
            var labeler = Comp<HandLabelerComponent>(placed);
            labeler.AssignedLabel = kit.Comp.CallSign;
            Dirty(placed, labeler);
        }
        if (TryComp<CaravanDepotComponent>(placed, out var depot))
        {
            depot.Outstanding = kit.Comp.Shipment;
            depot.CooldownSeconds = kit.Comp.DispatchCooldown;
            if (kit.Comp.DepotStock is {} stock && TryComp<NcStoreComponent>(placed, out var store))
            {
                foreach (var listing in store.Listings)
                    listing.RemainingCount = Math.Clamp(stock.GetValueOrDefault(listing.ProductEntity), 0, DepotStockCap);
            }
            if (TryComp<ReliefCargoComponent>(depot.Outstanding, out var cargo))
                cargo.Origin = placed;
        }
        TransferWater(kit, placed);
    }

    private void TransferWater(EntityUid previous, EntityUid next)
    {
        if (_solutions.TryGetSolution(previous, "well", out var source, out var water) &&
            _solutions.TryGetSolution(next, "well", out var destination))
            _solutions.AddSolution(destination.Value, _solutions.SplitSolution(source.Value, water.Volume));
    }

    private void OnShipmentExamined(Entity<ReliefCargoComponent> crate, ref ExaminedEvent args)
    {
        var here = _xform.GetMapCoordinates(crate);
        var dispatch = crate.Comp.DispatchPosition;
        if (here.MapId == dispatch.MapId)
            args.PushMarkup(Loc.GetString("mm-crate-waybill", ("distance", (int) Vector2.Distance(here.Position, dispatch.Position))));
    }

    private void OnArchiveReady(Entity<SettlementArchiveComponent> archive, ref MapInitEvent args)
    {
        var clients = EntityQueryEnumerator<ResearchClientComponent>();
        while (clients.MoveNext(out var client, out var research))
        {
            if (research.Network == "Minutemen" && research.Server == null)
                _research.RegisterClient(client, archive, research);
        }
    }

    private bool Working(EntityUid uid) => Transform(uid).Anchored && !TerminatingOrDeleted(uid) &&
        (!TryComp<OutpostMachineComponent>(uid, out var machine) ||
         !TryComp<DamageableComponent>(uid, out var hp) || hp.TotalDamage < machine.FailureDamage);

    private void OnOpen(Entity<OutpostMachineComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (!Working(ent))
            args.Cancel();
    }

    private void OnDamage(Entity<OutpostMachineComponent> ent, ref DamageChangedEvent args)
    {
        if (TryComp<PowerSupplierComponent>(ent, out var wind))
        {
            wind.Enabled = Working(ent);
            _appearance.SetData(ent, PowerDeviceVisuals.Powered, wind.Enabled);
        }
    }

    public override void Update(float frameTime)
    {
        UpdateResidentDecisions();
        _elapsed += frameTime;
        if (_elapsed < Interval)
            return;
        _elapsed %= Interval;
        CountResidents();
        _projects.Clear();
        var projects = EntityQueryEnumerator<SettlementProjectComponent>();
        while (projects.MoveNext(out var uid, out var project))
        {
            if (!Working(uid) || !FindBeacon(uid, out var beacon) ||
                TryComp<ApcPowerReceiverComponent>(uid, out var power) && power.NeedsPower && !power.Powered)
                continue;
            if (!_projects.TryGetValue(beacon, out var active))
                _projects.Add(beacon, active = new());
            active.Add(uid);
            if (project.Crops.Count > 0 && !project.Ripe)
            {
                // Old maps saved whole minutes and shared the work timer's partial minute.
                if (project.GrowthMinutes > 0)
                {
                    project.GrowthSeconds += project.GrowthMinutes * 60 + project.WorkSeconds;
                    project.GrowthMinutes = 0;
                }
                project.GrowthSeconds += _presentResidents.ContainsKey(beacon) ? Interval * 2 : Interval;
                if (project.GrowthSeconds >= project.HarvestSeconds)
                {
                    project.Ripe = true;
                    _appearance.SetData(uid, SettlementVisuals.Ripe, true);
                }
            }
            project.WorkSeconds += Interval;
            if (project.WorkSeconds < 60)
                continue;
            project.WorkSeconds -= 60;
            Award(beacon, project.SupportPerMinute);
            if (project.WaterPerMinute > 0 && _solutions.TryGetSolution(uid, "well", out var tank))
                _solutions.TryAddReagent(tank.Value, "Water", project.WaterPerMinute);

        }
        foreach (var (tower, active) in _projects)
        {
            var beacon = Comp<SettlementBeaconComponent>(tower);
            UpdateResidentProduction(tower, beacon, active);
            beacon.RaidSeconds -= Interval;
            if (beacon.RaidSeconds == 30)
            {
                var name = BeaconName(tower);
                _radio.SendRadioMessage(tower, Loc.GetString("mm-raid-warning", ("name", name)), "Minutemen", tower);
            }
            var startingRaid = beacon.RaidSeconds <= 0;
            if (startingRaid)
            {
                beacon.PendingAttackers = 4 * active.Count;
                beacon.RaidMob = null;
                beacon.RaidSeconds = _random.Next(18, 25) * 60;
            }
            if (beacon.PendingAttackers <= 0)
                continue;
            var raidMob = beacon.RaidMob ??= _random.Pick(beacon.Raiders);
            var target = _random.Pick(active);
            // Spread larger waves over several updates.
            var spawned = _encounters.SpawnWave(target, target, Math.Min(4, beacon.PendingAttackers),
                _ => raidMob, mob => EnsureComp<OutpostRaiderComponent>(mob).Objective = target,
                lifetimeSeconds: 10 * 60);
            if (startingRaid && spawned > 0)
            {
                var name = BeaconName(tower);
                SignalResidentDistress(tower, beacon);
                _radio.SendRadioMessage(tower, Loc.GetString("mm-raid-started", ("name", name)), "Minutemen", tower);
            }
            beacon.PendingAttackers -= spawned;
            if (spawned == 0)
                beacon.PendingAttackers = 0;
        }
        var raiders = EntityQueryEnumerator<OutpostRaiderComponent, MobStateComponent>();
        while (raiders.MoveNext(out var uid, out var raider, out var mob))
        {
            if (mob.CurrentState == MobState.Alive && EntityManager.EntityExists(raider.Objective) &&
                Working(raider.Objective) && _interaction.InRangeUnobstructed(uid, raider.Objective,
                    1.6f, CollisionGroup.MobMask, useCenterRange: true))
                _damage.TryChangeDamage(raider.Objective, new DamageSpecifier { DamageDict = { ["Blunt"] = 6 } });
        }
        var depots = EntityQueryEnumerator<CaravanDepotComponent>();
        while (depots.MoveNext(out var depotId, out var depot))
        {
            depot.CooldownSeconds = Math.Max(0, depot.CooldownSeconds - Interval);
            UpdateResidentDiscount(depotId, depot);
        }
    }

    private bool Near(EntityUid first, EntityUid second, float distance) =>
        _xform.GetMapCoordinates(first).InRange(_xform.GetMapCoordinates(second), distance);

    // A project credits just one linked beacon, including when settlements overlap.
    private bool FindBeacon(EntityUid project, out EntityUid beacon)
    {
        beacon = EntityUid.Invalid;
        if (!TryComp<DeviceLinkSinkComponent>(project, out var sink))
            return false;
        var closest = float.PositiveInfinity;
        var here = _xform.GetMapCoordinates(project);
        foreach (var source in sink.LinkedSources)
        {
              if (!HasComp<SettlementBeaconComponent>(source) || !Working(source) ||
                  TryComp<ApcPowerReceiverComponent>(source, out var receiver) && receiver.NeedsPower && !receiver.Powered)
                continue;
            var there = _xform.GetMapCoordinates(source);
            if (!here.InRange(there, 30))
                continue;
            var distance = Vector2.DistanceSquared(here.Position, there.Position);
            if (distance >= closest)
                continue;
            closest = distance;
            beacon = source;
        }
        return beacon.IsValid();
    }

    private bool Award(EntityUid tower, int points)
    {
        if (!_research.TryGetClientServer(tower, out var archive, out var server) || server.Network != "Minutemen" || !Working(archive.Value))
            return false;
        _research.ModifyServerPoints(archive.Value, points, server);
        return true;
    }

    private void OnHarvest(Entity<SettlementProjectComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || !ent.Comp.Ripe || !Working(ent))
            return;
        args.Handled = true;
        ent.Comp.Ripe = false;
        ent.Comp.GrowthMinutes = ent.Comp.GrowthSeconds = 0;
        _appearance.SetData(ent, SettlementVisuals.Ripe, false);
        for (var plot = 0; plot < ent.Comp.HarvestPlots; plot++)
        {
            var crop = _random.Pick(ent.Comp.Crops);
            var harvest = _random.Next(3, 7);
            for (var i = 0; i < harvest; i++)
                Spawn(crop, Transform(ent).Coordinates);
        }
    }

    private void OnDepot(Entity<CaravanDepotComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || !Working(ent) || !_access.FindAccessTags(args.User).Contains(ent.Comp.DispatchAccess))
            return;
        args.Handled = true;
        if (!FindBeacon(ent, out var beacon))
        {
            _popup.PopupEntity(Loc.GetString("mm-depot-unlinked"), ent, args.User);
            return;
        }
        if (_pulling.TryGetPulledEntity(args.User, out var pulled) && TryComp<ReliefCargoComponent>(pulled, out var cargo))
        {
            var dest = _xform.GetMapCoordinates(ent);
            if (cargo.Delivered || cargo.Origin == ent.Owner || !Near(pulled.Value, ent, 2) ||
                cargo.DispatchPosition.MapId != dest.MapId || Vector2.DistanceSquared(cargo.DispatchPosition.Position, dest.Position) < 200 * 200)
            {
                _popup.PopupEntity(Loc.GetString("mm-depot-too-close"), ent, args.User);
                return;
            }
            if (!Award(beacon, 50))
            {
                _popup.PopupEntity(Loc.GetString("mm-depot-no-server"), ent, args.User);
                return;
            }
            cargo.Delivered = true;
            if (TryComp<NcStoreComponent>(ent, out var store))
            {
                foreach (var listing in store.Listings)
                    listing.RemainingCount = Math.Min(DepotStockCap, listing.RemainingCount + _random.Next(1, 5));
                EntityManager.System<StoreStructuredSystem>().RefreshCatalog(ent, store);
            }
            QueueDel(pulled.Value);
            _popup.PopupEntity(Loc.GetString("mm-depot-delivered"), ent, args.User);
            return;
        }
        if (ent.Comp.CooldownSeconds > 0 || ent.Comp.Outstanding is {} outstanding && EntityManager.EntityExists(outstanding))
        {
            _popup.PopupEntity(Loc.GetString("mm-depot-busy"), ent, args.User);
            return;
        }
        var crate = Spawn("MilitiaReliefCrate", Transform(args.User).Coordinates);
        var shipment = Comp<ReliefCargoComponent>(crate);
        shipment.Origin = ent;
        shipment.DispatchPosition = _xform.GetMapCoordinates(ent);
        ent.Comp.Outstanding = crate;
        ent.Comp.CooldownSeconds = 300;
        _popup.PopupEntity(Loc.GetString("mm-crate-issued"), ent, args.User);
    }

    private void OnFlareFired(Entity<EmergencyFlareComponent> ent, ref AmmoShotEvent args)
    {
        if (args.FiredProjectiles.Count == 0)
            return;
        var flare = args.FiredProjectiles[0];
        Spawn("MilitiaSOSMarker", Transform(flare).Coordinates);
        if (TryComp<ProjectileComponent>(flare, out var projectile) && projectile.Shooter is {} shooter &&
            HasComp<ActorComponent>(shooter))
            EntityManager.System<MilitiaResponderSystem>().AnswerFlare(shooter);
    }

    private string BeaconName(EntityUid tower)
    {
        var name = Comp<HandLabelerComponent>(tower).AssignedLabel;
        return string.IsNullOrWhiteSpace(name) ? Loc.GetString("mm-outpost-default") : name;
    }

    public void AppendMapBlips(List<WastelandMapTrackedBlip> blips, MapId map, Box2 bounds)
    {
        HashSet<Vector2>? distressPositions = null;
        var signals = EntityQueryEnumerator<SettlementSignalComponent, TransformComponent>();
        while (signals.MoveNext(out var uid, out var signal, out var xform))
        {
            var pos = _xform.GetMapCoordinates(uid, xform);
            if (pos.MapId != map || !bounds.Contains(pos.Position))
                continue;
            var label = "S.O.S.";
            var kind = WastelandMapTrackedBlipKind.DistressSignal;
            if (HasComp<SettlementBeaconComponent>(uid))
            {
                if (!Working(uid))
                    continue;
                label = BeaconName(uid);
                kind = WastelandMapTrackedBlipKind.SettlementBeacon;
            }
            else if (signal.DistressCallSign is {} name)
            {
                label = Loc.GetString("mm-raid-map-label", ("name", name));
                (distressPositions ??= []).Add(pos.Position);
            }
            blips.Add(new WastelandMapTrackedBlip(pos.Position.X, pos.Position.Y, label, kind));
        }

        // The distress marker replaces the beacon symbol on the same tile until the flare burns out.
        if (distressPositions != null)
            blips.RemoveAll(blip => blip.Kind == WastelandMapTrackedBlipKind.SettlementBeacon &&
                                    distressPositions.Contains(new Vector2(blip.X, blip.Y)));
    }

    private void OnMaterial(Entity<OutpostMachineComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<DamageableComponent>(ent, out var damage) || damage.TotalDamage <= 0 ||
            !TryComp<StackComponent>(args.Used, out var stack))
            return;
        var steel = stack.StackTypeId.Id == "Steel";
        if (!steel && stack.StackTypeId.Id != "WoodPlank")
            return;
        var need = steel ? 2 - ent.Comp.Steel : 4 - ent.Comp.Wood;
        if (need <= 0)
            return;
        var count = Math.Min(need, stack.Count);
        if (!_stacks.Use(args.Used, count, stack))
            return;
        args.Handled = true;
        if (steel)
            ent.Comp.Steel += count;
        else
            ent.Comp.Wood += count;
        StartRepair(ent, args.User);
    }

    private void OnResumeRepair(Entity<OutpostMachineComponent> ent, ref InteractHandEvent args)
    {
        if (!args.Handled && ent.Comp.Steel == 2 && ent.Comp.Wood == 4)
        {
            args.Handled = true;
            StartRepair(ent, args.User);
        }
    }

    private void StartRepair(Entity<OutpostMachineComponent> ent, EntityUid user)
    {
        if (ent.Comp.Steel == 2 && ent.Comp.Wood == 4)
            _delays.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(10),
                new OutpostRepairDoAfterEvent(), ent, target: ent)
            { BreakOnDamage = true, BreakOnMove = true, NeedHand = true, BreakOnHandChange = false, BreakOnDropItem = false, DistanceThreshold = 2 });
        else
            _popup.PopupEntity(Loc.GetString("mm-repair-stock", ("steel", ent.Comp.Steel), ("wood", ent.Comp.Wood)), ent, user);
    }

    private void OnRepaired(Entity<OutpostMachineComponent> ent, ref OutpostRepairDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || ent.Comp.Steel != 2 || ent.Comp.Wood != 4 || !TryComp<DamageableComponent>(ent, out var hp))
            return;
        ent.Comp.Steel = ent.Comp.Wood = 0;
        args.Handled = true;
        _damage.SetAllDamage(ent.Owner, hp, 0);
    }

    private void OnExamined(Entity<OutpostMachineComponent> ent, ref ExaminedEvent args)
    {
        if (!Working(ent))
            args.PushMarkup(Loc.GetString("mm-machine-offline"));
        if (TryComp<DamageableComponent>(ent, out var hp) && hp.TotalDamage > 0)
            args.PushMarkup(Loc.GetString("mm-repair-stock", ("steel", ent.Comp.Steel), ("wood", ent.Comp.Wood)));
    }
}
