// #Reclamation Project - augments: the Director's kill switch for Institute-made augments, and cutting a backdoor out.
using System.Linq;
using Content.Server.Popups;
using Content.Shared._Misfits.Special;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberImplantControlSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    /// <summary>Intelligence needed to find and cut a backdoor.</summary>
    public const int BackdoorIntelligence = 8;
    public const float BackdoorBreakChance = 0.5f;
    public static readonly TimeSpan BackdoorTime = TimeSpan.FromSeconds(30);

    private readonly List<string> _log = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberImplantControlComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CyberImplantControlComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CyberImplantControlComponent, OpenImplantControlEvent>(OnOpen);
        SubscribeLocalEvent<CyberImplantControlComponent, CyberImplantControlToggleMessage>(OnToggle);
        SubscribeLocalEvent<CyberImplantControlComponent, CyberImplantControlAllMessage>(OnAll);
        SubscribeLocalEvent<CyberImplantControlComponent, CyberImplantControlRefreshMessage>(OnRefresh);

        SubscribeLocalEvent<CyberBodyComponent, GetVerbsEvent<Verb>>(OnBodyVerbs);
        SubscribeLocalEvent<CyberBodyComponent, CyberBackdoorCutDoAfterEvent>(OnBackdoorCut);
    }

    private void OnMapInit(Entity<CyberImplantControlComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
        _ui.SetUi(ent.Owner, CyberImplantControlUiKey.Key, new InterfaceData("CyberImplantControlBoundUserInterface", 0f, false));
    }

    private void OnShutdown(Entity<CyberImplantControlComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnOpen(Entity<CyberImplantControlComponent> ent, ref OpenImplantControlEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, CyberImplantControlUiKey.Key, ent.Owner);
        SendState(ent);
    }

    private void OnRefresh(Entity<CyberImplantControlComponent> ent, ref CyberImplantControlRefreshMessage args)
    {
        SendState(ent);
    }

    private void OnToggle(Entity<CyberImplantControlComponent> ent, ref CyberImplantControlToggleMessage args)
    {
        if (GetEntity(args.Augment) is { Valid: true } augment
            && TryComp<CyberAugmentComponent>(augment, out var aug)
            && aug.InstituteMade)
            Switch(augment, aug, args.ShutDown);

        SendStateToAll();
    }

    private void OnAll(Entity<CyberImplantControlComponent> ent, ref CyberImplantControlAllMessage args)
    {
        if (GetEntity(args.Body) is { Valid: true } body)
        {
            foreach (var (uid, aug) in _cyber.GetAugments(body).ToList())
            {
                if (aug.InstituteMade)
                    Switch(uid, aug, args.ShutDown);
            }
        }

        SendStateToAll();
    }

    /// <summary>Shut one augment off or turn it on. Nothing happens when its backdoor was cut out or it's broken.</summary>
    public void Switch(EntityUid augment, CyberAugmentComponent aug, bool shutDown)
    {
        if (aug.BackdoorCut || aug.Broken || aug.ShutDown == shutDown)
            return;

        _cyber.SetShutDown(augment, shutDown, aug);
        var name = Name(augment);
        if (aug.Body is not { } body)
            return;

        var who = Name(body);
        if (shutDown)
        {
            _stun.TryParalyze(body, TimeSpan.FromSeconds(2), true);
            _damage.TryChangeDamage(body, new DamageSpecifier { DamageDict = { ["Shock"] = 5 } }, true, false);
            _popup.PopupEntity(Loc.GetString("cyber-control-jolt", ("augment", name)), body, body, PopupType.LargeCaution);
            AddLog(Loc.GetString("cyber-control-log-off", ("augment", name), ("person", who)));
        }
        else
        {
            _popup.PopupEntity(Loc.GetString("cyber-control-back-on", ("augment", name)), body, body, PopupType.Medium);
            AddLog(Loc.GetString("cyber-control-log-on", ("augment", name), ("person", who)));
        }
    }

    private void AddLog(string line)
    {
        _log.Add(line);
        if (_log.Count > 30)
            _log.RemoveAt(0);
    }

    private CyberImplantControlState BuildState()
    {
        var entries = new List<CyberImplantControlEntry>();
        var query = EntityQueryEnumerator<CyberAugmentComponent>();
        while (query.MoveNext(out var uid, out var aug))
        {
            if (!aug.InstituteMade || aug.Body is not { } body || TerminatingOrDeleted(body))
                continue;

            entries.Add(new CyberImplantControlEntry
            {
                Augment = GetNetEntity(uid),
                Body = GetNetEntity(body),
                Person = Name(body),
                AugmentName = Name(uid),
                ShutDown = aug.ShutDown,
                SignalLost = aug.BackdoorCut,
                Broken = aug.Broken,
            });
        }

        entries.Sort((a, b) => string.Compare(a.Person, b.Person, StringComparison.CurrentCultureIgnoreCase));
        return new CyberImplantControlState(entries, new List<string>(_log));
    }

    private void SendState(EntityUid director)
    {
        _ui.SetUiState(director, CyberImplantControlUiKey.Key, BuildState());
    }

    public void SendStateToAll()
    {
        var state = BuildState();
        var query = EntityQueryEnumerator<CyberImplantControlComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_ui.IsUiOpen(uid, CyberImplantControlUiKey.Key))
                _ui.SetUiState(uid, CyberImplantControlUiKey.Key, state);
        }
    }

    #region Cutting a backdoor out

    private bool HasPulsingTool(EntityUid user)
    {
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (_tool.HasQuality(held, "Pulsing"))
                return true;
        }

        return false;
    }

    private void OnBodyVerbs(Entity<CyberBodyComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var hasDoor = _cyber.GetAugments(ent).Any(a => a.Comp.InstituteMade && !a.Comp.BackdoorCut && !a.Comp.Broken);
        if (!hasDoor)
            return;

        var user = args.User;
        var target = ent.Owner;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("cyber-backdoor-verb"),
            Act = () => StartCut(user, target),
        });
    }

    private void StartCut(EntityUid user, EntityUid target)
    {
        if (!HasPulsingTool(user))
        {
            _popup.PopupEntity(Loc.GetString("cyber-backdoor-need-tool"), target, user);
            return;
        }

        if (_special.GetEffective(user, SpecialStat.Intelligence) < BackdoorIntelligence)
        {
            _popup.PopupEntity(Loc.GetString("cyber-backdoor-too-dumb"), target, user);
            return;
        }

        var args = new DoAfterArgs(EntityManager, user, BackdoorTime, new CyberBackdoorCutDoAfterEvent(), target, target)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        _doAfter.TryStartDoAfter(args);
    }

    private void OnBackdoorCut(Entity<CyberBodyComponent> ent, ref CyberBackdoorCutDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;
        var candidates = _cyber.GetAugments(ent)
            .Where(a => a.Comp.InstituteMade && !a.Comp.BackdoorCut && !a.Comp.Broken)
            .ToList();
        if (candidates.Count == 0)
            return;

        var (uid, aug) = _random.Pick(candidates);
        aug.BackdoorCut = true;
        Dirty(uid, aug);
        if (aug.ShutDown)
            _cyber.SetShutDown(uid, false, aug);

        if (_random.Prob(BackdoorBreakChance))
        {
            _cyber.Break(uid, aug);
            _popup.PopupEntity(Loc.GetString("cyber-backdoor-broke", ("augment", Name(uid))), ent, args.User, PopupType.MediumCaution);
        }
        else
        {
            _popup.PopupEntity(Loc.GetString("cyber-backdoor-done", ("augment", Name(uid))), ent, args.User, PopupType.Medium);
        }

        SendStateToAll();
    }

    #endregion
}
