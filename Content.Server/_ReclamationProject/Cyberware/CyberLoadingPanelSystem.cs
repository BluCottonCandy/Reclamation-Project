// #Reclamation Project - augments: the Loading Panel. One window for every augment that takes darts, vials,
// ammo or cells. Hold the item, press Load on the augment.
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberLoadingPanelSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly CyberFeaturesSystem _features = default!;
    [Dependency] private readonly CyberArmRifleSystem _armRifle = default!;
    [Dependency] private readonly Content.Shared.Storage.EntitySystems.SharedStorageSystem _storage = default!;
    [Dependency] private readonly Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem _solution = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberLoadingPanelComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CyberLoadingPanelComponent, OpenCyberLoadingPanelEvent>(OnOpen);
        SubscribeLocalEvent<CyberLoadingPanelComponent, CyberLoadingLoadMessage>(OnLoad);
        SubscribeLocalEvent<CyberLoadingPanelComponent, CyberLoadingEjectMessage>(OnEject);
        SubscribeLocalEvent<CyberLoadingPanelComponent, CyberLoadingOpenMessage>(OnOpenInventory);
    }

    /// <summary>Things on this body that take ammo: the Iatric Monitor, and pop-out guns.</summary>
    public List<(EntityUid Target, EntityUid Augment)> GetTargets(EntityUid body)
    {
        var list = new List<(EntityUid, EntityUid)>();
        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (!aug.Active)
                continue;

            if (HasComp<CyberIatricComponent>(uid) || HasComp<CyberStimTankComponent>(uid))
                list.Add((uid, uid));

            if (TryComp<CyberPopOutComponent>(uid, out var popOut)
                && popOut.Index < popOut.Items.Count
                && IsReloadable(popOut.Items[popOut.Index]))
            {
                list.Add((_features.GetOrMake((uid, popOut)), uid));
            }
        }

        return list;
    }

    private bool IsReloadable(EntProtoId id)
    {
        if (!_proto.TryIndex(id, out var proto))
            return false;

        return proto.TryGetComponent<BallisticAmmoProviderComponent>(out _, _factory)
               || proto.TryGetComponent<MagazineAmmoProviderComponent>(out _, _factory)
               || proto.TryGetComponent<CyberLaserComponent>(out _, _factory);
    }

    private void OnShutdown(Entity<CyberLoadingPanelComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnOpen(Entity<CyberLoadingPanelComponent> ent, ref OpenCyberLoadingPanelEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, CyberLoadingPanelUiKey.Key, ent.Owner);
        SendState(ent);
    }

    private bool IsMine(EntityUid body, EntityUid target)
    {
        foreach (var (t, _) in GetTargets(body))
        {
            if (t == target)
                return true;
        }

        return false;
    }

    private void OnLoad(Entity<CyberLoadingPanelComponent> ent, ref CyberLoadingLoadMessage args)
    {
        var target = GetEntity(args.Target);
        if (!IsMine(ent, target))
            return;

        if (_hands.GetActiveItem(ent.Owner) is not { } held)
        {
            _popup.PopupEntity(Loc.GetString("cyber-loading-hold-something"), ent, ent);
            return;
        }

        LoadInto(ent, target, held);
        SendState(ent);
    }

    /// <summary>Loads <paramref name="item"/> the same way using it on the gun or monitor would.</summary>
    public bool LoadInto(EntityUid user, EntityUid target, EntityUid item)
    {
        // Iatric Monitor: the vial or injector goes into its inventory.
        if (HasComp<CyberIatricComponent>(target))
            return _features.TryLoadIatric(target, item, user);

        // Combat Stim tank: pour the held container's chems in.
        if (TryComp<CyberStimTankComponent>(target, out var stim))
        {
            if (!_solution.TryGetSolution(target, stim.Solution, out var tank, out var tankSol)
                || !_solution.TryGetDrainableSolution(item, out var from, out var fromSol)
                || fromSol.Volume <= FixedPoint2.Zero || tankSol.AvailableVolume <= FixedPoint2.Zero)
            {
                _popup.PopupEntity(Loc.GetString("cyber-loading-doesnt-fit", ("item", Name(item))), user, user);
                return false;
            }

            var moved = _solution.SplitSolution(from.Value, FixedPoint2.Min(fromSol.Volume, tankSol.AvailableVolume));
            _solution.TryAddSolution(tank.Value, moved);
            _popup.PopupEntity(Loc.GetString("cyber-stim-tank-filled", ("amount", moved.Volume)), user, user);
            return true;
        }

        var ev = new InteractUsingEvent(user, item, target, Transform(target).Coordinates);
        RaiseLocalEvent(target, ev);
        if (!ev.Handled)
            _popup.PopupEntity(Loc.GetString("cyber-loading-doesnt-fit", ("item", Name(item))), user, user);

        return ev.Handled;
    }

    // #Reclamation Project - the arm rifle's "Open": shows its 6-slot ammo inventory
    private void OnOpenInventory(Entity<CyberLoadingPanelComponent> ent, ref CyberLoadingOpenMessage args)
    {
        var target = GetEntity(args.Target);
        if (!IsMine(ent, target) || !HasComp<Content.Shared.Storage.StorageComponent>(target))
            return;

        _storage.OpenStorageUI(target, ent.Owner);
    }

    private void OnEject(Entity<CyberLoadingPanelComponent> ent, ref CyberLoadingEjectMessage args)
    {
        var target = GetEntity(args.Target);
        if (args.Slot == StimTankSlot && IsMine(ent, target))
        {
            DrainTank(ent, target);
            SendState(ent);
            return;
        }

        if (!IsMine(ent, target) || !_slots.TryGetSlot(target, args.Slot, out var slot) || !slot.HasItem)
            return;

        _slots.TryEjectToHands(target, slot, ent.Owner);
        SendState(ent);
    }

    public const string StimTankSlot = "stim_tank";

    /// <summary>Empties the stim tank into the held container (or out, if you hold nothing that takes it).</summary>
    public void DrainTank(EntityUid user, EntityUid target)
    {
        if (!TryComp<CyberStimTankComponent>(target, out var stim)
            || !_solution.TryGetSolution(target, stim.Solution, out var tank, out var tankSol)
            || tankSol.Volume <= FixedPoint2.Zero)
            return;

        if (_hands.GetActiveItem(user) is { } held && _solution.TryGetRefillableSolution(held, out var into, out var intoSol))
        {
            var moved = _solution.SplitSolution(tank.Value, FixedPoint2.Min(tankSol.Volume, intoSol.AvailableVolume));
            _solution.TryAddSolution(into.Value, moved);
            return;
        }

        _solution.RemoveAllSolution(tank.Value);
    }

    public CyberLoadingPanelState BuildState(EntityUid body)
    {
        var entries = new List<CyberLoadingEntry>();
        foreach (var (target, augment) in GetTargets(body))
        {
            var entry = new CyberLoadingEntry { Target = GetNetEntity(target), Name = Name(augment) };

            var count = new GetAmmoCountEvent();
            RaiseLocalEvent(target, ref count);
            if (count.Capacity > 0)
                entry.Ammo = $"{count.Count}/{count.Capacity}";

            // #Reclamation Project - the arm rifle opens its inventory instead of loading
            if (HasComp<CyberArmRifleComponent>(target))
            {
                entry.Opens = true;
                entry.Ammo = Loc.GetString("cyber-arm-rifle-rounds", ("count", count.Count));
            }
            else if (HasComp<CyberInjectorHandComponent>(target))
            {
                // the injector hand opens its 4-slot dart inventory too
                entry.Opens = true;
                entry.Ammo = Loc.GetString("cyber-injector-hand-darts", ("count", count.Count));
            }
            else if (HasComp<CyberIatricComponent>(target) && TryComp<Content.Shared.Storage.StorageComponent>(target, out var iatricStorage))
            {
                // the iatric monitor opens its inventory of vials and injectors
                entry.Opens = true;
                entry.Ammo = Loc.GetString("cyber-iatric-items", ("count", iatricStorage.Container.ContainedEntities.Count));
            }

            if (TryComp<CyberStimTankComponent>(target, out var stim)
                && _solution.TryGetSolution(target, stim.Solution, out _, out var tankSol))
            {
                entry.Ammo = $"{tankSol.Volume}/{tankSol.MaxVolume}u";
                entry.Slots.Add(new CyberLoadingSlot
                {
                    Id = StimTankSlot,
                    Label = Loc.GetString("cyber-stim-tank-label"),
                    Content = tankSol.Volume > FixedPoint2.Zero ? $"{tankSol.Volume}u" : null,
                });
            }

            if (TryComp<ItemSlotsComponent>(target, out var slots))
            {
                foreach (var (id, slot) in slots.Slots)
                {
                    var label = string.IsNullOrEmpty(slot.Name) ? id
                        : Loc.TryGetString(slot.Name, out var loc) ? loc : slot.Name;
                    entry.Slots.Add(new CyberLoadingSlot
                    {
                        Id = id,
                        Label = label,
                        Content = slot.Item is { } item ? Name(item) : null,
                    });
                }
            }

            entries.Add(entry);
        }

        var held = _hands.GetActiveItem(body) is { } h ? Name(h) : null;
        return new CyberLoadingPanelState(entries, held);
    }

    private void SendState(EntityUid body)
    {
        _ui.SetUiState(body, CyberLoadingPanelUiKey.Key, BuildState(body));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + TimeSpan.FromSeconds(1);

        // Give or take the Loading Panel button, and keep open windows up to date.
        var query = EntityQueryEnumerator<CyberBodyComponent>();
        while (query.MoveNext(out var body, out _))
        {
            var wants = GetTargets(body).Count > 0;
            var has = TryComp<CyberLoadingPanelComponent>(body, out var panel);
            if (wants && !has)
            {
                panel = AddComp<CyberLoadingPanelComponent>(body);
                _actions.AddAction(body, ref panel.ActionEntity, panel.Action);
                _ui.SetUi(body, CyberLoadingPanelUiKey.Key,
                    new InterfaceData("CyberLoadingPanelBoundUserInterface", 0f, false));
            }
            else if (!wants && has)
            {
                _ui.CloseUi(body, CyberLoadingPanelUiKey.Key);
                RemComp<CyberLoadingPanelComponent>(body);
            }
            else if (has && _ui.IsUiOpen(body, CyberLoadingPanelUiKey.Key))
            {
                SendState(body);
            }
        }
    }
}
