using Content.Server._ReclamationProject.Supplies;
using Content.Shared.Store.Components;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._Reclamation.Bunkers;
using Content.Shared.Atmos;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Body.Organ;
using Content.Shared.Damage;
using Content.Shared._Misfits.PlayerData.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Timing;
using Robust.Server.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using Robust.Shared.Player;
using Content.Server.Gravity;
using Content.Server.Warps;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Content.Shared.Mobs;
using Content.Shared.Ghost;
using Content.Shared.Bed.Sleep;

namespace Content.Server._Reclamation.Bunkers;

/// <summary>
/// Character-owned, server-side interiors. Reuses cryostorage, grid serialization and normal containers.
/// Character ownership uses the existing DB profile row, never a mutable name or current lobby selection.
/// </summary>
public sealed partial class PersonalBunkerSystem : EntitySystem
{
    [Dependency] private readonly IServerDbManager _db = default!;
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly WarperSystem _warper = default!;
    [Dependency] private readonly GravitySystem _gravity = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedRoofSystem _roofs = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedPopupSystem _popups = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly BunkerDisplayWeaponSystem _displays = default!;
    [Dependency] private readonly FactionBlueprintRemovalSystem _blueprints = default!;

    [Dependency] private readonly UseDelaySystem _useDelay = default!;

    [Dependency] private readonly IAdminManager _admins = default!;

    private sealed record Identity(string Account, Task<int?> Profile);
    internal sealed class Room(string key, EntityUid map, EntityUid grid, EntityUid hatch)
    {
        public readonly string Key = key;
        public readonly EntityUid Map = map;
        public readonly EntityUid Grid = grid;
        public EntityUid Hatch = hatch;
        public EntityUid Owner;
        public string OwnerName = string.Empty;
        public TimeSpan NextVisitRequest;
        public TimeSpan? EmptySince;
        public bool SaveQueued;
        public bool CaptureFailed;
    }

    private readonly Dictionary<EntityUid, Identity> _identities = new();
    private readonly Dictionary<string, Room> _rooms = new();
    private readonly Queue<(EntityUid Hatch, EntityUid User)> _loads = new();
    private readonly HashSet<EntityUid> _queued = new();
    private readonly HashSet<EntityUid> _cryoBypass = new();
    private readonly HashSet<EntityUid> _forcedExits = new();
    private readonly Queue<Room> _saveRequests = new();
    private readonly BunkerSaveQueue _saves = new();
    private EntityUid? _savingGrid;
    private readonly Dictionary<EntityUid, bool> _saveMembership = new();
    private sealed record PendingRead(EntityUid Hatch, EntityUid User, string Key, string Path,
        Task<BunkerSnapshotReferences.Parsed> Task);
    private PendingRead? _reading;
    private TimeSpan _nextScan;
    private bool _stopping;
    private const int MaxRooms = 32;
    private static readonly Vector2 DefaultLadderPosition = new(.5f, -2.5f);

