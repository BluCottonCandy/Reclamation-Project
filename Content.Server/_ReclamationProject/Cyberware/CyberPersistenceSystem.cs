// #Reclamation Project - augments: keep augments between rounds.
// Only players on the augment whitelist (admin command augment_whitelist) who picked the free
// "Keep augments" trait keep them. Saved at round end, per player and character name, in UserData.
// Kept: each augment, whether the Director shut it off, whether it's broken, and Body Expander doses.
// Not kept: a backdoor that was cut out (it's back next round).
using System.Linq;
using System.Text.Json;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Cyberware;

/// <summary>On a body whose augments get saved at round end.</summary>
[RegisterComponent]
public sealed partial class CyberPersistentOwnerComponent : Component
{
    [DataField]
    public Guid UserId;

    [DataField]
    public string Character = string.Empty;
}

public sealed class CyberPersistenceSystem : EntitySystem
{
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;

    public const string KeepTrait = "ReclamationKeepAugments";
    private static readonly ResPath WhitelistPath = new("/reclamation_augment_whitelist.json");
    private static readonly ResPath SavePath = new("/reclamation_augments.json");

    private Dictionary<Guid, string> _whitelist = new();
    private Dictionary<string, SavedBody> _saves = new();

    public IReadOnlyDictionary<Guid, string> Whitelist => _whitelist;

    public sealed class SavedAugment
    {
        public string Proto { get; set; } = string.Empty;
        public bool ShutDown { get; set; }
        public bool Broken { get; set; }
    }

    public sealed class SavedBody
    {
        public List<SavedAugment> Augments { get; set; } = new();
        public int ExpanderDoses { get; set; }
    }

