using Content.Server.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;
using Content.Server.NPC.Systems;
using Content.Server.Stack;
using Content.Server.Weather;
using Content.Shared.Damage;
using Content.Shared.Mind.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Physics.Events;
using Robust.Shared.Prototypes;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.ScribeResearch;

[Flags]
public enum FieldSentryFaction : byte
{
    None = 0,
    Brotherhood = 1,
    Minutemen = 2,
}

[RegisterComponent]
public sealed partial class ScribeFieldTurretComponent : Component
{
    [DataField] public bool Spent;
    [DataField] public bool TrackAssailants = true;
    [DataField] public FieldSentryFaction Defends;
    public Dictionary<EntityUid, TimeSpan>? WitnessedAttacks;
}

// The round retains its identification even after the sentry folds or fires its last shot.
[RegisterComponent]
public sealed partial class FieldSentryRoundComponent : Component
{
    [DataField] public FieldSentryFaction Defends;
}

public sealed class ScribeFieldTurretSystem : EntitySystem
{
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InteractionSystem _interaction = default!;
    [Dependency] private readonly WeatherSystem _weather = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly HTNSystem _htn = default!;

    [Dependency] private readonly SharedJobSystem _jobs = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private const string DefenseTarget = "FieldSentryAssailant";
    private static readonly TimeSpan Memory = TimeSpan.FromSeconds(15);

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeFieldTurretComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<ScribeFieldTurretComponent, AmmoShotEvent>(OnFireProjectiles);
        SubscribeLocalEvent<FieldSentryRoundComponent, PreventCollideEvent>(OnRoundCollision);
        SubscribeLocalEvent<NpcFactionMemberComponent, DamageChangedEvent>(OnMemberDamaged);
        SubscribeLocalEvent<ScribeFieldTurretComponent, AttemptShootEvent>(OnAttemptShoot);
    }

    private void OnMemberDamaged(EntityUid victim, NpcFactionMemberComponent member, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == victim ||
            !HasComp<MobStateComponent>(attacker))
            return;

        var protectedFactions = GetFactions(victim, member);
        if (protectedFactions == FieldSentryFaction.None)
            return;
        protectedFactions &= ~GetFactions(attacker);
        if (protectedFactions == FieldSentryFaction.None)
            return;

        var turrets = EntityQueryEnumerator<ScribeFieldTurretComponent, HTNComponent>();
        while (turrets.MoveNext(out var uid, out var turret, out var brain))
        {
            if ((turret.Defends & protectedFactions) == 0 || !turret.TrackAssailants || turret.Spent || uid == attacker)
                continue;

            var range = brain.Blackboard.GetValueOrDefault<float>(brain.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
            if (!CanSee(uid, victim, range) || !CanSee(uid, attacker, range))
                continue;

            turret.WitnessedAttacks ??= new();
            var known = turret.WitnessedAttacks.TryGetValue(attacker, out var expires) && expires > _timing.CurTime;
            turret.WitnessedAttacks[attacker] = _timing.CurTime + Memory;
            if (known)
                continue;

            brain.CheckServices = true;
            if (!_npc.IsAwake(uid))
                _npc.WakeNPC(uid, brain);
            _htn.Replan(brain);
        }
    }

    public bool IsAlly(EntityUid target, FieldSentryFaction faction) => (GetFactions(target) & faction) != 0;

    private FieldSentryFaction GetFactions(EntityUid target, NpcFactionMemberComponent? member = null)
    {
        var factions = TryComp<ScribeFieldTurretComponent>(target, out var sentry) ? sentry.Defends : FieldSentryFaction.None;
        if (Resolve(target, ref member, false))
        {
            if (_factions.IsMember((target, member), "BrotherhoodOfSteel"))
                factions |= FieldSentryFaction.Brotherhood;
            if (_factions.IsMember((target, member), "Minutemen"))
                factions |= FieldSentryFaction.Minutemen;
        }

        if (!TryComp<MindContainerComponent>(target, out var mind) || !_jobs.MindTryGetJob(mind.Mind, out _, out var job))
            return factions;

        if (_prototypes.Index<DepartmentPrototype>("BrotherhoodOfSteel").Roles.Contains(job.ID) ||
            _prototypes.Index<DepartmentPrototype>("BrotherhoodOfSteelLancers").Roles.Contains(job.ID))
            factions |= FieldSentryFaction.Brotherhood;
        if (_prototypes.Index<DepartmentPrototype>("Minutemen").Roles.Contains(job.ID))
            factions |= FieldSentryFaction.Minutemen;
        return factions;
    }

    private void OnFireProjectiles(EntityUid uid, ScribeFieldTurretComponent turret, AmmoShotEvent args)
    {
        if (turret.Defends == FieldSentryFaction.None)
            return;

        foreach (var projectile in args.FiredProjectiles)
            EnsureComp<FieldSentryRoundComponent>(projectile).Defends = turret.Defends;
    }

    private void OnRoundCollision(EntityUid uid, FieldSentryRoundComponent component, ref PreventCollideEvent args)
    {
        if (IsAlly(args.OtherEntity, component.Defends))
            args.Cancelled = true;
    }

    private bool CanSee(EntityUid turret, EntityUid target, float range) =>
        _interaction.InRangeUnobstructed(turret, target, range) && _weather.CanSeeThroughWeather(turret, target);

    public void AddWitnessedAttackers(EntityUid uid, HashSet<EntityUid> candidates)
    {
        if (!TryComp<ScribeFieldTurretComponent>(uid, out var turret) || !turret.TrackAssailants || turret.WitnessedAttacks is not { } attacks)
            return;

        foreach (var (attacker, expires) in attacks)
        {
            if (_timing.CurTime >= expires || Deleted(attacker) || IsAlly(attacker, turret.Defends))
                attacks.Remove(attacker);
            else
                candidates.Add(attacker);
        }
    }

    private void OnAttemptShoot(Entity<ScribeFieldTurretComponent> turret, ref AttemptShootEvent args)
    {
        // A running gun plan can outlive its last target query. Check again before spending a round.
        if (turret.Comp.Defends == FieldSentryFaction.None || !TryComp<HTNComponent>(turret, out var brain) ||
            !TryComp<NPCRangedCombatComponent>(turret, out var combat))
            return;

        if (!IsAlly(combat.Target, turret.Comp.Defends))
        {
            if (brain.Plan?.CurrentOperator is not GunOperator { TargetKey: DefenseTarget })
                return;

            var range = brain.Blackboard.GetValueOrDefault<float>(brain.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
            if (turret.Comp.WitnessedAttacks != null &&
                turret.Comp.WitnessedAttacks.TryGetValue(combat.Target, out var expires) && _timing.CurTime < expires &&
                CanSee(turret.Owner, combat.Target, range))
                return;
        }

        args.Cancelled = true;
        combat.Status = CombatStatus.TargetUnreachable;
        brain.CheckServices = true;
        _htn.Replan(brain);
    }

    private void OnShot(Entity<ScribeFieldTurretComponent> turret, ref GunShotEvent args)
    {
        if (turret.Comp.Spent || !TryComp<BasicEntityAmmoProviderComponent>(turret, out var ammo) || ammo.Count != 0)
            return;

        turret.Comp.Spent = true;
        var position = Transform(turret).Coordinates;
        _stacks.SpawnMultiple("N14Scrap1", 5, position);
        _stacks.SpawnMultiple("N14ScrapSteel1", 10, position);
        QueueDel(turret);
    }
}
