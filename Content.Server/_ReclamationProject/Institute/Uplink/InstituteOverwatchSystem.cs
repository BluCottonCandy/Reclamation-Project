// #Reclamation Project - Institute Overwatch. Every Institute member's uplink implant has an "Overwatch" button in the
// K menu. The window lets them watch the Institute's Gen 3 Synths, Coursers, Augmented Humans and Institute Humans
// (the bodies with a built-in tracker), anyone wearing an augment whose transmitter still works, or themselves:
//   - pick one person to get a live camera view of them, and only the lines they hear; or "everyone";
//   - each line shows when, which of them heard it, and who said it (by voice, so masks and voice changers still
//     work): talking and whispers within their earshot (muffled whispers come through in fragments, like for them),
//     and radio coming through their headset or built-in radio (except the Institute's own channel);
//   - the client can filter the log by who was speaking.
// It only takes notes while someone has the window open: each viewer gets their own short log that starts when they
// open it and is thrown away when they close it. The Director never shows up and is never listened through, and
// nobody is ever told they're being watched (the camera just adds them to the viewer's view range, quietly).
// Words in a language none of the hearers understands come through scrambled. Dead bodies hear nothing.
// Only the Director, Division Heads, the Elite Courser and the SRB Handler (the senior SRB job) read the log freely
// (user, 2026-12-21). Anyone else gets nothing at all (no camera, no list, no augment signals, no log) until they send
// the Director and Heads a message saying why they need it, and a Director or Head approves it (for the rest of the
// round) in their own Overwatch window, where the message shows up.
// People tracked only through an Advanced augment are listed in their own "Augment signals" section.
// Kill switch (user, 2026-12-21): the Director, and only the Director, can shut down a Gen 3 Synth, Courser or
// Augmented Human from this window: they fall asleep for ShutdownTime and are relayed alone onto a pad the Director picks.
using System.Linq;
using Content.Server._Misfits.WastelandMap;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Language;
using Content.Server.Radio;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.Institute.Human;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Shared.Explosion.Components;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared._ReclamationProject.Institute;
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Actions;
using Content.Shared.Bed.Sleep;
using Content.Shared.Humanoid;
using Content.Shared.StatusEffect;
using Content.Shared.Chat;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Language;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Institute.Uplink;

/// <summary>On the Institute uplink implant: the Overwatch button and window.</summary>
[RegisterComponent]
public sealed partial class InstituteOverwatchComponent : Component
{
    [DataField]
    public string ActionProto = "ActionOpenInstituteOverwatch";

    [DataField] public EntityUid? Action;
    [DataField] public EntityUid? Body;

    /// <summary>Who this viewer is watching (camera + only what they hear); null = everyone.</summary>
    [ViewVariables] public EntityUid? Watching;

    /// <summary>The session whose view range the watched body was added to.</summary>
    [ViewVariables] public ICommonSession? WatchSession;

    /// <summary>This viewer's log since they opened the window, oldest first. Not saved.</summary>
    [ViewVariables] public List<OverwatchLogLine> Log = new();
}

/// <summary>One line in a viewer's log.</summary>
public sealed record OverwatchLogLine(string Text, EntityUid? Speaker, string SpeakerName, List<EntityUid> Hearers);

public sealed class InstituteOverwatchSystem : EntitySystem
{
    /// <summary>How many lines each viewer's log keeps.</summary>
    public const int MaxLines = 300;

    /// <summary>The Institute already hears its own channel.</summary>
    private const string InstituteChannel = "InstituteRadio";

    private static readonly TimeSpan TargetRefresh = TimeSpan.FromSeconds(2);

    [Dependency] private readonly DirectorDisguiseSystem _disguise = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly WastelandMapSystem _map = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly LanguageSystem _language = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly ViewSubscriberSystem _viewSubscriber = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly InstituteCameraSystem _cameras = default!;
    [Dependency] private readonly InstituteRelaySystem _relay = default!;
    [Dependency] private readonly InstituteHumanSystem _instituteHumans = default!;
    [Dependency] private readonly InstituteRelayPadSystem _pads = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SleepingSystem _sleeping = default!;

    /// <summary>Races the Director's kill switch works on.</summary>
    public static readonly HashSet<string> KillSwitchSpecies = new() { "Gen3Synth", "Courser", "AugmentedHuman" };

    /// <summary>How long someone stays shut down after the kill switch.</summary>
    public static readonly TimeSpan ShutdownTime = TimeSpan.FromMinutes(2);

    /// <summary>Longest reason someone can give when asking for the log.</summary>
    public const int MaxReasonLength = 200;