    public override void Initialize()
    {
        base.Initialize();
        _whitelist = Load<Dictionary<Guid, string>>(WhitelistPath) ?? new();
        _saves = Load<Dictionary<string, SavedBody>>(SavePath) ?? new();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevel);
        SubscribeNetworkEvent<CyberSavedAugmentsRequestEvent>(OnSavedRequest);
        SubscribeNetworkEvent<CyberSavedAugmentsRemoveEvent>(OnSavedRemove);
    }

    // #Reclamation Project - character editor: the player sees and removes their own saved augments.
    private void OnSavedRequest(CyberSavedAugmentsRequestEvent ev, EntitySessionEventArgs args)
    {
        SendSaved(args.SenderSession, ev.Character);
    }

    private void OnSavedRemove(CyberSavedAugmentsRemoveEvent ev, EntitySessionEventArgs args)
    {
        RemoveSaved(args.SenderSession.UserId.UserId, ev.Character, ev.Index);
        SendSaved(args.SenderSession, ev.Character);
    }

    /// <summary>Remove one saved augment from a character. False if there was nothing there.</summary>
    public bool RemoveSaved(Guid user, string character, int index)
    {
        if (!_saves.TryGetValue(Key(user, character), out var saved) || index < 0 || index >= saved.Augments.Count)
            return false;

        saved.Augments.RemoveAt(index);
        Write(SavePath, _saves);
        return true;
    }

    public SavedBody? GetSaved(Guid user, string character)
    {
        return _saves.GetValueOrDefault(Key(user, character));
    }

    private void SendSaved(Robust.Shared.Player.ICommonSession session, string character)
    {
        var entries = new List<CyberSavedAugmentEntry>();
        var saved = GetSaved(session.UserId.UserId, character);
        if (saved != null)
        {
            foreach (var aug in saved.Augments)
            {
                var name = _proto.TryIndex<EntityPrototype>(aug.Proto, out var p) ? p.Name : aug.Proto;
                entries.Add(new CyberSavedAugmentEntry(name, aug.Broken, aug.ShutDown));
            }
        }

        RaiseNetworkEvent(new CyberSavedAugmentsEvent(character, IsWhitelisted(session.UserId), entries, saved?.ExpanderDoses ?? 0), session);
    }

    private T? Load<T>(ResPath path) where T : class
    {
        try
        {
            if (!_resources.UserData.Exists(path))
                return null;
            return JsonSerializer.Deserialize<T>(_resources.UserData.ReadAllText(path));
        }
        catch (Exception e)
        {
            Log.Error($"Failed to load {path}: {e}");
            return null;
        }
    }

    private void Write<T>(ResPath path, T data)
    {
        try
        {
            _resources.UserData.WriteAllText(path, JsonSerializer.Serialize(data));
        }
        catch (Exception e)
        {
            Log.Error($"Failed to save {path}: {e}");
        }
    }

    public bool IsWhitelisted(NetUserId user) => _whitelist.ContainsKey(user.UserId);

    public void SetWhitelisted(NetUserId user, string name, bool add)
    {
        if (add)
            _whitelist[user.UserId] = name;
        else
            _whitelist.Remove(user.UserId);
        Write(WhitelistPath, _whitelist);
    }

    private static string Key(Guid user, string character) => $"{user}|{character}";

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        if (!IsWhitelisted(args.Player.UserId) || !args.Profile.TraitPreferences.Contains(KeepTrait))
            return;

        var owner = EnsureComp<CyberPersistentOwnerComponent>(args.Mob);
        owner.UserId = args.Player.UserId.UserId;
        owner.Character = args.Profile.Name;

        if (!_saves.TryGetValue(Key(owner.UserId, owner.Character), out var saved))
            return;

        Restore(args.Mob, saved);
    }

    /// <summary>Put saved augments back into a fresh body.</summary>
    public void Restore(EntityUid body, SavedBody saved)
    {
        for (var i = 0; i < saved.ExpanderDoses; i++)
            _cyber.TryAddExpanderDose(body);

        foreach (var entry in saved.Augments)
        {
            if (!_proto.HasIndex<EntityPrototype>(entry.Proto))
                continue;

            var implant = Spawn(entry.Proto, Transform(body).Coordinates);
            if (!TryComp<SubdermalImplantComponent>(implant, out var implantComp)
                || !TryComp<CyberAugmentComponent>(implant, out var aug))
            {
                QueueDel(implant);
                continue;
            }

            EnsureComp<CyberCleanInstallComponent>(implant);
            aug.ShutDown = entry.ShutDown;
            aug.Broken = entry.Broken;
            _implants.ForceImplant(body, implant, implantComp);
        }

        _cyber.Recalculate(body);
    }

    public SavedBody Snapshot(EntityUid body)
    {
        var saved = new SavedBody
        {
            ExpanderDoses = TryComp<CyberBodyComponent>(body, out var cyber) ? cyber.ExpanderDoses : 0,
        };

        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (MetaData(uid).EntityPrototype?.ID is not { } proto)
                continue;

            saved.Augments.Add(new SavedAugment { Proto = proto, ShutDown = aug.ShutDown, Broken = aug.Broken });
        }

        return saved;
    }

    private void OnRunLevel(GameRunLevelChangedEvent args)
    {
        if (args.New != GameRunLevel.PostRound)
            return;

        SaveAll();
    }

    public void SaveAll()
    {
        var query = EntityQueryEnumerator<CyberPersistentOwnerComponent>();
        while (query.MoveNext(out var uid, out var owner))
        {
            if (owner.Character.Length == 0)
                continue;

            _saves[Key(owner.UserId, owner.Character)] = Snapshot(uid);
        }

        Write(SavePath, _saves);
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class AugmentWhitelistCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _ents = default!;
    [Dependency] private readonly IPlayerLocator _locator = default!;

    public string Command => "augment_whitelist";
    public string Description => "Augment whitelist: these players keep their augments between rounds (if they pick the Keep augments trait).";
    public string Help => "augment_whitelist add <username>\naugment_whitelist remove <username>\naugment_whitelist list";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _ents.System<CyberPersistenceSystem>();
        if (args.Length >= 1 && args[0] == "list")
        {
            shell.WriteLine(system.Whitelist.Count == 0
                ? "The augment whitelist is empty."
                : "Augment whitelist:\n" + string.Join("\n", system.Whitelist.Select(p => $"  {p.Value} ({p.Key})")));
            return;
        }

        if (args.Length < 2 || args[0] is not ("add" or "remove"))
        {
            shell.WriteError(Help);
            return;
        }

        var located = await _locator.LookupIdByNameOrIdAsync(args[1]);
        if (located == null)
        {
            shell.WriteError($"No player called {args[1]}.");
            return;
        }

        var add = args[0] == "add";
        system.SetWhitelisted(located.UserId, located.Username, add);
        shell.WriteLine($"{located.Username} {(add ? "added to" : "removed from")} the augment whitelist.");
    }
}
