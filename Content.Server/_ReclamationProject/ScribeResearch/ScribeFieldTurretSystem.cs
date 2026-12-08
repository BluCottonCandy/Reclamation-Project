using Content.Server.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;
using Content.Server.NPC.Systems;
using Content.Server.Stack;
using Content.Server.Weather;
using Content.Shared.Damage;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeFieldTurretComponent : Component
{
    [DataField] public bool Spent;
    [DataField] public bool DefendsBrotherhood;
    public Dictionary<EntityUid, TimeSpan>? WitnessedAttacks;
}

public sealed class ScribeFieldTurretSystem : EntitySystem
{
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InteractionSystem _interaction = default!;
    [Dependency] private readonly WeatherSystem _weather = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly HTNSystem _htn = default!;

    private const string DefenseTarget = "FieldSentryAssailant";
    private static readonly TimeSpan Memory = TimeSpan.FromSeconds(15);

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeFieldTurretComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<NpcFactionMemberComponent, DamageChangedEvent>(OnMemberDamaged);
        SubscribeLocalEvent<ScribeFieldTurretComponent, AttemptShootEvent>(OnAttemptShoot);
    }

    private void OnMemberDamaged(EntityUid victim, NpcFactionMemberComponent member, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == victim ||
            !member.Factions.Contains("BrotherhoodOfSteel") || !HasComp<MobStateComponent>(attacker))
            return;

        // Only deployed Brotherhood sentries that see both ends of this hit become witnesses.
        var turrets = EntityQueryEnumerator<ScribeFieldTurretComponent, HTNComponent>();
        while (turrets.MoveNext(out var uid, out var turret, out var brain))
        {
            if (!turret.DefendsBrotherhood || turret.Spent || uid == attacker)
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

    private bool CanSee(EntityUid turret, EntityUid target, float range) =>
        _interaction.InRangeUnobstructed(turret, target, range) && _weather.CanSeeThroughWeather(turret, target);

    public void AddWitnessedAttackers(EntityUid uid, HashSet<EntityUid> candidates)
    {
        if (!TryComp<ScribeFieldTurretComponent>(uid, out var turret) || turret.WitnessedAttacks is not { } attacks)
            return;

        foreach (var (attacker, expires) in attacks)
        {
            if (_timing.CurTime >= expires || Deleted(attacker))
                attacks.Remove(attacker);
            else
                candidates.Add(attacker);
        }
    }

    private void OnAttemptShoot(Entity<ScribeFieldTurretComponent> turret, ref AttemptShootEvent args)
    {
        // A running gun plan can outlive its last target query. Check again before spending a round.
        if (!TryComp<HTNComponent>(turret, out var brain) ||
            brain.Plan?.CurrentOperator is not GunOperator { TargetKey: DefenseTarget } ||
            !TryComp<NPCRangedCombatComponent>(turret, out var combat))
            return;

        var range = brain.Blackboard.GetValueOrDefault<float>(brain.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
        if (turret.Comp.WitnessedAttacks != null &&
            turret.Comp.WitnessedAttacks.TryGetValue(combat.Target, out var expires) && _timing.CurTime < expires &&
            CanSee(turret.Owner, combat.Target, range))
            return;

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