    // Minds allowed to read the log this round (besides the heads), and minds waiting for an answer (with their reason).
    private readonly HashSet<EntityUid> _approved = new();
    private readonly Dictionary<EntityUid, string> _requested = new();

    // Lines heard this tick, merged so one thing heard by several of them is one line ("via A, B").
    private readonly Dictionary<string, PendingLine> _pending = new();
    private readonly List<string> _pendingOrder = new();

    // Bodies someone is watching right now: they're listened through too, even if not normally tracked.
    private readonly HashSet<EntityUid> _watched = new();
    private TimeSpan _nextTargetRefresh;

    private sealed class PendingLine(string body, EntityUid? speaker, string speakerName)
    {
        public readonly string Body = body;
        public readonly EntityUid? Speaker = speaker;
        public readonly string SpeakerName = speakerName;
        public readonly List<EntityUid> Hearers = new();
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteOverwatchComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<InstituteOverwatchComponent, EntGotRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<InstituteOverwatchComponent, OpenInstituteOverwatchEvent>(OnOpen);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchWatchMessage>(OnWatchMessage);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchHideCameraMessage>(OnHideCamera);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchRequestAccessMessage>(OnRequestAccess);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchDecideAccessMessage>(OnDecideAccess);
        SubscribeLocalEvent<InstituteOverwatchComponent, BoundUIClosedEvent>(OnClosed);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchKillSwitchMessage>(OnKillSwitch);
        SubscribeLocalEvent<InstituteOverwatchComponent, InstituteOverwatchTurnOnMessage>(OnTurnOn);
        SubscribeLocalEvent<InstituteOverwatchComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
        SubscribeLocalEvent<RadioDeliveredEvent>(OnRadio);
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(_ =>
        {
            _pending.Clear();
            _pendingOrder.Clear();
            _watched.Clear();
            _approved.Clear();
            _requested.Clear();
        });
    }

    #region Button and window

    private void OnImplanted(Entity<InstituteOverwatchComponent> ent, ref ImplantImplantedEvent args)
    {
        if (args.Implanted is not { } body)
            return;

        ent.Comp.Body = body;
        _ui.SetUi(ent.Owner, InstituteOverwatchUiKey.Key, new InterfaceData("InstituteOverwatchBoundUserInterface"));
        _actions.AddAction(body, ref ent.Comp.Action, ent.Comp.ActionProto, ent);
    }

    private void OnRemoved(Entity<InstituteOverwatchComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ImplanterComponent.ImplantSlotId || ent.Comp.Body is not { } body)
            return;

