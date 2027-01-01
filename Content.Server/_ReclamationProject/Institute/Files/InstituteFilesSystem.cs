using System.IO;
using System.Linq;
using System.Text.Json;
using Content.Server._Misfits.Holotape;
using Content.Server._ReclamationProject.Institute.Uplink;
using Content.Server.GameTicking;
using Content.Shared._Misfits.Holotape;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Files;
using Content.Shared._ReclamationProject.Institute.Tech;
using Content.Shared._ReclamationProject.Institute.Uplink;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind;
using Content.Shared.PDA;
using Robust.Server.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Institute.Files;

/// <summary>
/// #Reclamation Project - who may do what in the Institute's files, and the log of every change (user, 2026-12-23).
/// The files are one of the saved terminal databases (TerminalDatabaseSystem). The log is its own file that is only ever
/// added to, one line of JSON per change with the full text that was written, so nothing in game can edit or clear it.
/// </summary>
public sealed class InstituteFilesSystem : EntitySystem
{
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly TerminalDatabaseDataStore _store = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly InstituteTechSystem _tech = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public const string Database = "institute-files";
    private static readonly ResPath LogPath = new("/institute_files_log.jsonl");

    /// <summary>How many of the newest changes are kept ready to read in game. Older ones stay in the file.</summary>
    private const int Remembered = 1000;
    private const int Shown = 300;

    private readonly List<LogLine> _log = new();
    private long _nextId = 1;

    public sealed class LogLine
    {
        public long Id { get; set; }
        public DateTime Time { get; set; }
        public int Round { get; set; }
        public string Who { get; set; } = string.Empty;
        public Guid? User { get; set; }
        public InstituteFileAction Action { get; set; }
        public string Path { get; set; } = string.Empty;
        public string? Text { get; set; }
    }

    public override void Initialize()
    {
        base.Initialize();
        LoadLog();
        SubscribeLocalEvent<InstituteFilesComponent, PdaShowInstituteFilesMessage>(OnTabletButton);
        SubscribeLocalEvent<InstituteFilesComponent, DroppedEvent>(OnDropped);
        SubscribeLocalEvent<InstituteFilesComponent, InstituteFilesLogRequestMessage>(OnLogRequest);
        SubscribeLocalEvent<InstituteFilesComponent, InstituteFilesLogTextRequestMessage>(OnLogTextRequest);
    }

    // ----- who may do what

    /// <summary>Everyone in the Institute reads and writes. The Director and Division Heads also delete and read the log.</summary>
    public bool CanUse(EntityUid user) => _tech.KnowsTech(user);

    public bool CanManage(EntityUid user)
    {
        if (!CanUse(user))
            return false;
        if (DirectorRace.Is(user, EntityManager))
            return true;
        return _minds.TryGetMind(user, out var mind, out _) &&
               TryComp<InstituteMemberComponent>(mind, out var member) &&
               (member.Job == InstituteUplinkSystem.Director || member.Job == InstituteUplinkSystem.DivisionHead);
    }

    /// <summary>May this person use the files on this computer or tablet right now. A tablet has to be unlocked by them.</summary>
    public bool CanOpen(EntityUid device, EntityUid user)
    {
        return HasComp<InstituteFilesComponent>(device) && CanUse(user) &&
               (!TryComp<InstituteTabletLockComponent>(device, out var tablet) || !tablet.Owned || tablet.UnlockedFor == user);
    }

    // ----- tablet

    private void OnTabletButton(Entity<InstituteFilesComponent> ent, ref PdaShowInstituteFilesMessage args)
    {
        if (!PdaUiKey.Key.Equals(args.UiKey) || !CanOpen(ent, args.Actor))
            return;
        _ui.OpenUi(ent.Owner, HolotapeUiKey.Key, args.Actor);
        EntityManager.System<HolotapeSystem>().RefreshTerminalState(ent, args.Actor);
    }

    private void OnDropped(Entity<InstituteFilesComponent> ent, ref DroppedEvent args)
    {
        _ui.CloseUi(ent.Owner, HolotapeUiKey.Key);
    }

