using Content.Server._Misfits.TribalHunt;
using Content.Server.Actions;
using Content.Server.Popups;
using Content.Shared.Mobs.Systems;
using Content.Shared.Store;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class CryptidHunterComponent : Component
{
    public EntityUid? Action;
}

public sealed class CryptidHuntSystem : EntitySystem
{
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly LegendaryCreatureSpawnerSystem _spawner = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly IGameTiming _clock = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public static IReadOnlyList<string> Pool { get; } = Array.AsReadOnly(new[]
    {
        "Swan", "Salem", "Queen", "Razorclaw", "Mythic", "Maypole", "Wendigo", "Zetan",
        "Gatorclaw", "BloodwormQueen", "NukalurkQueen", "GrandchesterEcho",
    });
    private readonly List<EntityUid> _party = new();
    private readonly List<EntityUid> _companions = new(2);
    private TimeSpan _deadline;
    public EntityUid? Target { get; private set; }
    public IReadOnlyList<EntityUid> Party => _party;

    public override void Initialize()
    {
        base.Initialize();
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
        if (Target != null || _party.Count > 0 && _clock.CurTime >= _deadline)
        {
            Tell(uid, "cryptid-hunt-active");
            return;
        }

        if (_party.Count == 0)
        {
            _party.Add(uid);
            _deadline = _clock.CurTime + TimeSpan.FromMinutes(2);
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
            else if (_clock.CurTime >= _deadline)
            {
                QueueDel(target);
                Finish("cryptid-hunt-expired");
            }
            return;
        }

        if (_party.Count == 0 || _clock.CurTime < _deadline)
            return;

        _party.RemoveAll(uid => TerminatingOrDeleted(uid) || _mobs.IsDead(uid));
        if (_party.Count == 0)
            return;

        var origin = _transform.GetMapCoordinates(_party[0]);
        if (_spawner.TrySpawnCryptid(Pool[_random.Next(Pool.Count)], origin) is not { } group)
        {
            Finish("cryptid-hunt-failed");
            return;
        }

        Target = group.Leader;
        _companions.Add(group.First);
        _companions.Add(group.Second);
        _deadline = _clock.CurTime + TimeSpan.FromMinutes(8);
        foreach (var member in _party)
            Tell(member, "cryptid-hunt-active");
    }

    private void Finish(string message)
    {
        // Leave bodies for butchering, but never strand live escorts after the hunt.
        foreach (var companion in _companions)
        {
            if (!TerminatingOrDeleted(companion) && !_mobs.IsDead(companion))
                QueueDel(companion);
        }
        _companions.Clear();
        Target = null;
        foreach (var member in _party)
            Tell(member, message);
        _party.Clear();
    }

    private void Tell(EntityUid hunter, string message)
    {
        var seconds = Math.Max(0, (int) Math.Ceiling((_deadline - _clock.CurTime).TotalSeconds));
        _popup.PopupEntity(Loc.GetString(message, ("seconds", seconds), ("count", _party.Count)), hunter, hunter);
    }
}
