// #Reclamation Project - augments: stats that must be predicted (speed, melee, damage slowdown).
using Content.Shared.Damage;
using Content.Shared.Interaction.Events;
using Content.Shared.Projectiles;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared._ReclamationProject.Cyberware;

public abstract class SharedCyberwareSystem : EntitySystem
{
    [Dependency] protected readonly MovementSpeedModifierSystem Movement = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberBodyComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<CyberBodyComponent, ModifySlowOnDamageSpeedEvent>(OnSlowOnDamage);
        // #Reclamation Project - the damage event is raised on the weapon and on the attacker, never broadcast,
        // so the old broadcast handler never ran and the Muscle Booster did nothing. Listen on the attacker.
        SubscribeLocalEvent<CyberBodyComponent, GetMeleeDamageEvent>(OnGetMeleeDamage);
        SubscribeLocalEvent<CyberBodyComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<CyberHostageComponent, AttackAttemptEvent>(OnHostageAttack);
        SubscribeLocalEvent<ProjectilePreventCollideEvent>(OnProjectileCollide);
    }

    // Human shield: the person you hold can't hit you.
    private void OnHostageAttack(Entity<CyberHostageComponent> ent, ref AttackAttemptEvent args)
    {
        if (args.Target == ent.Comp.Holder)
            args.Cancel();
    }

    // Human shield: your own bullets pass over their shoulder.
    private void OnProjectileCollide(ref ProjectilePreventCollideEvent args)
    {
        if (args.Cancelled || args.Projectile.Comp.Shooter is not { } shooter)
            return;

        if (TryComp<CyberHostageComponent>(args.OtherEntity, out var hostage) && hostage.Holder == shooter)
            args.Cancelled = true;
    }

    private void OnState(Entity<CyberBodyComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Movement.RefreshMovementSpeedModifiers(ent);
    }

    private void OnRefreshSpeed(Entity<CyberBodyComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (Math.Abs(ent.Comp.SpeedMultiplier - 1f) > 0.001f)
            args.ModifySpeed(ent.Comp.SpeedMultiplier, ent.Comp.SpeedMultiplier);
    }

    private void OnSlowOnDamage(Entity<CyberBodyComponent> ent, ref ModifySlowOnDamageSpeedEvent args)
    {
        // Speed is e.g. 0.7 (30% slowdown). Shrink only the slowdown part.
        args.Speed = 1f - (1f - args.Speed) * ent.Comp.DamageSlowdownMultiplier;
    }

    private void OnGetMeleeDamage(Entity<CyberBodyComponent> ent, ref GetMeleeDamageEvent args)
    {
        if (args.User != ent.Owner)
            return;

        var multiplier = ent.Comp.MeleeMultiplier;
        if (args.Weapon == ent.Owner)
            multiplier *= ent.Comp.UnarmedMultiplier; // bare fists: the Muscle Booster's extra punch bonus

        if (Math.Abs(multiplier - 1f) < 0.001f)
            return;

        args.Damage *= multiplier;
    }

    /// <summary>Multiply how fast this body gets hungry (Cyber Stomach).</summary>
    public void MultiplyHunger(EntityUid body, float factor)
    {
        if (!TryComp<HungerComponent>(body, out var hunger))
            return;

        hunger.BaseDecayRate *= factor;
        hunger.ActualDecayRate *= factor;
        Dirty(body, hunger);
    }
}
