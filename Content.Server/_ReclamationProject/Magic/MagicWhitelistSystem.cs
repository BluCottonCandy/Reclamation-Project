using System.Linq;
using System.Text.Json;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.Administration;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Mind;
using JetBrains.Annotations;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - magic whitelist. Players on it keep their solved words between rounds (saved at round
/// end and when added), and can pick their own grimoire in the loadout editor. That book spawns bound to them
/// with every saved word known. Spells are NOT kept: they write them again from the words (or speak them in Arcane).
/// </summary>
public sealed class MagicWhitelistSystem : SharedMagicWhitelistSystem
{
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly MagicSystem _magic = default!;
    [Dependency] private readonly MagicGrimoireSystem _grimoire = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;

    private static readonly ResPath SavePath = new("/reclamation_magic_whitelist.json");

    public sealed class Record
    {
        public string Name { get; set; } = "";
        public bool AllSchools { get; set; }
        public HashSet<string> Words { get; set; } = new();
    }

    private Dictionary<Guid, Record> _list = new();

    public IReadOnlyDictionary<Guid, Record> Whitelist => _list;

    /// <summary>The server checks the real player when the book spawns, so the shared requirement passes here.</summary>
    public override bool LocalWhitelisted => true;

    public override void Initialize()
    {
        base.Initialize();
        Load();
        SubscribeLocalEvent<RoundEndTextAppendEvent>(OnRoundEnd);
        _player.PlayerStatusChanged += OnPlayerStatus;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _player.PlayerStatusChanged -= OnPlayerStatus;
    }

    #region Save file

    private void Load()
    {
        try
        {
            if (!_resources.UserData.Exists(SavePath))
                return;
            _list = JsonSerializer.Deserialize<Dictionary<Guid, Record>>(_resources.UserData.ReadAllText(SavePath)) ?? new();
        }
        catch (Exception e)
        {
            Log.Error($"Failed to load the magic whitelist: {e}");
        }
    }

    private void Save()
    {
        try
        {
            _resources.UserData.WriteAllText(SavePath, JsonSerializer.Serialize(_list));
        }
        catch (Exception e)
        {
            Log.Error($"Failed to save the magic whitelist: {e}");
        }
    }

    #endregion

    public bool IsWhitelisted(NetUserId user) => _list.ContainsKey(user.UserId);

    public bool TryGetRecord(NetUserId user, out Record record) => _list.TryGetValue(user.UserId, out record!);

    public void SetWhitelisted(NetUserId user, string name, bool whitelisted)
    {
        if (whitelisted)
        {
            if (!_list.TryGetValue(user.UserId, out var record))
                _list[user.UserId] = record = new Record();
            record.Name = name;
            // Whatever they know right now counts too.
            if (_player.TryGetSessionById(user, out var session) && session.AttachedEntity is { } mob)
                Snapshot(record, mob);
        }
        else
        {
            _list.Remove(user.UserId);
        }

        Save();
        if (_player.TryGetSessionById(user, out var target))
            RaiseNetworkEvent(new MagicWhitelistStatusEvent(whitelisted), target.Channel);
    }

    private void OnPlayerStatus(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus is SessionStatus.Connected or SessionStatus.InGame)
            RaiseNetworkEvent(new MagicWhitelistStatusEvent(IsWhitelisted(args.Session.UserId)), args.Session.Channel);
    }

    /// <summary>At round end, every whitelisted player still in a body saves what they learned.</summary>
    private void OnRoundEnd(RoundEndTextAppendEvent args)
    {
        var changed = false;
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { } mob || !_list.TryGetValue(session.UserId.UserId, out var record))
                continue;
            record.Name = session.Name;
            changed |= Snapshot(record, mob);
        }

        if (changed)
            Save();
    }

    /// <summary>Adds this body's solved words (and an unsealed-schools flag) to the record. Never removes any.</summary>
    private bool Snapshot(Record record, EntityUid mob)
    {
        if (!TryComp<MagicCasterComponent>(mob, out var caster))
            return false;

        var before = record.Words.Count + (record.AllSchools ? 1 : 0);
        foreach (var word in caster.MagicSolvedWords)
            record.Words.Add(word.Id);
        record.AllSchools |= caster.MagicAllSchoolsUnlocked;
        return record.Words.Count + (record.AllSchools ? 1 : 0) != before;
    }

    /// <summary>
    /// Loadout grimoire spawned: bind it to its owner and teach them every word they saved (pages stay blank).
    /// Anyone not on the whitelist (an edited profile) gets nothing - the book is deleted.
    /// </summary>
    public void SetUpPersonalGrimoire(EntityUid character, EntityUid book)
    {
        NetUserId? user = null;
        if (TryComp<ActorComponent>(character, out var actor))
            user = actor.PlayerSession.UserId;
        else if (_mind.TryGetMind(character, out _, out var mind))
            user = mind.UserId;

        if (user == null || !TryGetRecord(user.Value, out var record) || !TryComp<MagicGrimoireComponent>(book, out var grimoire))
        {
            QueueDel(book);
            return;
        }

        grimoire.MagicOwner = character;
        Dirty(book, grimoire);

        if (!_magic.KnowsArcane(character))
            _magic.TeachArcane(character);
        if (record.AllSchools)
            _magic.SetAllSchoolsUnlocked(character, true);

        var caster = EnsureComp<MagicCasterComponent>(character);
        foreach (var word in record.Words)
        {
            if (_proto.HasIndex<MagicWordPrototype>(word))
                caster.MagicSolvedWords.Add(word);
        }
        Dirty(character, caster);
        _grimoire.UpdateUi((book, grimoire));

        _grimoire.GiveQuill(book, character);
    }
}

/// <summary>Loadout function for the magic whitelist grimoire. See <see cref="MagicWhitelistSystem.SetUpPersonalGrimoire"/>.</summary>
[UsedImplicitly]
public sealed partial class MagicPersonalGrimoire : LoadoutFunction
{
    public override void OnPlayerSpawn(EntityUid character,
        EntityUid loadoutEntity,
        IComponentFactory factory,
        IEntityManager entityManager,
        ISerializationManager serializationManager)
    {
        entityManager.System<MagicWhitelistSystem>().SetUpPersonalGrimoire(character, loadoutEntity);
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class MagicWhitelistCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _ents = default!;
    [Dependency] private readonly IPlayerLocator _locator = default!;

    public string Command => "magic_whitelist";
    public string Description => "Magic whitelist: these players keep their solved words between rounds (not spells) and can pick their own grimoire in the loadout editor.";
    public string Help => "magic_whitelist add <username>\nmagic_whitelist remove <username>\nmagic_whitelist list";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _ents.System<MagicWhitelistSystem>();
        if (args.Length >= 1 && args[0] == "list")
        {
            shell.WriteLine(system.Whitelist.Count == 0
                ? "The magic whitelist is empty."
                : "Magic whitelist:\n" + string.Join("\n", system.Whitelist.Select(p =>
                    $"  {p.Value.Name} ({p.Key}) - {p.Value.Words.Count} words")));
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
        shell.WriteLine($"{located.Username} {(add ? "added to" : "removed from")} the magic whitelist.");
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(new[] { "add", "remove", "list" }, "action")
            : CompletionResult.Empty;
    }
}
