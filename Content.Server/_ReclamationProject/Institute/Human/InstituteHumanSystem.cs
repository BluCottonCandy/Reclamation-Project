// #Reclamation Project - see InstituteHuman.cs in Content.Shared (user, 2026-12-23).
using System.Linq;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.Administration;
using Content.Shared._ReclamationProject.Institute.Human;
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Actions;
using Content.Shared.Body.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Popups;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute.Human;

public sealed class InstituteHumanSystem : EntitySystem
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InstituteOverwatchSystem _overwatch = default!;
    [Dependency] private readonly InstituteRelaySystem _relay = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly QuickDialogSystem _dialog = default!;

    // Kept by mind, so an answer lasts the whole round, in a new body too.
    private readonly Dictionary<(EntityUid Mind, InstituteAccessKind Kind), string> _requested = new();
    private readonly HashSet<(EntityUid Mind, InstituteAccessKind Kind)> _approved = new();
    private TimeSpan _nextSweep;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteHumanComponent, InstituteAskRadioEvent>((uid, _, args) => OnAsk(uid, InstituteAccessKind.Radio, args));
        SubscribeLocalEvent<InstituteHumanComponent, InstituteAskRelayEvent>((uid, _, args) => OnAsk(uid, InstituteAccessKind.Relay, args));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _requested.Clear();
            _approved.Clear();
            _nextSweep = TimeSpan.Zero;
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextSweep)
            return;
        _nextSweep = _timing.CurTime + SweepInterval;

        // A sweep covers every way to get this body or lose a part: spawning, the synth vat, surgery, a job's own implants.
        var bodies = new List<Entity<InstituteHumanComponent>>();
        var query = EntityQueryEnumerator<InstituteHumanComponent>();
        while (query.MoveNext(out var uid, out var comp))
            bodies.Add((uid, comp));
        foreach (var body in bodies)
            Sync(body);
    }

    /// <summary>Gives this body exactly what it may use right now, and an ask button for what it may not.</summary>
    private void Sync(Entity<InstituteHumanComponent> ent)
    {
        if (TerminatingOrDeleted(ent))
            return;

        if (!ent.Comp.RelayGiven)
        {
            ent.Comp.RelayGiven = true;
            if (!_relay.HasRelayOrgan(ent))
                _relay.TryAddRelayOrgan(ent, ent.Comp.RelayOrgan);
        }

        var hasMind = _mind.TryGetMind(ent, out var mind, out _);

        // Radio. Institute jobs already have it in their uplink implant and don't have to ask.
        var radio = hasMind && _approved.Contains((mind, InstituteAccessKind.Radio));
        if (ent.Comp.GivenRadio is { } given && (!radio || TerminatingOrDeleted(given)))
        {
            if (!TerminatingOrDeleted(given))
                _implants.ForceRemove(ent, given);
            ent.Comp.GivenRadio = null;
        }
        if (radio && !HasRadio(ent))
            ent.Comp.GivenRadio = _implants.AddImplant(ent, ent.Comp.RadioImplant);
        SetButton(ent, ref ent.Comp.AskRadio, ent.Comp.AskRadioAction, !radio && !HasRadio(ent));

        // Relay. It only works while the chip is in their head. A command chip works without asking.
        var chip = _relay.HasRelayOrgan(ent);
        var command = _body.GetBodyOrgans(ent).Any(o => TryComp<InstituteRelayImplantComponent>(o.Id, out var c) && c.CanSelfRelay);
        var relay = hasMind && _approved.Contains((mind, InstituteAccessKind.Relay));
        if (relay && chip && !HasComp<InstitutePadTravelerComponent>(ent))
        {
            AddComp<InstitutePadTravelerComponent>(ent);
            ent.Comp.GivenRelayUse = true;
        }
        else if (ent.Comp.GivenRelayUse && (!relay || !chip))
        {
            RemComp<InstitutePadTravelerComponent>(ent);
            ent.Comp.GivenRelayUse = false;
        }
        SetButton(ent, ref ent.Comp.AskRelay, ent.Comp.AskRelayAction, chip && !command && !relay);
    }

    private void SetButton(EntityUid body, ref EntityUid? action, string proto, bool show)
    {
        if (show)
        {
            _actions.AddAction(body, ref action, proto);
            return;
        }
        if (action is not { } old)
            return;
        _actions.RemoveAction(body, old);
        if (!TerminatingOrDeleted(old))
            QueueDel(old);
        action = null;
    }

    private bool HasRadio(EntityUid body)
        => TryComp<ImplantedComponent>(body, out var implanted) &&
           implanted.ImplantContainer.ContainedEntities.Any(HasComp<InstituteCommsComponent>);

    private void OnAsk(EntityUid body, InstituteAccessKind kind, InstantActionEvent args)
    {
        if (args.Handled || args.Performer != body || !TryComp<ActorComponent>(body, out var actor) || !_mind.TryGetMind(body, out var mind, out _))
            return;
        args.Handled = true;

        if (_requested.ContainsKey((mind, kind)))
        {
            _popup.PopupEntity(Loc.GetString("institute-human-ask-waiting"), body, body);
            return;
        }

        var session = actor.PlayerSession;
        _dialog.OpenDialog<LongString>(session, Loc.GetString(KindKey("institute-human-ask", kind)), Loc.GetString("institute-human-ask-why"), reason =>
        {
            if (!TerminatingOrDeleted(body) && session.AttachedEntity == body)
                Ask(body, kind, reason.String);
        });
    }

    private static string KindKey(string key, InstituteAccessKind kind) => $"{key}-{kind.ToString().ToLowerInvariant()}";

    /// <summary>Ask the Director and Division Heads, saying why. They answer in their Overwatch window.</summary>
    public bool Ask(EntityUid body, InstituteAccessKind kind, string reason)
    {
        reason = reason.Trim();
        if (reason.Length > InstituteOverwatchSystem.MaxReasonLength)
            reason = reason[..InstituteOverwatchSystem.MaxReasonLength];
        if (kind == InstituteAccessKind.Overwatch || reason.Length == 0 || !HasComp<InstituteHumanComponent>(body) ||
            !_mind.TryGetMind(body, out var mind, out _) || _approved.Contains((mind, kind)) || !_requested.TryAdd((mind, kind), reason))
            return false;

        _popup.PopupEntity(Loc.GetString("institute-human-ask-sent"), body, body);
        _overwatch.TellHeads(Loc.GetString(KindKey("institute-human-request", kind), ("name", _overwatch.MindName(mind)), ("reason", reason)));
        _overwatch.RefreshAll();
        return true;
    }

    /// <summary>The answer. The caller has already checked that a Director or Head gave it.</summary>
    public bool Decide(EntityUid mind, InstituteAccessKind kind, bool approve)
    {
        var asked = _requested.Remove((mind, kind));
        string answer;
        if (approve)
        {
            if (!asked)
                return false;
            _approved.Add((mind, kind));
            answer = "institute-human-approved";
        }
        else if (asked)
            answer = "institute-human-denied";
        else if (_approved.Remove((mind, kind)))
            answer = "institute-human-revoked";
        else
            return false;

        if (TryComp<MindComponent>(mind, out var comp) && comp.OwnedEntity is { } body && !TerminatingOrDeleted(body))
        {
            _popup.PopupEntity(Loc.GetString(KindKey(answer, kind)), body, body, PopupType.Medium);
            if (TryComp<InstituteHumanComponent>(body, out var human))
                Sync((body, human));
        }
        return true;
    }

    public List<InstituteOverwatchAccessEntry> Requests()
        => _requested.Where(r => !TerminatingOrDeleted(r.Key.Mind))
            .Select(r => new InstituteOverwatchAccessEntry(GetNetEntity(r.Key.Mind), _overwatch.MindName(r.Key.Mind), r.Value, r.Key.Kind))
            .OrderBy(e => e.Name).ToList();

    public List<InstituteOverwatchAccessEntry> Approved()
        => _approved.Where(a => !TerminatingOrDeleted(a.Mind))
            .Select(a => new InstituteOverwatchAccessEntry(GetNetEntity(a.Mind), _overwatch.MindName(a.Mind), kind: a.Kind))
            .OrderBy(e => e.Name).ToList();
}
