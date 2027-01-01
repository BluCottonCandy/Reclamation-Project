// #Reclamation Project - relay step, threat sense, command voice, mind read and shock skin (user, 2026-12-25).
// Who has what: Director = all of it but shock skin (species file). Coursers and Gen 3 Synths/Division Heads/SRB Handlers
// have weaker ones (species and job files). Threat sense (buzz only) and shock skin also come as augments.
using System.Numerics;
using Content.Server._ReclamationProject.Institute.Relay;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Roles.Jobs;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._ReclamationProject.HookArm;
using Content.Shared._ReclamationProject.Institute.Courser;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared._ReclamationProject.CloseCombat;
using Content.Shared._ReclamationProject.Powers;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle;
using Content.Shared.Chat;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Electrocution;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.Audio;
using Robust.Server.Containers;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Powers;

public sealed class PowersSystem : EntitySystem
{
    /// <summary>How close to straight at you a gun has to point, in degrees. Up close your whole body counts.</summary>
    public const float AimCone = 6f;
    public const float BodyWidth = 0.6f;
    /// <summary>Their game says where the gun points at least every second. Older than this = go by the way they face.</summary>
    private static readonly TimeSpan AimFresh = TimeSpan.FromSeconds(2.5);
    private const float SenseTime = 0.2f;