    // ----- the log

    public IReadOnlyList<LogLine> Entries => _log;

    /// <summary>Writes down a change. Changes to any other faction's files are ignored.</summary>
    public void Record(string database, EntityUid actor, InstituteFileAction action, string path, string? text = null)
    {
        if (database != Database)
            return;

        var line = new LogLine
        {
            Id = _nextId++,
            Time = DateTime.UtcNow,
            Round = _ticker.RoundId,
            Who = Name(actor),
            User = CompOrNull<ActorComponent>(actor)?.PlayerSession.UserId.UserId,
            Action = action,
            Path = path,
            Text = text,
        };
        Remember(line);
        try
        {
            _resources.UserData.AppendAllText(LogPath, JsonSerializer.Serialize(line) + "\n");
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't save a line of the Institute files log: {e}");
        }
    }

    private void Remember(LogLine line)
    {
        _log.Add(line);
        if (_log.Count > Remembered)
            _log.RemoveRange(0, _log.Count - Remembered);
    }

    /// <summary>Reads the newest lines back from the saved file.</summary>
    public void LoadLog()
    {
        _log.Clear();
        _nextId = 1;
        if (!_resources.UserData.Exists(LogPath))
            return;
        try
        {
            using var reader = _resources.UserData.OpenText(LogPath);
            while (reader.ReadLine() is { } raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                try
                {
                    if (JsonSerializer.Deserialize<LogLine>(raw) is not { } line)
                        continue;
                    Remember(line);
                    _nextId = Math.Max(_nextId, line.Id + 1);
                }
                catch (JsonException)
                {
                    // One damaged line (say, the server died while writing it) shouldn't lose the rest.
                    Log.Warning("Skipped a damaged line in the Institute files log.");
                }
            }
        }
        catch (IOException e)
        {
            Log.Error($"Couldn't read the Institute files log: {e}");
        }
    }

    private void OnLogRequest(Entity<InstituteFilesComponent> ent, ref InstituteFilesLogRequestMessage args)
    {
        if (!CanOpen(ent, args.Actor) || !CanManage(args.Actor))
            return;
        var lines = _log.AsEnumerable().Reverse().Take(Shown)
            .Select(l => new InstituteFileLogEntry(l.Id, l.Time, l.Round, l.Who, l.Action, l.Path, !string.IsNullOrEmpty(l.Text)))
            .ToList();
        // Sent to this one person, not put in the window's shared state.
        _ui.ServerSendUiMessage(ent.Owner, HolotapeUiKey.Key, new InstituteFilesLogMessage(lines), args.Actor);
    }

    private void OnLogTextRequest(Entity<InstituteFilesComponent> ent, ref InstituteFilesLogTextRequestMessage args)
    {
        if (!CanOpen(ent, args.Actor) || !CanManage(args.Actor))
            return;
        var id = args.Id;
        if (_log.Find(l => l.Id == id) is { Text: { } text })
            _ui.ServerSendUiMessage(ent.Owner, HolotapeUiKey.Key, new InstituteFilesLogTextMessage(id, text), args.Actor);
    }

    /// <summary>"Folder / Subfolder / Document" for something in the Institute's files.</summary>
    public string PathOf(string database, Guid? folder = null, Guid? parent = null, Guid? subfolder = null, Guid? document = null)
    {
        if (database != Database)
            return string.Empty;
        foreach (var f in _store.GetFolders(database))
        {
            if (document is { } doc)
            {
                if (f.Documents.Find(d => d.DocumentId == doc) is { } inFolder)
                    return $"{f.Name} / {inFolder.Title}";
                foreach (var s in f.Subfolders)
                {
                    if (s.Documents.Find(d => d.DocumentId == doc) is { } inSub)
                        return $"{f.Name} / {s.Name} / {inSub.Title}";
                }
                continue;
            }
            if (f.FolderId != (folder ?? parent))
                continue;
            return subfolder is { } sub && f.Subfolders.Find(s => s.SubfolderId == sub) is { } found ? $"{f.Name} / {found.Name}" : f.Name;
        }
        return "?";
    }
}
