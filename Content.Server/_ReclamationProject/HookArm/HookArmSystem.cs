// #Reclamation Project - the hook arm (user, 2026-12-25). Press Hook, then:
//   click a person        = the hook sticks in them, and they can't get further away (walls and cover stop it);
//   while the line is out: Z (use item in hand) = start or stop reeling them in, like the hunters' harpoon;
//   Stake line = stake it at your feet, Hook and the ground = stake it that way, Hook and yourself = let go.
// They can pull the hook out themselves in 5 seconds, or someone can do it for them.
using System.Numerics;
using Content.Server._ReclamationProject.Hostage;
using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._ReclamationProject.HookArm;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.HookArm;

public sealed class HookArmSystem : EntitySystem
{
    public static readonly TimeSpan PullOutTime = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan LineTime = TimeSpan.FromSeconds(40);
    public const float StopDistance = 1f;
    public const float StakeReach = 2f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly HostageSystem _hostages = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PhysicsSystem _physics = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HookArmComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<HookArmComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<HookArmComponent, HookArmActionEvent>(OnAction);
        SubscribeLocalEvent<HookArmComponent, HookStakeActionEvent>(OnStakeButton);
        SubscribeLocalEvent<HookArmComponent, UseHandKeyEvent>(OnKey);
        SubscribeLocalEvent<HookArmLineComponent, ComponentShutdown>(OnLineShutdown);
        SubscribeLocalEvent<HookArmLineComponent, InteractHandEvent>(OnTouchHook);
        SubscribeLocalEvent<HookedComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<HookedComponent, HookPullOutDoAfterEvent>(OnPulledOut);
    }

    private void OnMapInit(Entity<HookArmComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionProto);
    }

    private void OnShutdown(Entity<HookArmComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Hook is { } hook && !TerminatingOrDeleted(hook))
            QueueDel(hook);
        if (!TerminatingOrDeleted(ent))
            _actions.RemoveAction(ent, ent.Comp.Action);
        RemoveStakeButton(ent);
    }

    private void OnAction(Entity<HookArmComponent> ent, ref HookArmActionEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;

        if (ent.Comp.Hook is { } hook && TryComp<HookArmLineComponent>(hook, out var line))
        {
            args.Handled = UseLine(ent, (hook, line), args.Entity, args.Coords);
            return;
        }

        if (args.Entity is { } target)
            args.Handled = Fire(ent, target);
    }

    public bool Fire(Entity<HookArmComponent> ent, EntityUid target)
    {
        if (target == ent.Owner || !HasComp<MobStateComponent>(target) || HasComp<HookedComponent>(target)
            || !_blocker.CanInteract(ent, null))
            return false;

        if (!_interaction.InRangeUnobstructed(ent.Owner, target, ent.Comp.Range))
        {
            _popup.PopupEntity(Loc.GetString("hook-arm-no-reach"), ent, ent);
            return false;
        }

        _audio.PlayPvs(ent.Comp.Sound, ent);
        var them = Identity.Entity(target, EntityManager);
        if (HasComp<DirectorMusclesComponent>(target) || !TryComp<PhysicsComponent>(target, out var body)
            || (body.BodyType & (BodyType.Dynamic | BodyType.KinematicController)) == 0)
        {
            _popup.PopupEntity(Loc.GetString("hook-arm-too-heavy", ("target", them)), ent, ent, PopupType.Medium);
            _actions.SetCooldown(ent.Comp.Action, ent.Comp.Recharge);
            return true;
        }

        var hook = Spawn(ent.Comp.HookProto, new EntityCoordinates(target, Vector2.Zero));
        var line = EnsureComp<HookArmLineComponent>(hook);
        line.Shooter = ent;
        line.Victim = target;
        line.Length = Distance(ent, target);
        line.End = _timing.CurTime + LineTime;
        ent.Comp.Hook = hook;
        EnsureComp<HookLineOutComponent>(ent);
        _actions.AddAction(ent, ref ent.Comp.StakeAction, ent.Comp.StakeActionProto);
        EnsureComp<HookedComponent>(target).Hook = hook;
        DrawRope(hook, ent);

        _popup.PopupEntity(Loc.GetString("hook-arm-hit-user", ("target", them)), ent, ent, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("hook-arm-hit-target", ("user", Identity.Entity(ent, EntityManager))), target, target, PopupType.LargeCaution);
        _adminLog.Add(LogType.MeleeHit, LogImpact.Medium, $"{ToPrettyString(ent):user} hooked {ToPrettyString(target):target}");
        return true;
    }

    private void DrawRope(EntityUid hook, EntityUid to)
    {
        var rope = EnsureComp<JointVisualsComponent>(hook);
        rope.Sprite = new SpriteSpecifier.Rsi(new ResPath("Objects/Weapons/Guns/Launchers/grappling_gun.rsi"), "rope");
        rope.Target = to;
        Dirty(hook, rope);
    }

    /// <summary>Z: start reeling them in, or stop.</summary>
    private void OnKey(Entity<HookArmComponent> ent, ref UseHandKeyEvent args)
    {
        if (!TryComp<HookArmLineComponent>(ent.Comp.Hook, out var line) || !_blocker.CanInteract(ent, null))
            return;

        line.Reeling = !line.Reeling;
        line.Length = Distance(ent, line.Victim);
        _popup.PopupEntity(Loc.GetString(line.Reeling ? "hook-arm-reel" : "hook-arm-stop"), ent, ent);
        if (!line.Reeling)
            _physics.SetLinearVelocity(line.Victim, Vector2.Zero); // or they'd keep sliding in
        else
            _popup.PopupEntity(Loc.GetString("hook-arm-reel-target", ("user", Identity.Entity(ent, EntityManager))), line.Victim, line.Victim, PopupType.LargeCaution);
    }

    /// <summary>Stake line: right where you stand, no clicking (user, 2026-12-26).</summary>
    private void OnStakeButton(Entity<HookArmComponent> ent, ref HookStakeActionEvent args)
    {
        if (args.Handled || !TryComp<HookArmLineComponent>(ent.Comp.Hook, out var line) || !_blocker.CanInteract(ent, null))
            return;
        args.Handled = Stake(ent, (ent.Comp.Hook!.Value, line), Transform(ent).Coordinates);
    }

    private void RemoveStakeButton(Entity<HookArmComponent> ent)
    {
        if (ent.Comp.StakeAction is not { } action)
            return;
        ent.Comp.StakeAction = null;
        if (!TerminatingOrDeleted(ent))
            _actions.RemoveAction(ent, action);
        if (!TerminatingOrDeleted(action))
            QueueDel(action);
    }

    /// <summary>Hook pressed while the line is out: click the ground to stake it, yourself to let go.</summary>
    private bool UseLine(Entity<HookArmComponent> ent, Entity<HookArmLineComponent> line, EntityUid? clicked, EntityCoordinates? where)
    {
        if (!_blocker.CanInteract(ent, null))
            return false;

        if (clicked == ent.Owner)
        {
            QueueDel(line);
            return true;
        }
        if (clicked == line.Comp.Victim || clicked == line.Owner)
        {
            _popup.PopupEntity(Loc.GetString("hook-arm-press-key"), ent, ent);
            return false;
        }
        return where is { } spot && Stake(ent, line, spot);
    }

    /// <summary>Pins your end of the line to the ground: they can't get further from it than the line allows, and you're free.</summary>
    public bool Stake(Entity<HookArmComponent> ent, Entity<HookArmLineComponent> line, EntityCoordinates spot)
    {
        if (line.Comp.Stake != null)
            return false;

        // Clicked further than you can reach: it goes in the ground that way, as far as you can reach.
        var me = _transform.GetMapCoordinates(ent);
        var there = _transform.ToMapCoordinates(spot);
        var way = there.Position - me.Position;
        if (there.MapId == me.MapId && way.Length() > StakeReach)
            spot = _transform.ToCoordinates(Transform(ent).ParentUid, me.Offset(Vector2.Normalize(way) * (StakeReach - 0.1f)));

        var ground = _transform.GetMoverCoordinates(spot);
        if (!HasComp<MapGridComponent>(ground.EntityId) || !_interaction.InRangeUnobstructed(ent.Owner, spot, StakeReach))
        {
            _popup.PopupEntity(Loc.GetString("hook-arm-stake-blocked"), ent, ent);
            return false;
        }

        var stake = Spawn(ent.Comp.StakeProto, ground);
        line.Comp.Stake = stake;
        line.Comp.Reeling = false;
        line.Comp.Length = MathF.Max(StopDistance, Distance(stake, line.Comp.Victim));
        DrawRope(line, stake);
        _popup.PopupEntity(Loc.GetString("hook-arm-staked"), ent, ent);
        LetGoOfLine(line);
        return true;
    }

    private float Distance(EntityUid a, EntityUid b)
        => (_transform.GetWorldPosition(a) - _transform.GetWorldPosition(b)).Length();

    /// <summary>The arm is free again: it starts recharging.</summary>
    private void LetGoOfLine(Entity<HookArmLineComponent> line)
    {
        if (!TryComp<HookArmComponent>(line.Comp.Shooter, out var arm) || arm.Hook != line.Owner)
            return;
        arm.Hook = null;
        RemComp<HookLineOutComponent>(line.Comp.Shooter);
        RemoveStakeButton((line.Comp.Shooter, arm));
        if (arm.Action != null && !TerminatingOrDeleted(line.Comp.Shooter))
            _actions.SetCooldown(arm.Action, arm.Recharge);
    }

    private void OnLineShutdown(Entity<HookArmLineComponent> ent, ref ComponentShutdown args)
    {
        LetGoOfLine(ent);
        if (ent.Comp.Stake is { } stake && !TerminatingOrDeleted(stake))
            QueueDel(stake);
        if (!TerminatingOrDeleted(ent.Comp.Victim))
            RemCompDeferred<HookedComponent>(ent.Comp.Victim);
    }

    #region Pulling it out

    private void OnTouchHook(Entity<HookArmLineComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || args.User == ent.Comp.Shooter)
            return;
        args.Handled = true;
        StartPullOut(args.User, ent.Comp.Victim);
    }

    private void OnVerbs(Entity<HookedComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;
        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("hook-arm-verb-pull-out"),
            Act = () => StartPullOut(user, ent),
            Priority = 3,
        });
    }

    private void StartPullOut(EntityUid user, EntityUid victim)
    {
        var doAfter = new DoAfterArgs(EntityManager, user, PullOutTime, new HookPullOutDoAfterEvent(), victim, victim)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            NeedHand = true,
            BlockDuplicate = true,
        };
        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("hook-arm-pulling-out"), victim, user);
    }

    private void OnPulledOut(Entity<HookedComponent> ent, ref HookPullOutDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("hook-arm-out"), ent, ent, PopupType.Medium);
        QueueDel(ent.Comp.Hook);
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<HookArmLineComponent>();
        while (query.MoveNext(out var hook, out var line))
        {
            var victim = line.Victim;
            var end = line.Stake ?? line.Shooter;
            if (now >= line.End || TerminatingOrDeleted(victim) || TerminatingOrDeleted(end)
                || Transform(end).MapID != Transform(victim).MapID
                || line.Stake == null && (_mobState.IsIncapacitated(line.Shooter) || !_interaction.InRangeUnobstructed(end, victim, 15f)))
            {
                QueueDel(hook);
                continue;
            }

            var center = _transform.GetWorldPosition(end);
            var delta = center - _transform.GetWorldPosition(victim);
            var distance = delta.Length();
            if (distance < 0.01f || !TryComp<PhysicsComponent>(victim, out var body))
                continue;
            var towards = delta / distance;

            if (line.Reeling && TryComp<HookArmComponent>(line.Shooter, out var arm))
            {
                if (distance <= StopDistance)
                {
                    _physics.SetLinearVelocity(victim, Vector2.Zero, body: body);
                    Arrive((line.Shooter, arm), victim);
                    QueueDel(hook);
                    continue;
                }
                // The line gets shorter at reel speed and they fly along with it. Don't shorten it from where
                // they are now: that moved them by hand on top of the flying, twice as fast (user, 2026-12-26).
                line.Length = MathF.Max(StopDistance * 0.9f, line.Length - arm.ReelSpeed * frameTime);
                _physics.SetLinearVelocity(victim, towards * arm.ReelSpeed, body: body);
            }

            // Never further away than the line is long.
            if (distance <= line.Length)
                continue;
            _transform.SetWorldPosition(victim, center - towards * line.Length);
            var outward = -Vector2.Dot(body.LinearVelocity, towards);
            if (outward > 0)
                _physics.SetLinearVelocity(victim, body.LinearVelocity + towards * outward, body: body);
        }
    }

    private void Arrive(Entity<HookArmComponent> ent, EntityUid victim)
    {
        if (!ent.Comp.HoldOnArrival || !_mobState.IsAlive(victim))
            return;
        _hostages.ForceHostage(ent, victim, CompOrNull<TargetingComponent>(ent)?.Target ?? TargetBodyPart.Torso);
    }
}