    private static readonly InstituteRelayEyeComponent RelayDefaults = new();
    private static readonly SoundSpecifier BuzzSound = new SoundPathSpecifier("/Audio/Machines/buzz-two.ogg", AudioParams.Default.WithVolume(-6f));
    private static readonly SoundSpecifier ShockSound = new SoundCollectionSpecifier("sparks");

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly ContainerSystem _containers = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly JobSystem _jobs = default!;
    [Dependency] private readonly MindSystem _minds = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private float _senseWait;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RelayStepComponent, MapInitEvent>((uid, comp, _) => _actions.AddAction(uid, ref comp.Action, comp.ActionProto));
        SubscribeLocalEvent<RelayStepComponent, ComponentShutdown>((uid, comp, _) => RemoveAction(uid, comp.Action));
        SubscribeLocalEvent<RelayStepComponent, RelayStepActionEvent>(OnRelayStep);
        SubscribeLocalEvent<CommandVoiceComponent, MapInitEvent>((uid, comp, _) => _actions.AddAction(uid, ref comp.Action, comp.ActionProto));
        SubscribeLocalEvent<CommandVoiceComponent, ComponentShutdown>((uid, comp, _) => RemoveAction(uid, comp.Action));
        SubscribeLocalEvent<CommandVoiceComponent, CommandVoiceActionEvent>(OnCommandVoice);
        SubscribeLocalEvent<CommandedComponent, DamageModifyEvent>(OnCommandedDamage);
        SubscribeLocalEvent<MindReadComponent, GetVerbsEvent<InnateVerb>>(OnMindReadVerb);
        SubscribeLocalEvent<MindReadComponent, MindReadDoAfterEvent>(OnMindRead);
        SubscribeLocalEvent<ShockSkinComponent, AttackedEvent>(OnShockSkinHit);
        SubscribeLocalEvent<ShockSkinComponent, PullStartedMessage>(OnShockSkinGrabbed);
        SubscribeLocalEvent<ThreatSenseComponent, ComponentShutdown>(OnThreatSenseShutdown);
        SubscribeNetworkEvent<GunAimEvent>(OnGunAim);
    }

    private void RemoveAction(EntityUid uid, EntityUid? action)
    {
        if (!TerminatingOrDeleted(uid))
            _actions.RemoveAction(uid, action);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var commanded = EntityQueryEnumerator<CommandedComponent>();
        while (commanded.MoveNext(out var uid, out var comp))
        {
            if (_timing.CurTime >= comp.End)
                RemCompDeferred<CommandedComponent>(uid);
        }

        _senseWait += frameTime;
        if (_senseWait < SenseTime)
            return;
        _senseWait = 0f;
        var sensing = EntityQueryEnumerator<ThreatSenseComponent, ActorComponent>();
        while (sensing.MoveNext(out var uid, out var comp, out var actor))
            Sense((uid, comp), actor.PlayerSession);
    }

    #region Relay step

    private void OnRelayStep(Entity<RelayStepComponent> ent, ref RelayStepActionEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !TryRelayStep(ent, args.Target))
            return;
        args.Handled = true;
        _actions.SetCooldown(ent.Comp.Action, ent.Comp.Recharge);
    }

    public bool TryRelayStep(Entity<RelayStepComponent> ent, Robust.Shared.Map.EntityCoordinates target)
    {
        if (!_blocker.CanInteract(ent, null) || _containers.IsEntityInContainer(ent) || _buckle.IsBuckled(ent)
            || HasComp<CyberHostageComponent>(ent) || HasComp<GroundPinnedComponent>(ent) || HasComp<HookedComponent>(ent)
            || HasComp<InstituteRelayRiderComponent>(ent))
        {
            _popup.PopupEntity(Loc.GetString("relay-step-held"), ent, ent);
            return false;
        }

        var from = _transform.GetMapCoordinates(ent);
        var to = _transform.ToMapCoordinates(target);
        if (from.MapId != to.MapId || (from.Position - to.Position).Length() > ent.Comp.Range + 0.5f)
        {
            _popup.PopupEntity(Loc.GetString("relay-step-too-far"), ent, ent);
            return false;
        }

        // Somewhere you can see, with a floor and nothing standing on it. Glass and people don't stop it.
        if (!target.TryGetTileRef(out var tile, EntityManager) || tile.Value.Tile.IsEmpty
            || _turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask)
            || !_interaction.InRangeUnobstructed(ent, to, ent.Comp.Range + 1f, CollisionGroup.Opaque, HasComp<MobStateComponent>))
        {
            _popup.PopupEntity(Loc.GetString("relay-step-blocked"), ent, ent);
            return false;
        }

        // Alone: whoever you hold stays behind, and whoever holds you is left with nothing.
        if (TryComp<PullerComponent>(ent, out var puller) && puller.Pulling is { } pulled)
            _pulling.TryStopPull(pulled);
        if (TryComp<PullableComponent>(ent, out var pullable) && pullable.Puller != null)
            _pulling.TryStopPull(ent, pullable);

        _audio.PlayPvs(RelayDefaults.OutSound, Transform(ent).Coordinates);
        Spawn(RelayDefaults.OutEffect, from);
        _transform.SetCoordinates(ent, target);
        _transform.AttachToGridOrMap(ent);
        Spawn(RelayDefaults.InEffect, _transform.GetMapCoordinates(ent));
        _audio.PlayPvs(RelayDefaults.InSound, ent);
        _adminLog.Add(LogType.Teleport, LogImpact.Low, $"{ToPrettyString(ent):user} relay stepped from {from} to {to}");
        return true;
    }

    #endregion

    #region Threat sense

    private void Sense(Entity<ThreatSenseComponent> ent, ICommonSession player)
    {
        var from = new List<Vector2>();
        if (_mobState.IsAlive(ent))
        {
            foreach (var aimer in AimingAt(ent, ent.Comp.Range))
                from.Add(_transform.GetWorldPosition(aimer));
        }

        if (ent.Comp.Arrows)
        {
            if (from.Count > 0 || ent.Comp.Showing)
                RaiseNetworkEvent(new ThreatSenseArrowsEvent(Transform(ent).MapID, from), player);
            ent.Comp.Showing = from.Count > 0;
        }
        else if (from.Count > 0 && _timing.CurTime >= ent.Comp.NextBuzz)
        {
            ent.Comp.NextBuzz = _timing.CurTime + ent.Comp.BuzzGap;
            _popup.PopupEntity(Loc.GetString("threat-sense-buzz"), ent, ent, PopupType.MediumCaution);
            _audio.PlayEntity(BuzzSound, player, ent);
        }
    }

    private void OnThreatSenseShutdown(Entity<ThreatSenseComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Showing && TryComp<ActorComponent>(ent, out var actor))
            RaiseNetworkEvent(new ThreatSenseArrowsEvent(Transform(ent).MapID, new()), actor.PlayerSession);
    }

    private void OnGunAim(GunAimEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } uid || !double.IsFinite(ev.Angle.Theta))
            return;
        var aim = EnsureComp<GunAimComponent>(uid);
        aim.Angle = ev.Angle;
        aim.At = _timing.CurTime;
    }

    /// <summary>Is this person's gun pointed this way. NPCs turn their body to aim, players' bodies only face 4 ways.</summary>
    private bool PointsAlong(EntityUid uid, TransformComponent xform, Vector2 toTarget)
    {
        var want = toTarget.ToWorldAngle();
        var cone = Math.Max(AimCone, MathHelper.RadiansToDegrees(Math.Atan2(BodyWidth, toTarget.Length())));
        if (TryComp<GunAimComponent>(uid, out var aim) && _timing.CurTime - aim.At < AimFresh)
            return Math.Abs(Angle.ShortestDistance(aim.Angle, want).Degrees) <= cone;
        if (HasComp<ActorComponent>(uid))
            cone = 45;
        return Math.Abs(Angle.ShortestDistance(_transform.GetWorldRotation(xform), want).Degrees) <= cone;
    }

    /// <summary>Everyone in combat mode with a gun in their active hand pointed at this person, with nothing solid between.</summary>
    public List<EntityUid> AimingAt(EntityUid target, float range)
    {
        var found = new List<EntityUid>();
        var at = _transform.GetMapCoordinates(target);
        var others = EntityQueryEnumerator<CombatModeComponent, MobStateComponent, TransformComponent>();
        while (others.MoveNext(out var uid, out var combat, out var state, out var xform))
        {
            if (uid == target || !combat.IsInCombatMode || xform.MapID != at.MapId || !_mobState.IsAlive(uid, state))
                continue;
            var toMe = at.Position - _transform.GetWorldPosition(xform);
            if (toMe.Length() > range || toMe.LengthSquared() < 0.01f
                || !_hands.TryGetActiveItem(uid, out var held) || !HasComp<GunComponent>(held)
                || !PointsAlong(uid, xform, toMe)
                || !_interaction.InRangeUnobstructed(uid, target, range + 1f, CollisionGroup.Opaque, HasComp<MobStateComponent>))
                continue;
            found.Add(uid);
        }
        return found;
    }

    #endregion

    #region Command voice

    private void OnCommandVoice(Entity<CommandVoiceComponent> ent, ref CommandVoiceActionEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_mobState.IsAlive(ent))
            return;

        var count = Command(ent);
        if (count == 0)
        {
            _popup.PopupEntity(Loc.GetString("command-voice-nobody"), ent, ent);
            return;
        }
        args.Handled = true;
        _actions.SetCooldown(ent.Comp.Action, ent.Comp.Recharge);
        _popup.PopupEntity(Loc.GetString("command-voice-user", ("count", count)), ent, ent, PopupType.Medium);
        _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(ent):user} used command voice on {count} synths");
    }

    /// <summary>Speeds up every living synth in range that isn't you. A stronger command that's still running stays.</summary>
    public int Command(Entity<CommandVoiceComponent> ent)
    {
        var count = 0;
        var synths = EntityQueryEnumerator<CourserSynthComponent, TransformComponent>();
        while (synths.MoveNext(out var uid, out _, out var xform))
        {
            if (uid == ent.Owner || !_mobState.IsAlive(uid) || !_transform.InRange(xform.Coordinates, Transform(ent).Coordinates, ent.Comp.Range))
                continue;

            count++;
            _popup.PopupEntity(Loc.GetString("command-voice-synth"), uid, uid, PopupType.Medium);
            var had = TryComp<CommandedComponent>(uid, out var comp);
            if (had && comp!.Speed > ent.Comp.Speed)
                continue;

            comp ??= AddComp<CommandedComponent>(uid);
            comp.Speed = ent.Comp.Speed;
            comp.DamageTaken = ent.Comp.DamageTaken;
            comp.End = _timing.CurTime + ent.Comp.Duration;
            Dirty(uid, comp);
            _movement.RefreshMovementSpeedModifiers(uid);
        }
        return count;
    }

    private void OnCommandedDamage(Entity<CommandedComponent> ent, ref DamageModifyEvent args)
    {
        var damage = new DamageSpecifier(args.Damage);
        foreach (var (type, amount) in args.Damage.DamageDict)
        {
            if (amount > 0)
                damage.DamageDict[type] = amount * ent.Comp.DamageTaken;
        }
        args.Damage = damage;
    }

    #endregion

    #region Mind read

    private void OnMindReadVerb(Entity<MindReadComponent> ent, ref GetVerbsEvent<InnateVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.User == args.Target || !CanRead(args.Target))
            return;

        var target = args.Target;
        args.Verbs.Add(new InnateVerb
        {
            Text = Loc.GetString("mind-read-verb"),
            Icon = new SpriteSpecifier.Rsi(new ResPath("_ReclamationProject/Magic/spells.rsi"), "read_mind"),
            Act = () => StartRead(ent, target),
        });
    }

    /// <summary>Knocked out but not dead: asleep, drugged or in crit.</summary>
    public bool CanRead(EntityUid target)
        => HasComp<HumanoidAppearanceComponent>(target) && !_mobState.IsDead(target)
           && (_mobState.IsCritical(target) || HasComp<SleepingComponent>(target));

    public void StartRead(Entity<MindReadComponent> ent, EntityUid target)
    {
        var doAfter = new DoAfterArgs(EntityManager, ent, ent.Comp.Time, new MindReadDoAfterEvent(), ent, target)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };
        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("mind-read-start", ("target", Identity.Entity(target, EntityManager))), ent, ent);
    }

    private void OnMindRead(Entity<MindReadComponent> ent, ref MindReadDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target || !CanRead(target))
            return;
        args.Handled = true;

        var text = Read(target, ent.Comp.NameOnly);
        _popup.PopupEntity(text, ent, ent, PopupType.Medium);
        if (TryComp<ActorComponent>(ent, out var actor))
            _chat.ChatMessageToOne(ChatChannel.Notifications, text, text, default, false, actor.PlayerSession.Channel);
        _adminLog.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(ent):user} read the mind of {ToPrettyString(target):target}");
    }

    /// <summary>Who they really are: masks, disguises and stolen IDs don't matter.</summary>
    public string Read(EntityUid target, bool nameOnly)
    {
        var name = Name(target);
        var job = Loc.GetString("mind-read-no-job");
        if (_minds.TryGetMind(target, out var mindId, out var mind))
        {
            name = mind.CharacterName ?? name;
            if (_jobs.MindTryGetJobName(mindId, out var jobName))
                job = jobName;
        }
        if (nameOnly)
            return Loc.GetString("mind-read-name", ("name", name));

        var factions = new List<string>();
        if (TryComp<NpcFactionMemberComponent>(target, out var member))
        {
            foreach (var faction in member.Factions)
                factions.Add(_proto.HasIndex(faction) ? Humanise(faction) : faction);
        }
        return Loc.GetString("mind-read-all", ("name", name), ("job", job),
            ("faction", factions.Count > 0 ? string.Join(", ", factions) : Loc.GetString("mind-read-no-faction")));
    }

    /// <summary>Factions have no display name: "BrotherhoodMidwest" reads as "Brotherhood Midwest".</summary>
    private static string Humanise(string id)
        => System.Text.RegularExpressions.Regex.Replace(id, "(?<=[a-z])(?=[A-Z])", " ");

    #endregion

    #region Shock skin

    private void OnShockSkinHit(Entity<ShockSkinComponent> ent, ref AttackedEvent args) => Shock(ent, args.User);

    private void OnShockSkinGrabbed(Entity<ShockSkinComponent> ent, ref PullStartedMessage args)
    {
        if (args.PulledUid == ent.Owner)
            Shock(ent, args.PullerUid);
    }

    public bool Shock(Entity<ShockSkinComponent> ent, EntityUid from)
    {
        if (from == ent.Owner || _timing.CurTime < ent.Comp.Next || !HasComp<MobStateComponent>(from) || _mobState.IsDead(ent))
            return false;

        var attempt = new ElectrocutionAttemptEvent(from, ent, 1f, SlotFlags.GLOVES);
        RaiseLocalEvent(from, attempt, true);
        if (attempt.Cancelled || attempt.SiemensCoefficient <= 0f)
            return false;

        ent.Comp.Next = _timing.CurTime + ent.Comp.Recharge;
        var damage = new DamageSpecifier { DamageDict = { ["Shock"] = FixedPoint2.New(ent.Comp.Damage * attempt.SiemensCoefficient) } };
        _damage.TryChangeDamage(from, damage, origin: ent);
        Spawn("EffectSparks", Transform(from).Coordinates);
        _audio.PlayPvs(ShockSound, ent);
        if (ent.Comp.Slow > TimeSpan.Zero)
            _stun.TrySlowdown(from, ent.Comp.Slow, true, 0.5f, 0.5f);
        _popup.PopupEntity(Loc.GetString("shock-skin-shocked", ("target", Identity.Entity(ent, EntityManager))), from, from, PopupType.MediumCaution);
        _popup.PopupEntity(Loc.GetString("shock-skin-user", ("target", Identity.Entity(from, EntityManager))), ent, ent);

        // Nothing makes a Director let go.
        if (ent.Comp.LetGo && !HasComp<DirectorMusclesComponent>(from)
            && TryComp<PullableComponent>(ent, out var pullable) && pullable.Puller == from)
            _pulling.TryStopPull(ent, pullable);
        return true;
    }

    #endregion
}
