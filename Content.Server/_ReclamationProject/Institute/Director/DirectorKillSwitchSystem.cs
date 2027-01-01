// #Reclamation Project - the Director's kill switch button (user, 2026-12-21). See DirectorKillSwitch.cs in Content.Shared.
using System.Linq;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Actions;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Director;

public sealed class DirectorKillSwitchSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly InstituteOverwatchSystem _overwatch = default!;
    [Dependency] private readonly InstituteRelayPadSystem _pads = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DirectorKillSwitchComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DirectorKillSwitchComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DirectorKillSwitchComponent, OpenDirectorKillSwitchEvent>(OnOpen);
        SubscribeLocalEvent<DirectorKillSwitchComponent, DirectorKillSwitchMessage>(OnKill);
        SubscribeLocalEvent<DirectorKillSwitchComponent, DirectorTurnOnMessage>(OnTurnOn);
        SubscribeLocalEvent<DirectorKillSwitchComponent, DirectorKillSwitchRefreshMessage>((ent, comp, _) => SendState((ent, comp)));
    }

    private void OnMapInit(Entity<DirectorKillSwitchComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionProto);
        _ui.SetUi(ent.Owner, DirectorKillSwitchUiKey.Key, new InterfaceData("DirectorKillSwitchBoundUserInterface"));
    }

    private void OnShutdown(Entity<DirectorKillSwitchComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.Action);
    }

    private void OnOpen(Entity<DirectorKillSwitchComponent> ent, ref OpenDirectorKillSwitchEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, DirectorKillSwitchUiKey.Key, ent.Owner);
        SendState(ent);
    }

    private void OnKill(Entity<DirectorKillSwitchComponent> ent, ref DirectorKillSwitchMessage args)
    {
        if (TryGetEntity(args.Target, out var target) && TryGetEntity(args.Pad, out var pad))
        {
            if (_overwatch.CanBring(target.Value))
                _overwatch.Bring(ent.Owner, target.Value, pad.Value);
            else
                _overwatch.KillSwitch(ent.Owner, target.Value, pad.Value);
        }
        SendState(ent);
    }

    private void OnTurnOn(Entity<DirectorKillSwitchComponent> ent, ref DirectorTurnOnMessage args)
    {
        if (TryGetEntity(args.Target, out var target))
            _overwatch.TurnOn(ent.Owner, target.Value);
        SendState(ent);
    }

    /// <summary>Everyone the Director can shut down (or, Institute Humans, bring in) right now, nearest-name order.</summary>
    public List<DirectorKillSwitchTarget> Targets()
    {
        var list = new List<DirectorKillSwitchTarget>();
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent>();
        while (query.MoveNext(out var uid, out var humanoid))
        {
            var bring = _overwatch.CanBring(uid);
            if (!bring && !_overwatch.CanKillSwitch(uid))
                continue;
            var race = _proto.TryIndex<SpeciesPrototype>(humanoid.Species, out var species)
                ? Loc.GetString(species.Name)
                : humanoid.Species.Id;
            list.Add(new DirectorKillSwitchTarget(GetNetEntity(uid), Name(uid), race, _overwatch.IsShutDown(uid), bring));
        }
        return list.OrderBy(t => t.Race).ThenBy(t => t.Name).ToList();
    }

    private void SendState(Entity<DirectorKillSwitchComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, DirectorKillSwitchUiKey.Key))
            return;
        _ui.SetUiState(ent.Owner, DirectorKillSwitchUiKey.Key,
            new DirectorKillSwitchBoundUiState(Targets(), _pads.GetPads(ent.Owner)));
    }
}

/// <summary>On somebody the kill switch put to sleep, so a Director can turn them back on.</summary>
[RegisterComponent]
public sealed partial class InstituteShutDownComponent : Component
{
    [ViewVariables] public TimeSpan Until;
}
