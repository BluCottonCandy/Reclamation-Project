using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.Magic;

// #Reclamation Project - lightning spells: Chain Lightning, Lightning Stream, Ball Lightning, Static Field, Overcharge.

/// <summary>Chain Lightning: a bolt that jumps from the target to people near them, weaker each jump.</summary>
public sealed partial class MagicChainLightningEvent : EntityTargetActionEvent
{
    /// <summary>Shock damage on each person in turn (first target, then each jump).</summary>
    [DataField] public List<float> Damage = new() { 14f, 9f, 6f };
    /// <summary>How far a jump can reach from the last person hit.</summary>
    [DataField] public float JumpRange = 4f;
}

/// <summary>Lightning Stream: a channelled stream to one target; small shocks while it holds.</summary>
public sealed partial class MagicLightningStreamEvent : EntityTargetActionEvent
{
    [DataField] public float Damage = 3f;
    [DataField] public float Tick = 0.5f;
    [DataField] public float Duration = 4f;
    [DataField] public float ManaPerSecond = 4f;
    [DataField] public float Range = 6f;
}

/// <summary>Ball Lightning: a slow crackling orb that drifts toward where you aimed, zapping people near it.</summary>
public sealed partial class MagicBallLightningEvent : WorldTargetActionEvent
{
    [DataField] public EntProtoId Ball = "MagicBallLightning";
    [DataField] public float Speed = 2f;
}

/// <summary>Static Field: a crackling ring that follows you and zaps anyone who comes close.</summary>
public sealed partial class MagicStaticFieldEvent : InstantActionEvent
{
    [DataField] public EntProtoId Field = "MagicStaticField";
}

/// <summary>Overcharge: faster, shocking fists and weapons, and your next lightning spell is Empowered.</summary>
public sealed partial class MagicOverchargeEvent : InstantActionEvent
{
    [DataField] public float Seconds = 20f;
    [DataField] public float SpeedModifier = 1.2f;
    [DataField] public float MeleeShock = 4f;
}

/// <summary>Someone under Overcharge.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MagicOverchargedComponent : Component
{
    [DataField, AutoNetworkedField] public float SpeedModifier = 1.2f;
    [DataField, AutoNetworkedField] public float MeleeShock = 4f;
    /// <summary>The next lightning spell they cast is Empowered (used up when it is cast).</summary>
    [DataField] public bool EmpowerReady = true;
    [ViewVariables] public TimeSpan End;
    [ViewVariables] public EntityUid? Aura;
}

/// <summary>The shared half of Overcharge: faster walking and shocking melee hits (predicted).</summary>
public sealed class MagicOverchargeSharedSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MagicOverchargedComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<MagicOverchargedComponent, GetMeleeDamageEvent>(OnMelee);
    }

    private void OnSpeed(Entity<MagicOverchargedComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedModifier, ent.Comp.SpeedModifier);
    }

    /// <summary>Raised on the attacker too when they use a weapon, so fists and weapons both get the shock once.</summary>
    private void OnMelee(Entity<MagicOverchargedComponent> ent, ref GetMeleeDamageEvent args)
    {
        if (args.User != ent.Owner || ent.Comp.MeleeShock <= 0f)
            return;
        var shock = new DamageSpecifier();
        shock.DamageDict["Shock"] = Content.Shared.FixedPoint.FixedPoint2.New(ent.Comp.MeleeShock);
        args.Damage += shock;
    }
}
