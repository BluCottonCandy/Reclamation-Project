// #Reclamation Project - augments: keep augments between rounds.
// Players on the augment whitelist (admin command augment_whitelist) OR whose character has selected the
// "Keep augments between rounds" perk keep their augments.
// Saved at round end, per player and character name, in UserData.
// Kept: the energy parts in an arm laser and its power dial, each augment, whether the Director shut it off, whether it's broken, Body Expander doses, and any
// replaced limb (prosthetic / cyber / other limbs fitted by surgery). A missing limb is not kept: it comes
// back as the race's normal limb. Not kept: a backdoor that was cut out (it's back next round).
// Saved at round end, when the body is deleted, when it goes into a bunker (cryo), and right after a
// Body Expander dose.
using System.Linq;
using System.Text.Json;
using Content.Server._ReclamationProject.EnergyWeapons;
using Content.Server.Administration;
using Content.Server.Chat.Managers;
using Content.Server.Preferences.Managers;
using Content.Shared.Preferences;
using Robust.Server.Player;
using Robust.Shared.Timing;
using Content.Server.GameTicking;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Robust.Shared.Console;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Enums;
using Robust.Shared.Player;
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

public sealed class CyberPersistenceSystem : SharedAugmentWhitelistSystem
{
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly CyberwareSystem _cyber = default!;
    [Dependency] private readonly CyberFeaturesSystem _features = default!;
    [Dependency] private readonly CyberLaserSystem _laser = default!;
    [Dependency] private readonly EnergyWeaponSystem _energy = default!;
    [Dependency] private readonly SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly IServerPreferencesManager _prefs = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    /// <summary>#Reclamation Project - saves everyone every few minutes too, so a crash or server stop loses little.</summary>
    private static readonly TimeSpan AutosaveEvery = TimeSpan.FromMinutes(5);
    private TimeSpan _nextAutosave;

    private static readonly ResPath WhitelistPath = new("/reclamation_augment_whitelist.json");
    private static readonly ResPath SavePath = new("/reclamation_augments.json");

    private Dictionary<Guid, string> _whitelist = new();
    private Dictionary<string, SavedBody> _saves = new();

    /// <summary>True while saved things are being put back, so that doesn't save a half-done body.</summary>
    private bool _restoring;

    public IReadOnlyDictionary<Guid, string> Whitelist => _whitelist;

    public sealed class SavedAugment
    {
        public string Proto { get; set; } = string.Empty;
        public bool ShutDown { get; set; }
        public bool Broken { get; set; }

        /// <summary>Arm laser: the energy parts in it and its power dial.</summary>
        public List<EnergyWeaponSystem.SavedPart>? Parts { get; set; }
        public CyberLaserPower Power { get; set; } = CyberLaserPower.Normal;
    }

    /// <summary>A limb that isn't the race's normal one, and the slot it's attached to.</summary>
    public sealed class SavedLimb
    {
        public string Slot { get; set; } = string.Empty;
        /// <summary>The slot of the part it hangs off ("" = the torso / root part).</summary>
        public string ParentSlot { get; set; } = string.Empty;
        public string Proto { get; set; } = string.Empty;
    }

    public sealed class SavedBody
    {
        public List<SavedAugment> Augments { get; set; } = new();
        public int ExpanderDoses { get; set; }
        public List<SavedLimb> Limbs { get; set; } = new();
    }

