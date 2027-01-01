using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared.Explosion.Components;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;

namespace Content.Server._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - the window where you type in a bomb's time and make it silent (user, 2026-12-27).</summary>
public sealed class BombTimerSystem : EntitySystem
{
    [Dependency] private readonly DefusableSystem _defusable = default!;
    [Dependency] private readonly FissionChargeSystem _charge = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly TriggerSystem _trigger = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BombTimerComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        Subs.BuiEvents<BombTimerComponent>(BombTimerUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((uid, comp, _) => Refresh((uid, comp)));
            subs.Event<BombTimerSetMessage>(OnSet);
        });
    }

    private void OnVerbs(Entity<BombTimerComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Hands == null || !CanSet(ent))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("bomb-timer-verb"),
            Priority = 11,
            Act = () => _ui.TryOpenUi(ent.Owner, BombTimerUiKey.Key, user),
        });
    }

    private bool CanSet(EntityUid uid)
        => TryComp<DefusableComponent>(uid, out var bomb) && bomb is { Activated: false, Usable: true }
           && HasComp<OnUseTimerTriggerComponent>(uid);

    private void Refresh(Entity<BombTimerComponent> ent)
    {
        if (!TryComp<OnUseTimerTriggerComponent>(ent, out var timer))
            return;

        // A fission charge also has a yield dial, in tiles across (user, 2026-12-27).
        var tiles = 0;
        var minTiles = 0;
        var maxTiles = 0;
        if (TryComp<FissionChargeComponent>(ent, out var charge))
        {
            tiles = charge.Tiles;
            minTiles = charge.MinTiles;
            maxTiles = charge.MaxTiles;
        }

        _ui.SetUiState(ent.Owner, BombTimerUiKey.Key,
            new BombTimerBuiState((int) timer.Delay, timer.Silent, ent.Comp.MinSeconds, ent.Comp.MaxSeconds, tiles, minTiles, maxTiles));
    }

    private void OnSet(Entity<BombTimerComponent> ent, ref BombTimerSetMessage args)
    {
        if (!CanSet(ent) || !TryComp<OnUseTimerTriggerComponent>(ent, out var timer))
        {
            _ui.CloseUi(ent.Owner, BombTimerUiKey.Key);
            return;
        }

        if (args.Seconds < ent.Comp.MinSeconds || args.Seconds > ent.Comp.MaxSeconds)
            return;

        timer.Delay = args.Seconds;
        timer.Silent = args.Silent;
        if (args.Tiles > 0 && TryComp<FissionChargeComponent>(ent, out var charge))
            _charge.SetTiles((ent.Owner, charge), args.Tiles);
        if (args.Start)
        {
            if (_trigger.TryPacifiedBlockArm(ent, args.Actor))
                return;
            _ui.CloseUi(ent.Owner, BombTimerUiKey.Key);
            _defusable.TryStartCountdown(ent, args.Actor, Comp<DefusableComponent>(ent));
            return;
        }

        _popup.PopupEntity(Loc.GetString(args.Silent ? "bomb-timer-set-silent" : "bomb-timer-set",
            ("minutes", args.Seconds / 60), ("seconds", args.Seconds % 60)), ent, args.Actor);
        if (TryComp<FissionChargeComponent>(ent, out var set))
            _popup.PopupEntity(Loc.GetString("fission-charge-size-set",
                ("tiles", (int) MathF.Round(_charge.TilesNow((ent.Owner, set))))), ent, args.Actor);
        Refresh(ent);
    }
}
