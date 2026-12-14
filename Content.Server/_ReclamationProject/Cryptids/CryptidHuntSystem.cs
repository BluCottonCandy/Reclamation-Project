using Content.Server._Misfits.TribalHunt;
using Content.Server.Actions;
using Content.Server.Popups;
using System.Linq;
using Content.Shared._ReclamationProject.Cryptids;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Content.Shared.Store;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class CryptidHunterComponent : Component
{
    public EntityUid? Action;
}

[RegisterComponent]
public sealed partial class HunterJournalComponent : Component { }

[RegisterComponent]
public sealed partial class CryptidTrailSignComponent : Component { }

public sealed class CryptidHuntSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly LegendaryCreatureSpawnerSystem _spawner = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly IGameTiming _clock = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public static IReadOnlyList<string> Pool { get; } =
        Array.AsReadOnly(HuntJournal.Cases.Select(c => c.Suffix).ToArray());
    private readonly List<EntityUid> _clues = new(3);
    private readonly List<string> _notes = new(3);
    private MapId _trailMap;
    private int _quarry = -1;
    private int _hunt;
    private bool _correct;
    public IReadOnlyList<EntityUid> Clues => _clues;
    private readonly List<EntityUid> _party = new();
    private readonly List<EntityUid> _companions = new(2);
    private TimeSpan _joinUntil;
    internal TimeSpan? BossDeadline { get; private set; }
    public EntityUid? Target { get; private set; }
    internal IEnumerable<EntityUid> LivingTargets()
    {
        if (Target is not { } leader || TerminatingOrDeleted(leader) || _mobs.IsDead(leader))
            yield break;

        yield return leader;
        foreach (var companion in _companions)
        {
            if (!TerminatingOrDeleted(companion) && !_mobs.IsDead(companion))
                yield return companion;
        }
    }

    public IReadOnlyList<EntityUid> Party => _party;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CryptidTrailSignComponent, InteractUsingEvent>(OnDocument);
        SubscribeLocalEvent<HunterJournalComponent, HuntJournalRequest>(OnJournal);
        SubscribeLocalEvent<CryptidHunterComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CryptidHunterComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CryptidHunterComponent, CallCryptidHuntEvent>(OnCall);
    }

    private void OnStartup(EntityUid uid, CryptidHunterComponent comp, ComponentStartup args)
    {
        _actions.AddAction(uid, ref comp.Action, "ActionCryptidHunt");
    }

    private void OnShutdown(EntityUid uid, CryptidHunterComponent comp, ComponentShutdown args)
    {
        _actions.RemoveAction(uid, comp.Action);
        _party.Remove(uid);
    }

    private void OnCall(Entity<CryptidHunterComponent> hunter, ref CallCryptidHuntEvent args)
    {
        var uid = hunter.Owner;
        if (args.Handled || args.Performer != uid || _mobs.IsDead(uid))
            return;

        args.Handled = true;
        if (_quarry >= 0 || _party.Count > 0 && _clock.CurTime >= _joinUntil)
        {
            Tell(uid, Target != null ? "cryptid-hunt-active" : _notes.Count == 3 ? "cryptid-ready" : "cryptid-search");
            return;
        }

        if (_party.Count == 0)
        {
            _hunt++;
            _party.Add(uid);
            _joinUntil = _clock.CurTime + TimeSpan.FromMinutes(2);
            var hunters = EntityQueryEnumerator<CryptidHunterComponent>();
            while (hunters.MoveNext(out var other, out _))
                Tell(other, other == uid ? "cryptid-hunt-called" : "cryptid-hunt-invited");
            return;
        }

        if (!_party.Contains(uid))
            _party.Add(uid);
        Tell(uid, "cryptid-hunt-joined");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (Target is { } target)
        {
            if (TerminatingOrDeleted(target) || _mobs.IsDead(target))
                Finish("cryptid-hunt-ended");
            else if (BossDeadline is { } end && _clock.CurTime >= end)
            {
                QueueDel(target);
                Finish("cryptid-hunt-expired");
            }
            return;
        }

        if (_quarry >= 0)
        {
            if (_party.TrueForAll(uid => TerminatingOrDeleted(uid) || _mobs.IsDead(uid)) ||
                _clues.Any(id => TerminatingOrDeleted(id)))
                Finish("cryptid-trail-lost");
            return;
        }

        if (_party.Count == 0 || _clock.CurTime < _joinUntil)
            return;

        _party.RemoveAll(uid => TerminatingOrDeleted(uid) || _mobs.IsDead(uid));
        if (_party.Count == 0)
            return;

        BeginTrail(_spawner.FindTrailSites(_transform.GetMapCoordinates(_party[0])), _random.Next(Pool.Count));
    }

    internal void BeginTrail(IReadOnlyList<EntityCoordinates> sites, int quarry)
    {
        if (sites.Count != 3)
        {
            Finish("cryptid-hunt-failed");
            return;
        }

        _trailMap = _transform.GetMapCoordinates(_party[0]).MapId;
        _quarry = quarry;
        foreach (var site in sites)
            _clues.Add(Spawn("CryptidHuntClue", site));

        foreach (var member in _party)
            Tell(member, "cryptid-search");
    }

    private void OnDocument(EntityUid uid, CryptidTrailSignComponent component, InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<HunterJournalComponent>(args.Used))
            return;

        args.Handled = true;
        Document(args.User, uid);
    }

    internal bool Document(EntityUid user, EntityUid clue)
    {
        if (!_party.Contains(user) || _mobs.IsDead(user) || TerminatingOrDeleted(clue) ||
            !_clues.Remove(clue))
            return false;

        QueueDel(clue);
        var entry = HuntJournal.Cases[_quarry].Entry;
        var note = Loc.GetString($"cryptid-trace-{entry}-{_notes.Count + 1}");
        _notes.Add(note);
        foreach (var member in _party)
        {
            var message = Loc.GetString("cryptid-recorded", ("number", _notes.Count), ("note", note));
            _popup.PopupEntity(message, member, member);
            if (_notes.Count == 3)
                Tell(member, "cryptid-ready");
        }
        return true;
    }

    private void OnJournal(EntityUid book, HunterJournalComponent component, HuntJournalRequest args)
    {
        if (args.Guess >= 0)
            Guess(args.Actor, args.Hunt, args.Guess);
        _ui.ServerSendUiMessage(book, BestiaryUiKey.Read, ReadJournal(args.Actor));
    }

    internal HuntJournalPage ReadJournal(EntityUid user)
    {
        if (!_party.Contains(user))
            return new HuntJournalPage { Status = Loc.GetString("cryptid-no-hunt") };

        var status = _quarry < 0 ? "cryptid-mustering" :
            Target != null ? (_correct ? "cryptid-right" : "cryptid-wrong") :
            _notes.Count == 3 ? "cryptid-ready" : "cryptid-search";
        return new HuntJournalPage
        {
            Hunt = _hunt,
            Notes = _notes.ToArray(),
            Status = Loc.GetString(status, ("seconds", SecondsLeft())),
            CanGuess = _notes.Count == 3 && Target == null && !_mobs.IsDead(user),
        };
    }

    internal bool Guess(EntityUid user, int hunt, int guess)
    {
        if (hunt != _hunt || guess < 0 || guess >= Pool.Count || !_party.Contains(user) ||
            _mobs.IsDead(user) || _notes.Count != 3 || Target != null)
            return false;

        var origin = _transform.GetMapCoordinates(user);
        if (origin.MapId != _trailMap || _spawner.TrySpawnCryptid(Pool[_quarry], origin) is not { } group)
        {
            Tell(user, "cryptid-retry");
            return false;
        }

        Target = group.Leader;
        _correct = guess == _quarry;
        if (_correct)
        {
            foreach (var state in new[] { MobState.Critical, MobState.Dead })
            {
                var hp = _thresholds.GetThresholdForState(group.Leader, state);
                if (hp > 0)
                    _thresholds.SetMobStateThreshold(group.Leader, hp * 0.75f, state);
            }
        }
        _companions.Add(group.First);
        _companions.Add(group.Second);
        BossDeadline = _clock.CurTime + TimeSpan.FromMinutes(8);
        foreach (var member in _party)
            Tell(member, _correct ? "cryptid-right" : "cryptid-wrong");
        return true;
    }

    private void Finish(string message)
    {
        foreach (var clue in _clues)
            if (!TerminatingOrDeleted(clue))
                QueueDel(clue);
        _clues.Clear();
        _notes.Clear();
        _quarry = -1;
        _correct = false;
        // Leave bodies for butchering, but never strand live escorts after the hunt.
        foreach (var companion in _companions)
        {
            if (!TerminatingOrDeleted(companion) && !_mobs.IsDead(companion))
                QueueDel(companion);
        }
        _companions.Clear();
        Target = null;
        BossDeadline = null;
        foreach (var member in _party)
            Tell(member, message);
        _party.Clear();
    }

    private int SecondsLeft()
    {
        var end = _quarry < 0 ? _joinUntil : BossDeadline;
        return end is { } deadline
            ? Math.Max(0, (int) Math.Ceiling((deadline - _clock.CurTime).TotalSeconds))
            : 0;
    }

    private void Tell(EntityUid hunter, string message)
    {
        var seconds = SecondsLeft();
        _popup.PopupEntity(Loc.GetString(message, ("seconds", seconds), ("count", _party.Count)), hunter, hunter);
    }
}