        _ui.CloseUi(ent.Owner, InstituteOverwatchUiKey.Key);
        StopWatching(ent);
        ent.Comp.Log.Clear();
        if (ent.Comp.Action is { } action)
        {
            _actions.RemoveAction(body, action);
            if (!TerminatingOrDeleted(action))
                QueueDel(action);
            ent.Comp.Action = null;
        }
        ent.Comp.Body = null;
    }

    private void OnOpen(Entity<InstituteOverwatchComponent> ent, ref OpenInstituteOverwatchEvent args)
    {
        if (args.Handled || ent.Comp.Body != args.Performer)
            return;

        args.Handled = true;
        // #Reclamation Project - the log is kept while the window is closed (user, 2026-12-19).
        _ui.OpenUi(ent.Owner, InstituteOverwatchUiKey.Key, args.Performer);
        SendState(ent);
    }

    private void OnClosed(Entity<InstituteOverwatchComponent> ent, ref BoundUIClosedEvent args)
    {
        if (args.UiKey is not InstituteOverwatchUiKey)
            return;

        StopWatching(ent);
    }

    private void OnShutdown(Entity<InstituteOverwatchComponent> ent, ref ComponentShutdown args)
    {
        StopWatching(ent);
    }

    private void OnWatchMessage(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchWatchMessage args)
    {
        EntityUid? target = null;
        if (args.Target is { } net)
        {
            if (!TryGetEntity(net, out var resolved))
                return;
            target = resolved;
        }

        SetWatching(ent, target);
    }

    /// <summary>Anyone who can look through the Institute's cameras can cloak them (user, 2026-12-29).</summary>
    private void OnHideCamera(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchHideCameraMessage args)
    {
        if (!TryGetEntity(args.Camera, out var camera) || TerminatingOrDeleted(camera) || !_cameras.CanHide(camera.Value))
            return;

        _cameras.SetHidden(camera.Value, args.Hidden);
        SendState(ent);
    }

    /// <summary>
    /// Watch one person (they must be someone the viewer may watch), or null for everyone. The log is kept: watching
    /// someone only shows what they heard, and going back to everyone shows it all again.
    /// Nothing is ever shown to the person being watched.
    /// </summary>
    public bool SetWatching(Entity<InstituteOverwatchComponent> ent, EntityUid? target)
    {
        // Relay pads, Institute cameras and charges are cameras for every Institute member (user, 2026-12-22,
        // 2026-12-27). People need Overwatch access.
        if (target is { } t && !IsPad(t) && !IsHardware(t) && (!CanHear(ent) || !CanWatch(ent.Comp.Body, t)))
            return false;

        StopWatching(ent);
        if (target is { } watched)
        {
            ent.Comp.Watching = watched;
            if (ent.Comp.Body is { } body && TryComp<ActorComponent>(body, out var actor))
            {
                // Let the viewer's game see around them for the camera view (like a security camera does).
                ent.Comp.WatchSession = actor.PlayerSession;
                _viewSubscriber.AddViewSubscriber(watched, actor.PlayerSession);
            }
        }

        RebuildWatched();
        SendState(ent);
        return true;
    }

    /// <summary>
    /// Everyone looking at one thing looks at another instead. A charge hands its watchers to the spot it went off on,
    /// so they see the blast instead of losing the picture (user, 2026-12-28).
    /// </summary>
    public void MoveWatchers(EntityUid from, EntityUid to)
    {
        var watchers = new List<Entity<InstituteOverwatchComponent>>();
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Watching == from)
                watchers.Add((uid, comp));
        }

        foreach (var watcher in watchers)
            SetWatching(watcher, to);
    }

    private void StopWatching(Entity<InstituteOverwatchComponent> ent)
    {
        if (ent.Comp.Watching is { } old && ent.Comp.WatchSession is { } session && !TerminatingOrDeleted(old))
            _viewSubscriber.RemoveViewSubscriber(old, session);
        ent.Comp.Watching = null;
        ent.Comp.WatchSession = null;
        RebuildWatched();
    }

    private void RebuildWatched()
    {
        _watched.Clear();
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.Watching is { } w)
                _watched.Add(w);
        }
    }

    /// <summary>The viewer can watch themselves and any living tracked body. Only a Director can watch another Director (user, 2026-12-22).</summary>
    private bool CanWatch(EntityUid? viewer, EntityUid target)
    {
        if (target == viewer || IsPad(target) || IsHardware(target))
            return true;
        return IsTracked(target) && (!IsDirector(target) || viewer is { } v && IsDirector(v));
    }

    /// <summary>#Reclamation Project - a deployed Institute relay pad: Overwatch can look and listen through it like a camera.</summary>
    private bool IsPad(EntityUid uid)
    {
        return HasComp<InstituteRelayPadComponent>(uid) && !TerminatingOrDeleted(uid);
    }

    /// <summary>#Reclamation Project - an Institute camera or a charge that has been put down (user, 2026-12-27).</summary>
    private bool IsHardware(EntityUid uid)
    {
        return HasComp<InstituteWatchedComponent>(uid) && !TerminatingOrDeleted(uid);
    }

    private bool IsTracked(EntityUid uid)
    {
        return _map.HasOverwatchTracker(uid) && TryComp<MobStateComponent>(uid, out var state) && !_mobState.IsDead(uid, state);
    }

    /// <summary>
    /// A Director: the Director race in any job, or whoever holds the Director job (user, 2026-12-21). Directors have the
    /// Director's powers (Overwatch, approving access, the kill switch), stay hidden from Overwatch (they're never
    /// listed, watched or listened through, augments included) and can't be shut down by the kill switch.
    /// </summary>
    public bool IsDirector(EntityUid body)
    {
        if (TryComp<HumanoidAppearanceComponent>(body, out var humanoid) && humanoid.Species == DirectorSpecies)
            return true;
        return _mind.TryGetMind(body, out var mindId, out _)
               && TryComp<InstituteMemberComponent>(mindId, out var member)
               && member.Job == InstituteUplinkSystem.Director;
    }

    public const string DirectorSpecies = "Director";

    public List<InstituteOverwatchTarget> BuildTargets(EntityUid? viewer, bool padsOnly = false)
    {
        if (padsOnly)
            return PadTargets();

        var director = viewer is { } v && IsDirector(v);
        var list = new List<InstituteOverwatchTarget>();
        if (viewer is { } self && !TerminatingOrDeleted(self))
            list.Add(new InstituteOverwatchTarget(GetNetEntity(self), Loc.GetString("institute-overwatch-you", ("name", Name(self)))));

        var others = new List<InstituteOverwatchTarget>();
        var query = EntityQueryEnumerator<MobStateComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            var otherDirector = IsDirector(uid);
            if (uid == viewer || !IsTracked(uid) || otherDirector && !director)
                continue;
            // Tracked only through an Advanced augment: their own section.
            others.Add(new InstituteOverwatchTarget(GetNetEntity(uid),
                otherDirector ? Loc.GetString("institute-overwatch-director", ("name", _disguise.InstituteName(uid))) : _disguise.InstituteName(uid), !_map.IsInstituteTracked(uid),
                killSwitch: director && CanKillSwitch(uid), shutDown: director && IsShutDown(uid)));
        }

        list.AddRange(others.OrderBy(t => t.Augment).ThenBy(t => t.Name));

        // Relay pads, Institute cameras and charges that have been put down: their own sections at the bottom.
        list.AddRange(PadTargets());
        return list;
    }

    private List<InstituteOverwatchTarget> PadTargets()
    {
        var pads = new List<InstituteOverwatchTarget>();
        var padQuery = EntityQueryEnumerator<InstituteRelayPadComponent>();
        while (padQuery.MoveNext(out var pad, out _))
        {
            if (!TerminatingOrDeleted(pad))
                pads.Add(new InstituteOverwatchTarget(GetNetEntity(pad), Name(pad), pad: true));
        }
        var hardware = new List<InstituteOverwatchTarget>();
        var watchedQuery = EntityQueryEnumerator<InstituteWatchedComponent>();
        while (watchedQuery.MoveNext(out var uid, out var watched))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var label = string.IsNullOrWhiteSpace(watched.Label) ? Name(uid) : Loc.GetString(watched.Label);
            if (watched.Kind == InstituteWatchKind.Charge)
            {
                // Charges read out what they are about to do, so Overwatch can see it coming (user, 2026-12-27).
                hardware.Add(new InstituteOverwatchTarget(GetNetEntity(uid), $"{label}{ChargeNote(uid)}", charge: true));
                continue;
            }

            if (watched.Spliced)
                label = $"{label} {Loc.GetString("institute-camera-spliced-label")}";

            hardware.Add(new InstituteOverwatchTarget(GetNetEntity(uid), label, camera: true,
                hidden: _cameras.CanHide(uid) ? _cameras.IsHidden(uid) : null));
        }

        return pads.OrderBy(t => t.Name)
            .Concat(hardware.OrderBy(t => t.Section).ThenBy(t => t.Name))
            .ToList();
    }

    /// <summary>What a charge is doing right now, for its line in the list: armed, counting down, or just sitting there.</summary>
    private string ChargeNote(EntityUid uid)
    {
        if (HasComp<ChargeAftermathComponent>(uid))
        {
            var signal = TryComp<TimedDespawnComponent>(uid, out var despawn) ? Math.Max(0, (int) MathF.Ceiling(despawn.Lifetime)) : 0;
            return Loc.GetString("institute-overwatch-charge-aftermath", ("seconds", signal));
        }

        if (TryComp<ActiveTimerTriggerComponent>(uid, out var timer))
        {
            var left = TimeSpan.FromSeconds(Math.Max(0, timer.TimeRemaining));
            return Loc.GetString("institute-overwatch-charge-counting", ("time", $"{left.Minutes:0}:{left.Seconds:00}"));
        }

        return Loc.GetString("institute-overwatch-charge-idle");
    }

    private void SendState(Entity<InstituteOverwatchComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, InstituteOverwatchUiKey.Key))
            return;

        var canHear = CanHear(ent);
        var isHead = IsHead(ent);
        var watchedNow = ent.Comp.Watching;
        var lines = !canHear
            ? new List<InstituteOverwatchLine>()
            : ent.Comp.Log
                .Where(l => watchedNow is not { } only || l.Hearers.Contains(only))
                .Select(l => new InstituteOverwatchLine(l.Text, l.Speaker is { } s && !TerminatingOrDeleted(s) ? GetNetEntity(s) : null, l.SpeakerName))
                .ToList();
        var watching = ent.Comp.Watching is { } w && !TerminatingOrDeleted(w) ? GetNetEntity(w) : (NetEntity?) null;
        var requested = TryViewerMind(ent, out var mind) && _requested.ContainsKey(mind);
        _ui.SetUiState(ent.Owner, InstituteOverwatchUiKey.Key,
            new InstituteOverwatchBoundUiState(lines, BuildTargets(ent.Comp.Body, padsOnly: !canHear), watching, canHear, requested, isHead,
                isHead ? AccessList(_requested.Keys, _requested).Concat(_instituteHumans.Requests()).ToList() : new(),
                isHead ? AccessList(_approved).Concat(_instituteHumans.Approved()).ToList() : new(),
                canHear && ent.Comp.Body is { } viewer && IsDirector(viewer) ? _pads.GetPads(viewer) : new()));
    }

    /// <summary>True while anyone has the Overwatch window open (nothing is noted down otherwise).</summary>
    /// <summary>Anyone who keeps an Overwatch log (window open or not).</summary>
    private bool AnyoneLooking()
    {
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Body != null && CanHear((uid, comp)))
                return true;
        }
        return false;
    }

    /// <summary>This viewer's log, as text (oldest first).</summary>
    /// <remarks>What the window shows: everything, or only what the person being watched heard.</remarks>
    public IReadOnlyList<string> GetLog(EntityUid implant)
    {
        return TryComp<InstituteOverwatchComponent>(implant, out var comp)
            ? comp.Log.Where(l => comp.Watching is not { } only || l.Hearers.Contains(only)).Select(l => l.Text).ToList()
            : new List<string>();
    }

    #endregion

    #region Log access

    private bool TryViewerMind(Entity<InstituteOverwatchComponent> ent, out EntityUid mind)
    {
        mind = default;
        return ent.Comp.Body is { } body && _mind.TryGetMind(body, out mind, out _);
    }

    /// <summary>The Director or a Division Head: they read the log freely and answer requests (user, 2026-12-21).</summary>
    private bool IsHeadMind(EntityUid mind)
    {
        return TryComp<InstituteMemberComponent>(mind, out var member)
               && (member.Job == InstituteUplinkSystem.Director || InstituteUplinkSystem.IsDivisionHead(member.Job.Id));
    }

    /// <summary>
    /// The Elite Courser and the SRB Handler read the log freely too, but don't answer requests (user, 2026-12-21).
    /// The Secretary and the Adjudicator have to ask like everyone else.
    /// </summary>
    private bool IsFreeReaderMind(EntityUid mind)
    {
        return TryComp<InstituteMemberComponent>(mind, out var member)
               && (InstituteUplinkSystem.EliteJobs.Contains(member.Job.Id) || member.Job == InstituteUplinkSystem.SRBHandler);
    }

    /// <summary>A Director (race or job) or a Division Head: reads the log freely and answers requests.</summary>
    public bool IsHead(Entity<InstituteOverwatchComponent> ent)
    {
        return ent.Comp.Body is { } body && IsDirector(body) || TryViewerMind(ent, out var mind) && IsHeadMind(mind);
    }

    /// <summary>May this viewer read the log: a head, or someone a head approved this round.</summary>
    public bool CanHear(Entity<InstituteOverwatchComponent> ent)
    {
        if (IsHead(ent))
            return true;
        return TryViewerMind(ent, out var mind) && (IsFreeReaderMind(mind) || _approved.Contains(mind));
    }

    private void OnRequestAccess(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchRequestAccessMessage args)
    {
        RequestAccess(ent, args.Reason);
    }

    /// <summary>
    /// Ask the Director and Heads for the log, saying why. A reason is required. Every Director and Head gets the
    /// message as a popup and in their Overwatch window, where they answer.
    /// </summary>
    public bool RequestAccess(Entity<InstituteOverwatchComponent> ent, string reason)
    {
        reason = reason.Trim();
        if (reason.Length > MaxReasonLength)
            reason = reason[..MaxReasonLength];
        if (reason.Length == 0 || !TryViewerMind(ent, out var mind) || CanHear(ent) || _requested.ContainsKey(mind))
            return false;
        _requested[mind] = reason;

        TellHeads(Loc.GetString("institute-overwatch-request-popup", ("name", MindName(mind)), ("reason", reason)));
        RefreshAll();
        return true;
    }

    /// <summary>A popup for every Director and Division Head.</summary>
    public void TellHeads(string message)
    {
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Body is { } head && IsHead((uid, comp)))
                _popup.PopupEntity(message, head, head, PopupType.Medium);
        }
    }

    private void OnDecideAccess(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchDecideAccessMessage args)
    {
        if (TryGetEntity(args.Mind, out var mind))
            DecideAccess(ent, mind.Value, args.Approve, args.Kind);
    }

    /// <summary>A head approves or denies a request, or takes an approval back.</summary>
    public bool DecideAccess(Entity<InstituteOverwatchComponent> ent, EntityUid mind, bool approve, InstituteAccessKind kind = InstituteAccessKind.Overwatch)
    {
        if (!IsHead(ent))
            return false;

        // An Institute Human's radio or relay.
        if (kind != InstituteAccessKind.Overwatch)
        {
            var decided = _instituteHumans.Decide(mind, kind, approve);
            RefreshAll();
            return decided;
        }

        string? popup = null;
        if (approve)
        {
            if (!_requested.Remove(mind))
                return false;
            _approved.Add(mind);
            popup = "institute-overwatch-request-approved";
        }
        else if (_requested.Remove(mind))
            popup = "institute-overwatch-request-denied";
        else if (_approved.Remove(mind))
        {
            popup = "institute-overwatch-access-revoked";
            // Whatever they had in the log goes too.
            var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
            while (query.MoveNext(out var uid, out var comp))
            {
                if (comp.Body is not { } body || !_mind.TryGetMind(body, out var m, out _) || m != mind)
                    continue;
                comp.Log.Clear();
                // No access: only pads can still be watched.
                if (comp.Watching is { } w && !IsPad(w))
                    StopWatching((uid, comp));
            }
        }
        else
            return false;

        if (TryComp<MindComponent>(mind, out var mindComp) && mindComp.OwnedEntity is { } owned)
            _popup.PopupEntity(Loc.GetString(popup), owned, owned, PopupType.Medium);

        RefreshAll();
        return true;
    }

    public string MindName(EntityUid mind)
    {
        if (TryComp<MindComponent>(mind, out var comp))
            return comp.CharacterName ?? (comp.OwnedEntity is { } owned ? Name(owned) : Name(mind));
        return Name(mind);
    }

    private List<InstituteOverwatchAccessEntry> AccessList(IEnumerable<EntityUid> minds, Dictionary<EntityUid, string>? reasons = null)
    {
        return minds.Where(m => !TerminatingOrDeleted(m))
            .Select(m => new InstituteOverwatchAccessEntry(GetNetEntity(m), MindName(m), reasons?.GetValueOrDefault(m) ?? string.Empty))
            .OrderBy(e => e.Name)
            .ToList();
    }

    public void RefreshAll()
    {
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out var uid, out var comp))
            SendState((uid, comp));
    }

    #endregion

    #region Kill switch

    /// <summary>A living Gen 3 Synth, Courser or Augmented Human (never the Director).</summary>
    public bool CanKillSwitch(EntityUid target)
    {
        return TryComp<HumanoidAppearanceComponent>(target, out var humanoid)
               && KillSwitchSpecies.Contains(humanoid.Species)
               && TryComp<MobStateComponent>(target, out var state) && !_mobState.IsDead(target, state)
               && !IsDirector(target);
    }

    private void OnKillSwitch(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchKillSwitchMessage args)
    {
        if (TryGetEntity(args.Target, out var target) && TryGetEntity(args.Pad, out var pad))
            KillSwitch(ent, target.Value, pad.Value);
    }

    /// <summary>
    /// The Director only: shut the target down (asleep for <see cref="ShutdownTime"/>) and relay them alone onto the pad.
    /// </summary>
    public bool KillSwitch(Entity<InstituteOverwatchComponent> ent, EntityUid target, EntityUid pad)
    {
        return ent.Comp.Body is { } director && KillSwitch(director, target, pad);
    }

    /// <summary>The same, from the Director's own body (their Kill switch button).</summary>
    public bool KillSwitch(EntityUid director, EntityUid target, EntityUid pad)
    {
        if (!IsDirector(director) || !CanKillSwitch(target))
            return false;
        if (!HasComp<InstituteRelayPadComponent>(pad) || TerminatingOrDeleted(pad) || !Transform(pad).Anchored)
        {
            _popup.PopupEntity(Loc.GetString("institute-pad-gone"), director, director);
            return false;
        }

        _popup.PopupEntity(Loc.GetString("institute-killswitch-target"), target, target, PopupType.LargeCaution);
        _status.TryAddStatusEffect<ForcedSleepingComponent>(target, "ForcedSleep", ShutdownTime, true);
        EnsureComp<InstituteShutDownComponent>(target).Until = _timing.CurTime + ShutdownTime;
        _relay.ForceRelay(target, Transform(pad).Coordinates);
        _popup.PopupEntity(Loc.GetString("institute-killswitch-done", ("name", _disguise.InstituteName(target))), director, director, PopupType.Medium);
        RefreshAll();
        return true;
    }

    /// <summary>A living Institute Human with the relay still in their head (never a Director).</summary>
    public bool CanBring(EntityUid target)
    {
        return HasComp<Content.Shared._ReclamationProject.Institute.Human.InstituteHumanComponent>(target)
               && TryComp<MobStateComponent>(target, out var state) && !_mobState.IsDead(target, state)
               && _relay.HasRelayOrgan(target)
               && !IsDirector(target);
    }

    /// <summary>
    /// The Director only: pull an Institute Human onto a pad through the relay in their head. Alone, and awake (user, 2026-12-23).
    /// </summary>
    public bool Bring(EntityUid director, EntityUid target, EntityUid pad)
    {
        if (!IsDirector(director) || !CanBring(target))
            return false;
        if (!HasComp<InstituteRelayPadComponent>(pad) || TerminatingOrDeleted(pad) || !Transform(pad).Anchored)
        {
            _popup.PopupEntity(Loc.GetString("institute-pad-gone"), director, director);
            return false;
        }

        _relay.ForceRelay(target, Transform(pad).Coordinates);
        _popup.PopupEntity(Loc.GetString("institute-bring-target"), target, target, PopupType.LargeCaution);
        _popup.PopupEntity(Loc.GetString("institute-bring-done", ("name", _disguise.InstituteName(target))), director, director, PopupType.Medium);
        return true;
    }

    /// <summary>Asleep because of the kill switch, and not for another reason.</summary>
    public bool IsShutDown(EntityUid target) =>
        TryComp<InstituteShutDownComponent>(target, out var down) && _timing.CurTime < down.Until && HasComp<ForcedSleepingComponent>(target);

    private void OnTurnOn(Entity<InstituteOverwatchComponent> ent, ref InstituteOverwatchTurnOnMessage args)
    {
        if (ent.Comp.Body is { } director && TryGetEntity(args.Target, out var target))
            TurnOn(director, target.Value);
    }

    /// <summary>A Director wakes up somebody who was shut down, before the time is over (user, 2026-12-23).</summary>
    public bool TurnOn(EntityUid director, EntityUid target)
    {
        if (!IsDirector(director) || !IsShutDown(target))
            return false;

        RemComp<InstituteShutDownComponent>(target);
        _status.TryRemoveStatusEffect(target, "ForcedSleep");
        _sleeping.TryWaking(target, true);
        _popup.PopupEntity(Loc.GetString("institute-killswitch-target-on"), target, target, PopupType.Large);
        _popup.PopupEntity(Loc.GetString("institute-killswitch-on-done", ("name", _disguise.InstituteName(target))), director, director, PopupType.Medium);
        RefreshAll();
        return true;
    }

    #endregion

    #region Listening

    /// <summary>A body Overwatch listens through right now: a tracked body (not the Director), or one being watched.</summary>
    private bool IsEar(EntityUid uid)
    {
        if (IsPad(uid))
            return _watched.Contains(uid);
        if (!TryComp<MobStateComponent>(uid, out var state) || _mobState.IsDead(uid, state))
            return false;
        if (_watched.Contains(uid))
            return true;
        return _map.HasOverwatchTracker(uid) && !IsDirector(uid);
    }

    private void OnSpoke(EntitySpokeEvent ev)
    {
        var source = ev.Source;
        if (TerminatingOrDeleted(source) || !AnyoneLooking())
            return;

        var range = ev.IsWhisper ? SharedChatSystem.WhisperMuffledRange : SharedChatSystem.VoiceRange;
        var sourcePos = _transform.GetMapCoordinates(source);
        var hearers = new List<EntityUid>();
        var clear = !ev.IsWhisper;
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (!IsEar(uid))
                continue;
            var pos = _transform.GetMapCoordinates(uid, xform);
            if (pos.MapId != sourcePos.MapId)
                continue;
            var distance = (pos.Position - sourcePos.Position).Length();
            if (distance > range || uid != source && !_chat.SharesVoiceGrid(source, uid))
                continue;
            hearers.Add(uid);
            if (distance <= SharedChatSystem.WhisperClearRange)
                clear = true;
        }

        // Relay pads someone is watching hear like a body standing there.
        foreach (var pad in _watched)
        {
            if (!IsPad(pad))
                continue;
            var pos = _transform.GetMapCoordinates(pad);
            if (pos.MapId != sourcePos.MapId)
                continue;
            var distance = (pos.Position - sourcePos.Position).Length();
            if (distance > range || !_chat.SharesVoiceGrid(source, pad))
                continue;
            hearers.Add(pad);
            if (distance <= SharedChatSystem.WhisperClearRange)
                clear = true;
        }

        if (hearers.Count == 0)
            return;

        var text = Understood(hearers, ev.Language) ? ev.Message : _language.ObfuscateSpeech(ev.Message, ev.Language);
        if (!clear)
            text = _chat.ObfuscateMessageReadability(text);

        var voice = VoiceName(source);
        var key = ev.IsWhisper ? "institute-overwatch-whisper" : "institute-overwatch-say";
        Queue(Loc.GetString(key, ("name", voice), ("message", text)), source, voice, hearers);
    }

    private void OnRadio(RadioDeliveredEvent ev)
    {
        var message = ev.Message;
        // The Director's private channel stays private (user, 2026-12-24).
        if (message.Channel.ID is InstituteChannel or DirectorChannelSystem.ChannelId || !AnyoneLooking())
            return;

        // Heard through a built-in radio, or a headset worn in the ears.
        EntityUid hearer;
        if (IsEar(ev.Receiver))
            hearer = ev.Receiver;
        else if (TryComp<HeadsetComponent>(ev.Receiver, out var headset) && headset.Enabled && headset.IsEquipped &&
                 Transform(ev.Receiver).ParentUid is { Valid: true } wearer && IsEar(wearer))
            hearer = wearer;
        else
            return;

        var hearers = new List<EntityUid> { hearer };
        var text = Understood(hearers, message.Language)
            ? message.OriginalChatMsg.Message
            : message.LanguageObfuscatedChatMsg.Message;
        var voice = VoiceName(message.MessageSource);
        Queue(Loc.GetString("institute-overwatch-radio",
            ("channel", message.Channel.LocalizedName),
            ("name", voice),
            ("message", text)), message.MessageSource, voice, hearers);
    }

    private bool Understood(List<EntityUid> hearers, LanguagePrototype language)
    {
        foreach (var hearer in hearers)
        {
            // Relay pads pass the raw audio to the Institute, which translates everything.
            if (IsPad(hearer) || _language.CanUnderstand(hearer, language.ID))
                return true;
        }
        return false;
    }

    /// <summary>The name the speaker's voice gives (masks and voice changers included).</summary>
    private string VoiceName(EntityUid source)
    {
        var ev = new TransformSpeakerNameEvent(source, Name(source));
        RaiseLocalEvent(source, ev);
        return ev.VoiceName;
    }

    private void Queue(string body, EntityUid speaker, string speakerName, List<EntityUid> hearers)
    {
        if (!_pending.TryGetValue(body, out var line))
        {
            line = new PendingLine(body, speaker, speakerName);
            _pending[body] = line;
            _pendingOrder.Add(body);
        }

        foreach (var hearer in hearers)
        {
            if (!line.Hearers.Contains(hearer))
                line.Hearers.Add(hearer);
        }
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var refresh = _timing.CurTime >= _nextTargetRefresh;
        if (refresh)
            _nextTargetRefresh = _timing.CurTime + TargetRefresh;

        if (_pendingOrder.Count == 0 && !refresh)
            return;

        var time = _ticker.RoundDuration();
        var stamp = $"{(int) time.TotalHours:00}:{time.Minutes:00}";
        var heard = _pendingOrder.Select(b => _pending[b]).ToList();
        _pending.Clear();
        _pendingOrder.Clear();

        // #Reclamation Project - every viewer who may read the log keeps everything the tracked people heard, window
        // open or not. Watching someone only filters what the window shows (user, 2026-12-19).
        var query = EntityQueryEnumerator<InstituteOverwatchComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Body == null)
                continue;

            // Someone they were watching is gone: back to everyone.
            if (comp.Watching is { } w && TerminatingOrDeleted(w))
            {
                comp.Watching = null;
                comp.WatchSession = null;
                RebuildWatched();
            }

            // Not a head and not approved: nothing is noted down for them.
            var added = false;
            if (!CanHear((uid, comp)))
            {
                if (refresh)
                    SendState((uid, comp));
                continue;
            }

            foreach (var line in heard)
            {
                var via = line.Hearers.Where(h => IsTrackedNotDirector(h) || comp.Watching == h).ToList();
                if (via.Count == 0)
                    continue;

                comp.Log.Add(new OverwatchLogLine(
                    Loc.GetString("institute-overwatch-line", ("time", stamp), ("via", string.Join(", ", via.Select(v => Name(v)))), ("text", line.Body)),
                    line.Speaker, line.SpeakerName, via));
                added = true;
            }

            if (comp.Log.Count > MaxLines)
                comp.Log.RemoveRange(0, comp.Log.Count - MaxLines);

            if (added || refresh)
                SendState((uid, comp));
        }
    }

    /// <summary>Normally tracked (so "everyone" lists it), as opposed to only being listened to because someone watches it.</summary>
    private bool IsTrackedNotDirector(EntityUid uid) => _map.HasOverwatchTracker(uid) && !IsDirector(uid);
}