    internal EntityCoordinates GetBunkerArrival(EntityUid grid)
    {
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<PersonalBunkerExitComponent>(child))
                return Transform(child).Coordinates;
        }

        // Older or edited rooms may no longer contain a ladder.
        return new EntityCoordinates(grid, DefaultLadderPosition + Vector2.UnitY);
    }

    public override void Initialize()
    {
        base.Initialize();
        InitializeMaterialLocker();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<BunkerAnimalComponent, PlayerAttachedEvent>((_, animal, _) => animal.WasPlayerControlled = true);
        SubscribeLocalEvent<BunkerAnimalComponent, MindAddedMessage>((_, animal, _) => animal.WasPlayerControlled = true);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        _players.PlayerStatusChanged += OnPlayerStatusChanged;
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, InteractHandEvent>(OnInteract);
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, ContainerIsInsertingAttemptEvent>(OnInsert);
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, PersonalBunkerChoiceMessage>(OnChoice);
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, ListBunkerVisitorsMessage>(OnListVisits);
        SubscribeLocalEvent<PersonalBunkerEntranceComponent, RequestBunkerVisitMessage>(OnRequestVisit);
        SubscribeLocalEvent<PersonalBunkerExitComponent, ActivateInWorldEvent>(OnExit);
        SubscribeLocalEvent<PersonalBunkerExitComponent, InteractHandEvent>(OnExitHand);
        SubscribeLocalEvent<RoundEndedEvent>(OnRoundEnd);
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(OnCleanup);
        SubscribeLocalEvent<Robust.Shared.Map.Events.BeforeEntityReadEvent>(OnBunkerRead,
            after: new[] { typeof(Content.Server.Maps.MapMigrationSystem) });
        _loader.OnIsSerializable += FilterSave;
    }

    public override void Shutdown()
    {
        if (!_stopping) SaveAll();
        _loader.OnIsSerializable -= FilterSave;
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
        base.Shutdown();
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        var prefs = _preferences.GetPreferences(args.Player.UserId);
        _identities[args.Mob] = new Identity(args.Player.UserId.UserId.ToString("N"),
            _db.GetBunkerProfileIdAsync(args.Player.UserId, prefs.SelectedCharacterIndex, args.Profile.Name));
    }

    private bool CanUse(EntityUid hatch, EntityUid user)
    {
        return !_stopping && Exists(hatch) && Exists(user) && HasComp<ActorComponent>(user)
            && HasComp<CanEnterCryostorageComponent>(user) && !_mobState.IsIncapacitated(user)
            && Transform(user).Coordinates.TryDistance(EntityManager, Transform(hatch).Coordinates, out var distance)
            && distance <= 2f;
    }

    private void Open(EntityUid hatch, EntityUid user)
    {
        if (CanUse(hatch, user))
            _ui.TryOpenUi(hatch, PersonalBunkerUiKey.Key, user);
    }
    private void OnActivate(Entity<PersonalBunkerEntranceComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled) return;
        Open(ent, args.User);
        args.Handled = true;
    }
    private void OnInteract(Entity<PersonalBunkerEntranceComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled) return;
        Open(ent, args.User);
        args.Handled = true;
    }
    private void OnInsert(Entity<PersonalBunkerEntranceComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (_cryoBypass.Contains(args.EntityUid)) return;
        args.Cancel();
        Open(ent, args.EntityUid);
    }
    private void OnChoice(Entity<PersonalBunkerEntranceComponent> ent, ref PersonalBunkerChoiceMessage args)
    {
        var user = args.Actor;
        if (!CanUse(ent, user)) return;
        _ui.CloseUi(ent.Owner, PersonalBunkerUiKey.Key, user);
        if (!args.Room)
        {
            if (!TryComp<CryostorageComponent>(ent, out var cryo)
                || !_containers.TryGetContainer(ent, cryo.ContainerId, out var container)) return;
            _cryoBypass.Add(user);
            try { _containers.Insert(user, container); }
            finally { _cryoBypass.Remove(user); }
            return;
        }
        if (_queued.Add(user)) _loads.Enqueue((ent, user));
    }

    private void Notice(EntityUid user, string text) => _popups.PopupEntity(text, user, user);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_stopping) return;
        if (_saves.HasWork) ReportSave(_saves.Update(Folder));
        // Capture at most one vacant room per tick, outside the exit/teleport event.
        // Do not stack a normal room load or unload on the same tick as a capture.
        var roomWork = CaptureQueuedSave();
        if (!roomWork && _reading is { Task.IsCompleted: true } read)
        {
            _reading = null;
            // Observe read errors even if the player walked away while the worker ran.
            if (read.Task.Exception is { } error)
                Log.Error($"Bunker snapshot read failed: {error.GetBaseException().Message}");
            _queued.Remove(read.User);
            if (CanUse(read.Hatch, read.User))
            {
                if (read.Task.IsFaulted)
                    Notice(read.User, "Your room could not be loaded. Your previous save has been preserved.");
                else
                    Enter(read.Hatch, read.User, read);
            }
            roomWork = true;
        }
        else if (!roomWork && _reading == null && _loads.TryDequeue(out var request))
        {
            _queued.Remove(request.User);
            if (CanUse(request.Hatch, request.User)) Enter(request.Hatch, request.User);
            roomWork = true;
        }
        if (_time.CurTime < _nextScan) return;
        _nextScan = _time.CurTime + TimeSpan.FromSeconds(2);
        UpdateAdminInspections();
        ProcessForcedExits();
        UpdateVisitRequests();
        EvictUnattendedGhosts();
        foreach (var uid in _identities.Keys.Where(uid => !Exists(uid)).ToArray()) _identities.Remove(uid);
        // Scan each occupant component once for all rooms, rather than once per room.
        if (_rooms.Count == 0) return;
        var occupiedMaps = OccupiedMaps();
        foreach (var room in _rooms.Values)
        {
            if (occupiedMaps.Contains(room.Map)) room.EmptySince = null;
            else room.EmptySince ??= _time.CurTime;
        }
        var empty = _rooms.Values.Where(r => r.EmptySince is {} since && _time.CurTime - since >= TimeSpan.FromSeconds(10)).ToArray();
        if (empty.Length > 0)
        {
            // Never unload while a snapshot/publication is pending. A failed save is still
            // attempted only once: preserve the previous manifest and do not restart retries.
            foreach (var room in empty)
            {
                if (roomWork) break;
                if (room.SaveQueued || room.CaptureFailed || _saves.Contains(room.Key) || _saves.Failed(room.Key)) continue;
                // Recheck before unloading. Never delete an occupied room or its bodies.
                if (Occupied(room)) continue;
                _rooms.Remove(room.Key);
                QueueDel(room.Map);
                roomWork = true;
            }
        }
    }

    private void Enter(EntityUid hatch, EntityUid user, PendingRead? read = null)
    {
        if (!_identities.TryGetValue(user, out var identity) || !identity.Profile.IsCompletedSuccessfully)
        {
            Notice(user, "Your character's room record is not ready. Please try again shortly.");
            return;
        }
#pragma warning disable RA0004 // IsCompletedSuccessfully above guarantees this read cannot block or deadlock.
        var completedProfile = identity.Profile.Result;
#pragma warning restore RA0004
        if (completedProfile is not {} profile)
        {
            Notice(user, "This character has no saved server profile yet.");
            return;
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.Account + ":" + profile))).ToLowerInvariant();
        EntityUid? loadingMap = null;
        try
        {
            if (!_rooms.TryGetValue(key, out var room))
            {
                if (_rooms.Count >= MaxRooms) { Notice(user, "All bunker rooms are currently occupied. Please try later."); return; }
                var manifest = ReadManifest();
                EntityUid map;
                EntityUid grid;
                if (read != null && (read.Key != key || !manifest.ContainsKey(key)))
                    throw new IOException("Bunker record changed during loading.");
                if (manifest.TryGetValue(key, out var filename))
                {
                    var path = SafeFile(filename);
                    // One read at a time. Recheck the hatch, profile, capacity and
                    // current manifest before consuming a completed read.
                    if (read == null || read.Path != path)
                    {
                        var task = Task.Run(() => BunkerSnapshotReferences.Parse(File.ReadAllText(path)));
                        _reading = new PendingRead(hatch, user, key, path, task);
                        _queued.Add(user);
                        return;
                    }
#pragma warning disable RA0004 // Update only resumes a completed read.
                    var parsed = read.Task.GetAwaiter().GetResult();
#pragma warning restore RA0004
                    (map, grid) = LoadBunkerSnapshot(path, key, parsed);
                    loadingMap = map;
                }
                else
                {
                    map = _maps.CreateMap(out var mapId);
                    loadingMap = map;
                    var created = _maps.CreateGridEntity(mapId);
                    grid = created.Owner;
                    var roof = EnsureComp<RoofComponent>(grid);
                    for (var x = -4; x <= 4; x++)
                    for (var y = -4; y <= 4; y++)
                    {
                        var pos = new Vector2i(x, y);
                        _maps.SetTile(created, pos, new Tile(_tiles["N14FloorConcrete"].TileId));
                        _roofs.SetRoof((grid, created.Comp, roof), pos, true);
                        if (Math.Abs(x) == 4 || Math.Abs(y) == 4)
                            Spawn("ReclamationPersonalBunkerWall", new EntityCoordinates(grid, new Vector2(x + .5f, y + .5f)));
                    }
                    Spawn("ReclamationPersonalBunkerExit", new EntityCoordinates(grid, DefaultLadderPosition));
                }
                RestoreRoomContents(grid, map);
                var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
                air.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                air.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
                _atmosphere.SetMapAtmosphere(map, false, air);
                _gravity.EnableGravity(grid);
                room = new Room(key, map, grid, hatch);
                _rooms.Add(key, room);
                // From here the registered room owns the map, including if teleporting fails.
                loadingMap = null;
            }
            room.Hatch = hatch;
            _visitorHatches.Remove(user);
            room.Owner = user;
            room.OwnerName = Name(user);
            room.EmptySince = null;
            MoveWithDraggedItem(user, GetBunkerArrival(room.Grid));
        }
        catch (Exception e)
        {
            if (loadingMap is { } incompleteMap && Exists(incompleteMap)) QueueDel(incompleteMap);
            Log.Error($"Could not open bunker {key}: {e}");
            Notice(user, "Your room could not be loaded. Your previous save has been preserved.");
        }
    }

    internal void RestoreRoomContents(EntityUid grid, EntityUid map)
    {
        // Loading can restore prototype components without raising MapInit again.
        // Include mounted/equipped items and older saves without display markers.
        InitializeRoomLocker(grid);
        _blueprints.PurgeTree(grid);
        var belongings = GetRoomBelongings(grid, restoreAnimals: true);
        foreach (var item in belongings)
        {
            if (!Exists(item)) continue;
            ContainStoredRelic(item);
            // Stores loaded from an interior have a new map identity on every visit.
            if (TryComp<StoreComponent>(item, out var store))
                store.StartingMap = map;
            if (!HasComp<BunkerAnimalComponent>(item))
                _displays.Decommission(item);
            if (!Exists(item)) continue;
            // Stored furniture can contain cooldown timestamps from a different server uptime.
            // Reset its interaction delays, including legacy saves, so shelves open immediately.
            if (HasComp<StorageComponent>(item) && TryComp<UseDelayComponent>(item, out var delay))
                foreach (var id in delay.Delays.Keys.ToArray())
                    _useDelay.CancelDelay((item, delay), id);
        }
    }

    private void OnExit(Entity<PersonalBunkerExitComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled) return;
        Exit(ent, args.User);
        args.Handled = true;
    }
    private void OnExitHand(Entity<PersonalBunkerExitComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled) return;
        Exit(ent, args.User);
        args.Handled = true;
    }
    private void Exit(EntityUid ladder, EntityUid user)
    {
        if (!Transform(user).Coordinates.TryDistance(EntityManager, Transform(ladder).Coordinates, out var distance) || distance > 2) return;
        var grid = Transform(ladder).GridUid;
        if (IsActiveAdminGhost(user) && _adminOrigins.ContainsKey(user))
        {
            ReturnAdminFromBunker(user);
            return;
        }
        var room = _rooms.Values.FirstOrDefault(r => r.Grid == grid);
        if (room == null || Transform(user).GridUid != grid) return;
        ReturnToHatch(room, user);
    }

    /// <summary>Resolve the real-world hatch for computer maps inside instanced rooms.</summary>
    public EntityCoordinates GetExteriorCoordinates(EntityUid entity)
    {
        var room=_rooms.Values.FirstOrDefault(r=>r.Map==Transform(entity).MapUid);
        return room!=null && Exists(room.Hatch)?Transform(room.Hatch).Coordinates:Transform(entity).Coordinates;
    }

    private bool ReturnToHatch(Room room, EntityUid user)
    {
        var hatch = room.Hatch;
        if (_visitorHatches.TryGetValue(user, out var origin) && origin.Map == room.Map && Exists(origin.Hatch))
            hatch = origin.Hatch;
        if (!Exists(hatch))
        {
            var query = EntityQueryEnumerator<PersonalBunkerEntranceComponent>();
            if (!query.MoveNext(out hatch, out _)) { Notice(user, "No safe return hatch exists. Ask an administrator for help."); return false; }
        }
        MoveWithDraggedItem(user, Transform(hatch).Coordinates);
        if (Transform(user).MapUid == room.Map) return false;
        _visitorHatches.Remove(user);
        if (!Occupied(room)) QueueSave(room);
        return true;
    }

    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState is MobState.Critical or MobState.SoftCritical or MobState.Dead)
            QueueForcedExit(args.Target);
    }

    private void OnPlayerDetached(PlayerDetachedEvent args) => QueueForcedExit(args.Entity);

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus is SessionStatus.Disconnected or SessionStatus.Zombie
            && args.Session.AttachedEntity is {} body)
            QueueForcedExit(body);
    }

    private void QueueForcedExit(EntityUid body)
    {
        if (Exists(body) && _rooms.Values.Any(room => room.Map == Transform(body).MapUid))
            _forcedExits.Add(body);
    }

    private void ProcessForcedExits()
    {
        // Moving bodies from here avoids changing maps during mob-state or session event dispatch.
        foreach (var body in _forcedExits.ToArray())
        {
            _forcedExits.Remove(body);
            if (!Exists(body)) continue;
            var room = _rooms.Values.FirstOrDefault(room => room.Map == Transform(body).MapUid);
            if (room != null) ProcessForcedExit(room, body);
        }
    }

    internal void ProcessForcedExit(Room room, EntityUid body)
    {
        if (IsActiveAdminGhost(body)) return;
        if (HasComp<BunkerAnimalComponent>(body) && !IsBunkerOccupant(body))
            return;
        if (_mobState.IsAlive(body) && TryComp<ActorComponent>(body, out var actor)
            && actor.PlayerSession.Status == SessionStatus.InGame) return;
        if (!ReturnToHatch(room, body)) _forcedExits.Add(body);
    }

    private bool HasActivePlayer(Room room, bool requireAwake)
    {
        var players = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (players.MoveNext(out var uid, out var actor, out var transform))
            if (transform.MapUid == room.Map && actor.PlayerSession.Status == SessionStatus.InGame
                && !HasComp<GhostComponent>(uid) && _mobState.IsAlive(uid)
                && (!requireAwake || !HasComp<SleepingComponent>(uid)))
                return true;
        return false;
    }

    private List<EntityUid> GetRoomBelongings(EntityUid grid, bool restoreAnimals = false)
    {
        var belongings = new List<EntityUid>();
        var pending = new Stack<(EntityUid Uid, int Depth)>();
        pending.Push((grid, 0));
        while (pending.TryPop(out var next))
        {
            if (next.Depth > 128 || !Exists(next.Uid) || IsBunkerOccupant(next.Uid))
                continue;
            if (restoreAnimals && TryComp<BunkerAnimalComponent>(next.Uid, out var animal)
                && animal.StoredDamage is { } storedDamage
                && TryComp<DamageableComponent>(next.Uid, out var damage))
            {
                animal.StoredDamage = null;
                // Loaded grids skip map initialization. The NPC now has a different entity ID.
                if (TryComp<HTNComponent>(next.Uid, out var ai))
                    ai.Blackboard.SetValue(NPCBlackboard.Owner, next.Uid);
                _damage.SetDamage(next.Uid, damage, new DamageSpecifier { DamageDict = storedDamage });
                _mobState.ChangeMobState(next.Uid, animal.StoredState);
            }
            belongings.Add(next.Uid);
            var children = Transform(next.Uid).ChildEnumerator;
            while (children.MoveNext(out var child))
                pending.Push((child, next.Depth + 1));
        }
        return belongings;
    }

    private bool IsActiveAdminGhost(EntityUid uid)
    {
        return HasComp<GhostComponent>(uid)
            && TryComp<ActorComponent>(uid, out var actor)
            && actor.PlayerSession.Status == SessionStatus.InGame
            && _admins.IsAdmin(actor.PlayerSession);
    }

    private void EvictUnattendedGhosts()
    {
        if (_rooms.Count == 0) return;

        // Index only bunker maps, then scan players and ghosts once regardless of room count.
        var unattended = new Dictionary<EntityUid, Room>(_rooms.Count);
        foreach (var room in _rooms.Values)
            unattended[room.Map] = room;

        var players = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (players.MoveNext(out var uid, out var actor, out var transform))
        {
            if (transform.MapUid is not { } map || !unattended.ContainsKey(map)
                || actor.PlayerSession.Status != SessionStatus.InGame || HasComp<GhostComponent>(uid)
                || !_mobState.IsAlive(uid) || HasComp<SleepingComponent>(uid)) continue;
            unattended.Remove(map);
            if (unattended.Count == 0) return;
        }

        var ghosts = new List<(Room Room, EntityUid Ghost)>();
        var query = EntityQueryEnumerator<GhostComponent, TransformComponent>();
        while (query.MoveNext(out var ghost, out _, out var xform))
            if (xform.MapUid is { } mapId && unattended.TryGetValue(mapId, out var target) && !IsActiveAdminGhost(ghost))
                ghosts.Add((target, ghost));

        // Teleports can change the query, so defer them until enumeration is complete.
        foreach (var (targetRoom, entity) in ghosts)
            ReturnToHatch(targetRoom, entity);
    }

    private void MoveWithDraggedItem(EntityUid user, EntityCoordinates destination)
    {
        // Reuse normal teleport handling for pulling, velocity and followers.
        var marker = Spawn(null, destination);
        try
        {
            if (!_warper.WarpEntityTo(user, marker))
                Notice(user, "The bunker destination is unavailable. Please try again.");
        }
        finally { QueueDel(marker); }
    }

    private bool Occupied(Room room) => HasOccupant<ActorComponent>(room.Map)
        || HasOccupant<GhostComponent>(room.Map)
        || HasOccupant<MobStateComponent>(room.Map)
        || HasOccupant<MindContainerComponent>(room.Map);

    private HashSet<EntityUid> OccupiedMaps()
    {
        var maps = new HashSet<EntityUid>();
        if (_rooms.Count == 0) return maps;
        AddOccupantMaps<ActorComponent>(maps);
        AddOccupantMaps<GhostComponent>(maps);
        AddOccupantMaps<MobStateComponent>(maps);
        AddOccupantMaps<MindContainerComponent>(maps);
        return maps;
    }

    private void AddOccupantMaps<T>(HashSet<EntityUid> maps) where T : Component
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
            if (transform.MapUid is { } map && !maps.Contains(map) && IsBunkerOccupant(uid)) maps.Add(map);
    }

    private bool HasOccupant<T>(EntityUid map) where T : Component
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
            if (transform.MapUid == map && IsBunkerOccupant(uid)) return true;
        return false;
    }

    private bool IsBunkerOccupant(EntityUid uid)
    {
        if (HasComp<ActorComponent>(uid) || HasComp<GhostComponent>(uid) || HasComp<PersistentPlayerDataComponent>(uid))
            return true;

        var hasMindContainer = TryComp<MindContainerComponent>(uid, out var mind);
        if (mind is { HasMind: true } or { OriginalMind: not null })
            return true;

        if (HasComp<MobStateComponent>(uid))
            return !TryComp<BunkerAnimalComponent>(uid, out var animal) || animal.WasPlayerControlled
                || HasComp<HumanoidAppearanceComponent>(uid)
                || MetaData(uid).EntityPrototype?.MapSavable != true || (!animal.KeepAfterDeath && _mobState.IsDead(uid));

        // An installed animal brain gets its own empty mind container. Keep it with its body.
        return hasMindContainer && !(TryComp<OrganComponent>(uid, out var organ) && organ.Body is { } body
            && HasComp<BunkerAnimalComponent>(body));
    }

    /// <summary>Also excludes everything an occupant wears or carries, including items nested inside bags.</summary>
    public bool IsRoomBelonging(EntityUid uid, EntityUid grid)
    {
        if (uid == grid) return true;
        var current = uid;
        for (var depth = 0; depth < 128; depth++)
        {
            if (IsBunkerOccupant(current)) return false;
            var parent = Transform(current).ParentUid;
            if (parent == grid) return true;
            if (!parent.IsValid() || !Exists(parent)) return false;
            current = parent;
        }
        return false;
    }
    private void FilterSave(Entity<MetaDataComponent> ent, ref bool serializable)
    {
        if (_savingGrid is { } grid)
        {
            if (!serializable) return;
            // The serializer asks about the same item during traversal and link resolution.
            if (!_saveMembership.TryGetValue(ent.Owner, out var belongs))
                _saveMembership[ent.Owner] = belongs = IsRoomBelonging(ent.Owner, grid);
            serializable = belongs;
        }
        else if (HasComp<BunkerAnimalComponent>(ent))
            serializable = false; // Animals remain excluded from ordinary map saves.
    }

    private string Folder => Path.Combine(_resources.UserData.RootDir ?? throw new IOException("Server storage unavailable."), "reclamation_bunkers");
    private string SafeFile(string filename) => BunkerSaveQueue.SafeFile(Folder, filename);
    private Dictionary<string, string> ReadManifest() => BunkerSaveQueue.ReadManifest(Folder);
    public void SaveBeforeShutdown()
    {
        SaveAll(includeOccupied: true);
        _stopping = true;
    }

    private void OnRoundEnd(RoundEndedEvent args) => SaveAll(includeOccupied: true);
    private void OnCleanup(Content.Shared.GameTicking.RoundRestartCleanupEvent args)
    {
        SaveAll(includeOccupied: true);
        ClearVisits();
        _rooms.Clear();
        _adminInspections.Clear();
        _adminOrigins.Clear();
        _identities.Clear();
        _loads.Clear();
        _reading = null;
        _saves.ClearFailures();
        _queued.Clear();
        _forcedExits.Clear();
        _saveRequests.Clear();
        _stopping = false;
    }
}
