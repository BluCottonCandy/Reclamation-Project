using System.Globalization;
using System.Text.Json;
using Content.Server.GameTicking;
using Content.Server.Maps;
using Content.Shared.GameTicking;
using Robust.Shared.ContentPack;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Triggermen;

/// <summary>
/// #Reclamation Project - every casino machine keeps its money between rounds. One that is out of money stays out of
/// money until someone puts more in. Saved in the server's data folder, one number per machine.
/// </summary>
public sealed class CasinoBankSystem : EntitySystem
{
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly IGameMapManager _maps = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    private static readonly ResPath SavePath = new("/triggermen_casino.json");
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(2);

    private Dictionary<string, int> _saved = new();
    private TimeSpan _nextSave;
    private bool _changed;

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundStartedEvent>(_ => RestoreAll());
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => SaveAll());
        SubscribeLocalEvent<GamblingMachineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<GamblingMachineComponent, ComponentShutdown>(OnShutdown);
        Load();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        SaveAll();
    }

    /// <summary>Looks at the money itself instead of at every bet, so changes made by admins are saved too.</summary>
    public override void Update(float frameTime)
    {
        if (_timing.RealTime < _nextSave)
            return;

        _nextSave = _timing.RealTime + SaveInterval;
        SaveAll();
    }

    /// <summary>Machines that were on the map from the start. The map is only certain once the round has started.</summary>
    internal void RestoreAll()
    {
        var query = EntityQueryEnumerator<GamblingMachineComponent>();
        while (query.MoveNext(out var uid, out var machine))
        {
            Restore((uid, machine));
        }
    }

    /// <summary>Machines placed during the round.</summary>
    private void OnMapInit(Entity<GamblingMachineComponent> ent, ref MapInitEvent args)
    {
        if (_ticker.RunLevel == GameRunLevel.InRound)
            Restore(ent);
    }

    private void Restore(Entity<GamblingMachineComponent> ent)
    {
        if (ent.Comp.SaveKey != null || _maps.GetSelectedMap() is not { } map)
            return;

        // A machine is known by what it is and where it stands.
        var spot = Transform(ent).LocalPosition;
        var name = string.Create(CultureInfo.InvariantCulture, $"{map.ID}/{Prototype(ent)?.ID}/{spot.X:0.0},{spot.Y:0.0}");
        var key = name;
        for (var i = 2; InUse(key); i++)
        {
            key = $"{name}#{i}";
        }

        ent.Comp.SaveKey = key;
        if (_saved.TryGetValue(key, out var bank))
            ent.Comp.Bank = bank;
    }

    private bool InUse(string key)
    {
        var query = EntityQueryEnumerator<GamblingMachineComponent>();
        while (query.MoveNext(out _, out var machine))
        {
            if (machine.SaveKey == key)
                return true;
        }

        return false;
    }

    private void OnShutdown(Entity<GamblingMachineComponent> ent, ref ComponentShutdown args) => Remember(ent.Comp);

    private void Remember(GamblingMachineComponent machine)
    {
        if (machine.SaveKey is not { } key || _saved.TryGetValue(key, out var bank) && bank == machine.Bank)
            return;

        _saved[key] = machine.Bank;
        _changed = true;
    }

    private void SaveAll()
    {
        var query = EntityQueryEnumerator<GamblingMachineComponent>();
        while (query.MoveNext(out _, out var machine))
        {
            Remember(machine);
        }

        if (!_changed)
            return;

        try
        {
            _resources.UserData.WriteAllText(SavePath, JsonSerializer.Serialize(_saved));
            _changed = false;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't save the casino's money: {e}");
        }
    }

    internal void Load()
    {
        try
        {
            if (_resources.UserData.Exists(SavePath))
                _saved = JsonSerializer.Deserialize<Dictionary<string, int>>(_resources.UserData.ReadAllText(SavePath)) ?? new();
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load the casino's money: {e}");
        }
    }
}
