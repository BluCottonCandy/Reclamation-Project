using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.Chat.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle.Components;
using Content.Shared._Misfits.NPC.Components;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Station;
using Content.Shared.Roles;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class MilitiaResponderComponent : Component
{
    public TimeSpan NextLine;
    [DataField] public HashSet<EntityUid> IssuedGear = new();
}

[RegisterComponent]
public sealed partial class MilitiaIssuedGearComponent : Component;

public sealed class MilitiaResponderSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly SharedLayingDownSystem _layingDown = default!;
    [Dependency] private readonly ScribeFieldTurretSystem _sentries = default!;
    [Dependency] private readonly SharedStationSpawningSystem _outfits = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TimeSpan _nextSoldierCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<MilitiaResponderComponent, MobStateChangedEvent>(OnStateChanged);
        SubscribeLocalEvent<MilitiaResponderComponent, EntityTerminatingEvent>(OnLeaving);
        SubscribeLocalEvent<FollowerCommanderComponent, EntityTerminatingEvent>(OnLeaderRemoved);
        SubscribeLocalEvent<MilitiaIssuedGearComponent, ContainerGettingRemovedAttemptEvent>(OnStrip);
        SubscribeLocalEvent<MilitiaResponderComponent, GetAmmoCountEvent>(OnAmmoCount);
        SubscribeLocalEvent<MilitiaResponderComponent, TakeAmmoEvent>(OnAmmo);
        SubscribeLocalEvent<MobStateComponent, BeforeDamageChangedEvent>(OnBeamHit);
    }

    public void AnswerFlare(EntityUid shooter)
    {
        if (!_sentries.IsAlly(shooter, FieldSentryFaction.Minutemen))
            return;

        var count = 0;
        var responders = AllEntityQuery<MilitiaResponderComponent, RecruitedFollowerComponent>();
        while (responders.MoveNext(out var uid, out _, out var follower))
            if (follower.Commander == shooter && !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid))
                count++;

        for (; count < 2; count++)
        {
            var soldier = Spawn("MilitiaSOSResponder", FindArrivalPosition(shooter) ?? Transform(shooter).Coordinates);
            IssueEquipment((soldier, Comp<MilitiaResponderComponent>(soldier)));
            _npc.RecruitMilitiaResponder(soldier, shooter);
        }
    }

    public EntityCoordinates? FindArrivalPosition(EntityUid shooter, int radius = 1)
    {
        var here = Transform(shooter);
        if (here.GridUid is not {} grid || !TryComp<MapGridComponent>(grid, out var map))
            return null;
        var center = _maps.TileIndicesFor(grid, map, here.Coordinates);
        foreach (var offset in ArrivalOffsets(radius))
        {
            var tile = _maps.GetTileRef(grid, map, center + offset);
            if (tile.Tile.IsEmpty)
                continue;
            var occupied = false;
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(tile, -0.05f, LookupFlags.Uncontained))
            {
                if (!HasComp<MobStateComponent>(uid) && !(TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide && body.Hard))
                    continue;
                occupied = true;
                break;
            }
            if (!occupied)
                return _maps.GridTileToLocal(grid, map, center + offset);
        }
        return null;
    }

    private static IEnumerable<Vector2i> ArrivalOffsets(int radius)
    {
        yield return new Vector2i(0, 1);
        yield return new Vector2i(0, -1);
        yield return new Vector2i(-1, 0);
        yield return new Vector2i(1, 0);
        for (var ring = 2; ring <= radius; ring++)
        {
            for (var x = -ring; x <= ring; x++)
            for (var y = -ring; y <= ring; y++)
                if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring)
                    yield return new Vector2i(x, y);
        }
    }

    private void IssueEquipment(Entity<MilitiaResponderComponent> ent)
    {
        // Spawn has finished building the human's body and hands. Draw the service musket
        // separately so its NPC fire rate and ammunition do not change player-issued muskets.
        var kit = _prototypes.Index<StartingGearPrototype>("MinutemenPrivateGear");
        var equipment = new Dictionary<string, EntProtoId>(kit.Equipment);
        equipment.Remove("suitstorage");
        _outfits.EquipStartingGear(ent, new StartingGearPrototype { Equipment = equipment, Storage = kit.Storage });
        var slots = _inventory.GetSlotEnumerator(ent.Owner);
        while (slots.NextItem(out var item))
            MarkIssued(ent.Comp, item);

        var musket = Spawn("MilitiaResponderMusket", Transform(ent).Coordinates);
        if (_hands.TryPickupAnyHand(ent, musket, checkActionBlocker: false, animate: false) ||
            _inventory.TryEquip(ent, musket, "suitstorage", force: true))
            MarkIssued(ent.Comp, musket);
        else
            QueueDel(musket);

        foreach (var item in ent.Comp.IssuedGear)
        {
            EnsureComp<MilitiaIssuedGearComponent>(item);
            EnsureComp<UnremoveableComponent>(item);
        }
        ScheduleLine(ent.Comp);
    }

    private void MarkIssued(MilitiaResponderComponent soldier, EntityUid item)
    {
        if (!soldier.IssuedGear.Add(item) || !TryComp<ContainerManagerComponent>(item, out var contents))
            return;
        foreach (var container in contents.Containers.Values)
            foreach (var inside in container.ContainedEntities)
                MarkIssued(soldier, inside);
    }

    private void OnStrip(EntityUid item, MilitiaIssuedGearComponent component, ContainerGettingRemovedAttemptEvent args) => args.Cancel();

    private void OnLeaving(Entity<MilitiaResponderComponent> ent, ref EntityTerminatingEvent args)
    {
        foreach (var item in ent.Comp.IssuedGear)
            QueueDel(item);
    }

    private void OnLeaderRemoved(Entity<FollowerCommanderComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.MilitiaResponders == 0)
            return;
        var soldiers = AllEntityQuery<MilitiaResponderComponent, RecruitedFollowerComponent>();
        while (soldiers.MoveNext(out var uid, out _, out var follower))
            if (follower.Commander == ent.Owner)
                QueueDel(uid);
    }

    private void OnStateChanged(Entity<MilitiaResponderComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            QueueDel(ent);
    }

    private void OnAmmoCount(Entity<MilitiaResponderComponent> ent, ref GetAmmoCountEvent args) =>
        args.Count = args.Capacity = int.MaxValue;

    private void OnAmmo(EntityUid ent, MilitiaResponderComponent component, TakeAmmoEvent args)
    {
        if (!HasComp<MilitiaResponderComponent>(args.User))
            return;
        var beam = _prototypes.Index<HitscanPrototype>("MinutemenLaserMusketBeam");
        for (var i = 0; i < args.Shots; i++)
            args.Ammo.Add((null, beam));
    }

    private void OnBeamHit(Entity<MobStateComponent> target, ref BeforeDamageChangedEvent args)
    {
        if (args.Origin is not {} shooter || !HasComp<MilitiaResponderComponent>(shooter))
            return;
        // A civilian or another patrol member can cross a live beam after its target has been chosen.
        if (!TryComp<NPCRangedCombatComponent>(shooter, out var combat) || target.Owner != combat.Target ||
            _sentries.IsAlly(target, FieldSentryFaction.Minutemen))
            args.Cancelled = true;
    }

    private void ScheduleLine(MilitiaResponderComponent soldier) =>
        soldier.NextLine = _timing.CurTime + TimeSpan.FromSeconds(_random.Next(45, 91));

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextSoldierCheck)
            return;
        _nextSoldierCheck = _timing.CurTime + TimeSpan.FromSeconds(1);
        var soldiers = EntityQueryEnumerator<MilitiaResponderComponent, MobStateComponent>();
        while (soldiers.MoveNext(out var uid, out var soldier, out var mob))
        {
            if (mob.CurrentState != MobState.Alive || !_npc.IsAwake(uid))
                continue;

            if (TryComp<StandingStateComponent>(uid, out var posture) && posture.CurrentState == StandingState.Lying &&
                !HasComp<KnockedDownComponent>(uid) && !HasComp<StunnedComponent>(uid) && !HasComp<SleepingComponent>(uid) &&
                !(TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled))
                _layingDown.TryStandUp(uid, standingState: posture);

            if (_timing.CurTime < soldier.NextLine)
                continue;
            ScheduleLine(soldier);
            var line = _random.Prob(0.01f) ? "mm-soldier-line-rare" : $"mm-soldier-line-{_random.Next(1, 6)}";
            _chat.TrySendInGameICMessage(uid, Loc.GetString(line), InGameICChatType.Speak, false);
        }
    }
}