    public override void Initialize()
    {
        base.Initialize();
        _whitelist = Load<Dictionary<Guid, string>>(WhitelistPath) ?? new();
        _saves = Load<Dictionary<string, SavedBody>>(SavePath) ?? new();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevel);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRestartCleanup);
        SubscribeLocalEvent<CyberPersistentOwnerComponent, EntityTerminatingEvent>(OnOwnerDeleted);
        SubscribeLocalEvent<CyberPersistentOwnerComponent, CyberExpanderDoseAddedEvent>(OnExpanderDose);
        _players.PlayerStatusChanged += OnPlayerStatusChanged;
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

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
        base.Shutdown();
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.InGame)
            RaiseNetworkEvent(new AugmentWhitelistStatusEvent(IsWhitelisted(args.Session.UserId)), args.Session);
    }

    public override bool IsWhitelisted(NetUserId user) => _whitelist.ContainsKey(user.UserId);

    public void SetWhitelisted(NetUserId user, string name, bool add)
    {
        if (add)
            _whitelist[user.UserId] = name;
        else
            _whitelist.Remove(user.UserId);
        Write(WhitelistPath, _whitelist);

        if (!_players.TryGetSessionById(user, out var session))
            return;

        if (session.Status == SessionStatus.InGame)
            RaiseNetworkEvent(new AugmentWhitelistStatusEvent(add), session);
        if (!add && _prefs.HavePreferencesLoaded(session))
            _prefs.SanitizeData(session);

        if (add && session.AttachedEntity is { } mob)
            TryAdopt(session, mob);
    }

    /// <summary>
    /// #Reclamation Project - starts saving a body that spawned before its player was whitelisted.
    /// Matches the body's name to one of the player's characters. (No trait needed: the whitelist is enough.)
    /// </summary>
    public bool TryAdopt(Robust.Shared.Player.ICommonSession session, EntityUid mob)
    {
        if (HasComp<CyberPersistentOwnerComponent>(mob) || !HasComp<BodyComponent>(mob) || !IsWhitelisted(session.UserId))
            return false;

        if (!_prefs.TryGetCachedPreferences(session.UserId, out var prefs))
            return false;

        var name = MetaData(mob).EntityName;
        foreach (var profile in prefs.Characters.Values)
        {
            if (profile is not HumanoidCharacterProfile humanoid || humanoid.Name != name)
                continue;

            var owner = EnsureComp<CyberPersistentOwnerComponent>(mob);
            owner.UserId = session.UserId.UserId;
            owner.Character = name;
            _chat.DispatchServerMessage(session, Loc.GetString("cyber-persist-on"));
            return true;
        }

        return false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextAutosave)
            return;

        _nextAutosave = _timing.CurTime + AutosaveEvery;
        SaveAll();
    }

    /// <summary>#Reclamation Project - a round restarted without an end screen (e.g. restartroundnow) still saves.</summary>
    private void OnRestartCleanup(RoundRestartCleanupEvent args)
    {
        SaveAll();
    }

    private static string Key(Guid user, string character) => $"{user}|{character}";

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        // #Reclamation Project - whitelisted OR the perk: either one keeps augments.
        if (!IsWhitelisted(args.Player.UserId) && !args.Profile.TraitPreferences.Contains(KeepTrait))
            return;

        _chat.DispatchServerMessage(args.Player, Loc.GetString("cyber-persist-on"));

        var owner = EnsureComp<CyberPersistentOwnerComponent>(args.Mob);
        owner.UserId = args.Player.UserId.UserId;
        owner.Character = args.Profile.Name;

        if (!_saves.TryGetValue(Key(owner.UserId, owner.Character), out var saved))
            return;

        Restore(args.Mob, saved);
    }

    /// <summary>Put saved augments (and replaced limbs) back into a fresh body.</summary>
    public void Restore(EntityUid body, SavedBody saved)
    {
        _restoring = true;
        try
        {
            RestoreInner(body, saved);
        }
        finally
        {
            _restoring = false;
        }
    }

    private void RestoreInner(EntityUid body, SavedBody saved)
    {
        RestoreLimbs(body, saved);

        for (var i = 0; i < saved.ExpanderDoses; i++)
            _cyber.TryAddExpanderDose(body);

        foreach (var entry in saved.Augments)
        {
            if (!_proto.TryIndex<EntityPrototype>(entry.Proto, out var kind) || !Keeps(body, kind))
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

            if (entry.Parts == null || !TryComp<CyberPopOutComponent>(implant, out var popOut))
                continue;

            var arm = _features.GetOrMake((implant, popOut));
            _energy.LoadParts(arm, entry.Parts);
            if (TryComp<CyberLaserComponent>(arm, out var laser))
                _laser.SetPower((arm, laser), entry.Power);
        }

        _cyber.Recalculate(body);
    }

    /// <summary>The Director's muscles are only for this round, except in a real Director (they hold all of the Director's powers).</summary>
    private bool Keeps(EntityUid body, EntityPrototype augment) =>
        !augment.Components.ContainsKey("CyberDirectorPowers") ||
        Content.Shared._ReclamationProject.Institute.Director.DirectorRace.Is(body, EntityManager);

    public SavedBody Snapshot(EntityUid body)
    {
        var saved = new SavedBody
        {
            ExpanderDoses = TryComp<CyberBodyComponent>(body, out var cyber) ? cyber.ExpanderDoses : 0,
        };

        foreach (var (uid, aug) in _cyber.GetAugments(body))
        {
            if (MetaData(uid).EntityPrototype is not { } kind || !Keeps(body, kind))
                continue;
            var proto = kind.ID;

            var entry = new SavedAugment { Proto = proto, ShutDown = aug.ShutDown, Broken = aug.Broken };
            foreach (var item in CompOrNull<CyberPopOutComponent>(uid)?.Made.Values ?? Enumerable.Empty<EntityUid>())
            {
                if (!TryComp<CyberLaserComponent>(item, out var laser))
                    continue;

                entry.Parts = _energy.SaveParts(item);
                entry.Power = laser.Power;
            }

            saved.Augments.Add(entry);
        }

        SnapshotLimbs(body, saved);
        return saved;
    }

    #region Limbs

    /// <summary>Notes every limb that isn't the race's normal one. Missing limbs aren't noted, so they come back normal.</summary>
    private void SnapshotLimbs(EntityUid body, SavedBody saved)
    {
        if (!TryComp<BodyComponent>(body, out var bodyComp)
            || bodyComp.Prototype is not { } bodyProtoId
            || !_proto.TryIndex(bodyProtoId, out var bodyProto))
            return;

        // Parents come before their children here (arm before hand), which Restore relies on.
        foreach (var (part, _) in _body.GetBodyChildren(body, bodyComp))
        {
            if (_body.GetParentPartAndSlotOrNull(part) is not { } link
                || MetaData(part).EntityPrototype?.ID is not { } proto)
                continue; // the torso (root) is never swapped

            var normal = bodyProto.Slots.TryGetValue(link.Slot, out var slot) ? slot.Part?.Id : null;
            if (proto == normal)
                continue;

            saved.Limbs.Add(new SavedLimb { Slot = link.Slot, ParentSlot = SlotOf(link.Parent), Proto = proto });
        }
    }

    private string SlotOf(EntityUid part) => _body.GetParentPartAndSlotOrNull(part)?.Slot ?? string.Empty;

    /// <summary>The part in <paramref name="slot"/> ("" = the root part).</summary>
    private EntityUid? FindPart(EntityUid body, string slot)
    {
        if (slot.Length == 0)
            return _body.GetRootPartOrNull(body)?.Entity;

        foreach (var (part, _) in _body.GetBodyChildren(body))
        {
            if (_body.GetParentPartAndSlotOrNull(part)?.Slot == slot)
                return part;
        }

        return null;
    }

    private EntityUid? FindChild(EntityUid body, EntityUid parent, string slot)
    {
        foreach (var (part, _) in _body.GetBodyChildren(body))
        {
            if (_body.GetParentPartAndSlotOrNull(part) is { } link && link.Parent == parent && link.Slot == slot)
                return part;
        }

        return null;
    }

    /// <summary>Swaps the normal limbs of a fresh body for the saved ones (the same way surgery attaches a limb).</summary>
    private void RestoreLimbs(EntityUid body, SavedBody saved)
    {
        if (saved.Limbs.Count == 0 || !HasComp<BodyComponent>(body))
            return;

        var savedSlots = saved.Limbs.Select(l => l.Slot).ToHashSet();
        foreach (var limb in saved.Limbs)
        {
            if (!_proto.HasIndex<EntityPrototype>(limb.Proto) || FindPart(body, limb.ParentSlot) is not { } parent)
                continue;

            // What hangs off the old limb (a hand on an arm) has to come back on the new one.
            var oldChildren = new List<(string Slot, string Proto)>();
            if (FindChild(body, parent, limb.Slot) is { } old)
            {
                if (MetaData(old).EntityPrototype?.ID == limb.Proto)
                    continue;

                foreach (var (child, _) in _body.GetBodyChildren(body))
                {
                    if (_body.GetParentPartAndSlotOrNull(child) is { } link && link.Parent == old
                        && MetaData(child).EntityPrototype?.ID is { } childProto)
                        oldChildren.Add((link.Slot, childProto));
                }

                if (_containers.TryGetContainingContainer((old, null, null), out var container))
                    _containers.Remove(old, container, force: true);
                Del(old);
            }

            if (AttachNew(body, parent, limb.Slot, limb.Proto) is not { } fresh)
                continue;

            foreach (var (childSlot, childProto) in oldChildren)
            {
                if (!savedSlots.Contains(childSlot)) // a saved one goes on in its own turn
                    AttachNew(body, fresh, childSlot, childProto);
            }
        }
    }

    private EntityUid? AttachNew(EntityUid body, EntityUid parent, string slot, string proto)
    {
        var part = Spawn(proto, Transform(body).Coordinates);
        if (!TryComp<BodyPartComponent>(part, out var partComp))
        {
            Del(part);
            return null;
        }

        _body.TryCreatePartSlot(parent, slot, partComp.PartType, out _);
        if (!_body.AttachPart(parent, slot, part))
        {
            Del(part);
            return null;
        }

        return part;
    }

    #endregion

    #region Saving outside round end

    /// <summary>Saves one body now (deleted, bunkered, or a Body Expander dose).</summary>
    public void SaveBody(EntityUid body, CyberPersistentOwnerComponent? owner = null)
    {
        if (_restoring || !Resolve(body, ref owner, false) || owner.Character.Length == 0)
            return;

        _saves[Key(owner.UserId, owner.Character)] = Snapshot(body);
        Write(SavePath, _saves);
    }

    /// <summary>Into a bunker (cryo): save now, and stop that stored body saving over the character later.</summary>
    public void SaveAndRelease(EntityUid body)
    {
        if (!TryComp<CyberPersistentOwnerComponent>(body, out var owner))
            return;

        SaveBody(body, owner);
        RemComp<CyberPersistentOwnerComponent>(body);
    }

    private void OnOwnerDeleted(Entity<CyberPersistentOwnerComponent> ent, ref EntityTerminatingEvent args)
    {
        SaveBody(ent, ent.Comp);
    }

    private void OnExpanderDose(Entity<CyberPersistentOwnerComponent> ent, ref CyberExpanderDoseAddedEvent args)
    {
        SaveBody(ent, ent.Comp);
    }

    #endregion

    private void OnRunLevel(GameRunLevelChangedEvent args)
    {
        if (args.New != GameRunLevel.PostRound)
            return;

        SaveAll();
    }

    public void SaveAll()
    {
        // #Reclamation Project - nothing to write when nobody is being saved (the autosave runs every few minutes)
        if (!AllEntityQuery<CyberPersistentOwnerComponent>().MoveNext(out _))
            return;

        // All, paused too: a body in a bunker sits on a paused map.
        var query = AllEntityQuery<CyberPersistentOwnerComponent>();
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
    public string Description => "Augment whitelist: these players keep their augments between rounds (so does anyone with the Keep augments perk).";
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
