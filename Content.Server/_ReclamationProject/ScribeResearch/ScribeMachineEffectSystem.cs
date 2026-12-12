using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Server.Xenoarchaeology.XenoArtifacts.Events;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Materials;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribePressureReliefComponent : Component;

[RegisterComponent]
public sealed partial class ScribeMagneticSurgeComponent : Component;

[RegisterComponent]
public sealed partial class ScribeDistressBeaconComponent : Component;

// The artifact changes nodes immediately after activation. The valve must finish independently.
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ScribeVentingComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ReleaseAt;
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ScribeBeaconInvestigationComponent : Component
{
    [DataField] public EntityCoordinates Destination;
    [DataField] public HTNCompoundTask OriginalTask = default!;
    [DataField] public ProtoId<HTNCompoundPrototype> InvestigationTask;
    [DataField] public float? PreviousRange;
    [DataField] public float? PreviousCloseRange;
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan Expires;
}

public sealed class ScribeMachineEffectSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly NPCRetaliationSystem _retaliation = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly SoundSpecifier Whistle = new SoundPathSpecifier("/Audio/Items/Whistle/trench_whistle_1.ogg");
    private static readonly SoundSpecifier Steam = new SoundPathSpecifier("/Audio/_Misfits/Machines/steam_short.ogg");
    private static readonly SoundSpecifier Coil = new SoundPathSpecifier("/Audio/Machines/scanbuzz.ogg");
    private static readonly SoundSpecifier Evacuation = new SoundPathSpecifier("/Audio/_ReclamationProject/ScribeResearch/evacuation.wav");

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribePressureReliefComponent, ArtifactActivatedEvent>(OnPressure);
        SubscribeLocalEvent<ScribeMagneticSurgeComponent, ArtifactActivatedEvent>(OnMagnet);
        SubscribeLocalEvent<ScribeDistressBeaconComponent, ArtifactActivatedEvent>(OnBeacon);
        SubscribeLocalEvent<ScribeBeaconInvestigationComponent, ComponentShutdown>(OnInvestigationEnded);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var vents = EntityQueryEnumerator<ScribeVentingComponent>();
        while (vents.MoveNext(out var uid, out var vent))
        {
            if (now < vent.ReleaseAt)
                continue;
            RemCompDeferred<ScribeVentingComponent>(uid);
            if (TryComp<ArtifactComponent>(uid, out var relic) && !relic.Contained && !relic.IsSuppressed &&
                !_containers.IsEntityInContainer(uid))
                ReleaseSteam(uid);
        }

        var listeners = EntityQueryEnumerator<ScribeBeaconInvestigationComponent>();
        while (listeners.MoveNext(out var mob, out var investigation))
        {
            if (now < investigation.Expires && _npc.IsAwake(mob) && !HasComp<ActorComponent>(mob) &&
                !HasComp<RecruitedFollowerComponent>(mob) && !Transform(mob).Coordinates.InRange(EntityManager, investigation.Destination, 1.5f))
                continue;
            RemCompDeferred<ScribeBeaconInvestigationComponent>(mob);
        }
    }

    private void OnPressure(EntityUid uid, ScribePressureReliefComponent comp, ArtifactActivatedEvent args)
    {
        _audio.PlayPvs(Whistle, uid);
        _popup.PopupEntity(Loc.GetString("bos-scribe-pressure-warning"), uid, PopupType.MediumCaution);
        EnsureComp<ScribeVentingComponent>(uid).ReleaseAt = _timing.CurTime + TimeSpan.FromSeconds(1);
    }

    private void ReleaseSteam(EntityUid uid)
    {
        var origin = _transform.GetMapCoordinates(uid);
        var direction = Transform(uid).GridUid is {} grid
            ? _transform.GetWorldRotation(grid).RotateVec(-Vector2.UnitY)
            : -Vector2.UnitY;
        _audio.PlayPvs(Steam, uid);
        for (var tile = 1; tile <= 2; tile++)
        {
            var position = origin.Offset(direction * tile);
            if (!_interaction.InRangeUnobstructed(uid, position, 2.5f))
                break;
            Spawn("BoSScribeSteamPuff", _transform.ToCoordinates(position));
        }

        var heat = new DamageSpecifier(_prototypes.Index<DamageTypePrototype>("Heat"), 8);
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(origin, 2.6f, LookupFlags.Uncontained))
        {
            var offset = _transform.GetMapCoordinates(mob.Owner).Position - origin.Position;
            var ahead = Vector2.Dot(offset, direction);
            if (ahead is < 0.25f or > 2.5f || (offset - direction * ahead).LengthSquared() > 0.25f ||
                !_interaction.InRangeUnobstructed(uid, mob.Owner, 2.6f))
                continue;
            _damage.TryChangeDamage(mob.Owner, heat, origin: uid);
            _throwing.TryThrow(mob.Owner, direction, 4f, uid, 0, compensateFriction: true, recoil: false, doSpin: false);
        }
    }

    private void OnMagnet(EntityUid uid, ScribeMagneticSurgeComponent comp, ArtifactActivatedEvent args)
    {
        const float range = 4f;
        var origin = _transform.GetMapCoordinates(uid);
        _audio.PlayPvs(Coil, uid);
        _popup.PopupEntity(Loc.GetString("bos-scribe-magnet-pulse"), uid);
        foreach (var (item, materials) in _lookup.GetEntitiesInRange<PhysicalCompositionComponent>(origin, range, LookupFlags.Uncontained))
        {
            var xform = Transform(item);
            if (item == uid || xform.Anchored || xform.ParentUid != (xform.GridUid ?? xform.MapUid) ||
                !HasComp<ItemComponent>(item) || HasComp<MobStateComponent>(item) ||
                !TryComp<PhysicsComponent>(item, out var body) || body.BodyType != BodyType.Dynamic ||
                !materials.MaterialComposition.Keys.Any(m => m is "Steel" or "Plasteel" or "Iron" or "Scrap" or "ScrapElectronic"))
                continue;

            var offset = origin.Position - _transform.GetMapCoordinates(item).Position;
            var distance = offset.Length();
            if (distance is < 0.15f or > range || !_interaction.InRangeUnobstructed(uid, item, range))
                continue;
            // Use floor friction and normal collisions: loose tools slide, without becoming thrown weapons.
            _physics.ApplyLinearImpulse(item, offset / distance * (Math.Min(distance * 4f, 7f) * body.Mass), body: body);
        }
    }

    private void OnBeacon(EntityUid uid, ScribeDistressBeaconComponent comp, ArtifactActivatedEvent args)
    {
        const float range = 12f;
        var origin = _transform.GetMapCoordinates(uid);
        var destination = _maps.TryFindGridAt(origin, out var grid, out _)
            ? _transform.ToCoordinates(grid, origin)
            : _transform.ToCoordinates(origin);
        _audio.PlayPvs(Evacuation, uid);
        _chat.TrySendInGameICMessage(uid, Loc.GetString("bos-scribe-beacon-message"),
            InGameICChatType.Speak, false, ignoreActionBlocker: true);

        foreach (var (mob, brain) in _lookup.GetEntitiesInRange<HTNComponent>(origin, range, LookupFlags.Uncontained))
        {
            if (Vector2.DistanceSquared(origin.Position, _transform.GetMapCoordinates(mob).Position) > range * range ||
                HasComp<ActorComponent>(mob) || HasComp<RecruitedFollowerComponent>(mob) ||
                TryComp<MindContainerComponent>(mob, out var mind) && mind.HasMind ||
                !TryComp<MobStateComponent>(mob, out var state) || state.CurrentState != MobState.Alive ||
                !_factions.IsFactionHostile("BrotherhoodOfSteel", mob) ||
                _retaliation.TryGetPursuitTarget(mob, out _) ||
                brain.Blackboard.TryGetValue<EntityUid>("Target", out _, EntityManager) ||
                brain.Blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.FollowTarget, out _, EntityManager))
                continue;

            if (!_npc.IsAwake(mob))
                _npc.WakeNPC(mob, brain);
            var investigation = EnsureComp<ScribeBeaconInvestigationComponent>(mob);
            var board = brain.Blackboard;
            investigation.Destination = destination;
            investigation.Expires = _timing.CurTime + TimeSpan.FromSeconds(12);
            investigation.OriginalTask = brain.RootTask;
            investigation.InvestigationTask = _prototypes.Index(brain.RootTask.Task).FollowerFollow ?? "N14FollowHostileCompound";
            investigation.PreviousRange = board.ContainsKey("FollowRange") ? board.GetValue<float>("FollowRange") : null;
            investigation.PreviousCloseRange = board.ContainsKey("FollowCloseRange") ? board.GetValue<float>("FollowCloseRange") : null;
            board.SetValue(NPCBlackboard.FollowTarget, destination);
            board.SetValue("FollowRange", 1.5f);
            board.SetValue("FollowCloseRange", 1.25f);
            brain.RootTask = new HTNCompoundTask { Task = investigation.InvestigationTask };
            _htn.Replan(brain);
        }
    }

    private void OnInvestigationEnded(EntityUid uid, ScribeBeaconInvestigationComponent investigation, ComponentShutdown args)
    {
        if (TerminatingOrDeleted(uid) || !TryComp<HTNComponent>(uid, out var brain) ||
            brain.RootTask.Task != investigation.InvestigationTask ||
            !brain.Blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.FollowTarget, out var target, EntityManager) ||
            target != investigation.Destination)
            return;

        var board = brain.Blackboard;
        board.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
        if (investigation.PreviousRange is { } range)
            board.SetValue("FollowRange", range);
        else
            board.Remove<float>("FollowRange");
        if (investigation.PreviousCloseRange is { } closeRange)
            board.SetValue("FollowCloseRange", closeRange);
        else
            board.Remove<float>("FollowCloseRange");
        brain.RootTask = investigation.OriginalTask;
        _htn.Replan(brain);
    }
}
