// #Reclamation Project - hand to hand fighting (user, 2026-12-25): Catch, parry, counters, disarms, gun whips, arm bars,
// leg sweeps, pins and reversals. The Director gets all of it from their muscles (advanced muscle enhancer), a weaker
// version comes from the advanced combat reflexes augment. The rules are in CloseCombatSystem (server).
using Content.Shared._Shitmed.Targeting;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.CloseCombat;

/// <summary>How good someone is at it. The best source they have counts.</summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class CloseCombatSkill
{
    /// <summary>The Director's: knockdowns, close gunshots, gun whip knockdowns, pressure points, wall slams, reversals, pins...</summary>
    [DataField] public bool Master;

    /// <summary>Has the Catch button.</summary>
    [DataField] public bool Catch = true;

    /// <summary>Has the Grapple button.</summary>
    [DataField] public bool Grapple = true;

    /// <summary>Can take guns, not only melee weapons and other things.</summary>
    [DataField] public bool DisarmGuns = true;

    /// <summary>How long a disarm takes. 0 = at once.</summary>
    [DataField] public TimeSpan DisarmTime;

    /// <summary>Stamina one catch costs.</summary>
    [DataField] public float CatchCost = 40f;

    /// <summary>Time between two catches.</summary>
    [DataField] public TimeSpan CatchGap = TimeSpan.FromSeconds(3);

    /// <summary>After a catch, how long you have to press Grapple for the limb to snap at once.</summary>
    [DataField] public TimeSpan SnapWindow = TimeSpan.FromSeconds(0.3);

    /// <summary>Stamina one disarm costs.</summary>
    [DataField] public float DisarmCost = 30f;

    /// <summary>Momentum: stamina every hit you land gives back.</summary>
    [DataField] public float HitStamina;

    /// <summary>Swing speed with a melee weapon in hand.</summary>
    [DataField] public float WeaponRate = 1f;
}

/// <summary>On an augment: gives the body this skill while the augment works.</summary>
[RegisterComponent]
public sealed partial class CyberCloseCombatComponent : Component
{
    [DataField] public CloseCombatSkill Skill = new();
}

/// <summary>On a body that just knows it, without an augment (Coursers).</summary>
[RegisterComponent]
public sealed partial class InnateCloseCombatComponent : Component
{
    [DataField] public CloseCombatSkill Skill = new();
}

/// <summary>On a body that can fight like this right now.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CloseCombatComponent : Component
{
    [DataField, AutoNetworkedField] public CloseCombatSkill Skill = new();

    /// <summary>Catch is switched on: hands behind the back, catching hits by itself.</summary>
    [DataField, AutoNetworkedField] public bool Catching;

    /// <summary>The gun you just took: right-click whips them with it until <see cref="WhipUntil"/>.</summary>
    [DataField, AutoNetworkedField] public EntityUid? WhipGun;
    [DataField, AutoNetworkedField] public TimeSpan WhipUntil;

    [DataField] public EntityUid? CatchAction;
    [DataField] public EntityUid? GrappleAction;
    [DataField] public GrappleMove Shown = GrappleMove.None;

    [DataField] public TimeSpan NextCatch;
    [DataField] public TimeSpan NextUpdate;

    /// <summary>The bullets of one shot (a shotgun blast) are one catch.</summary>
    [DataField] public EntityUid? LastShooter;
    [DataField] public TimeSpan LastShot;

    /// <summary>Who you just caught, and until when you can counter or grapple them.</summary>
    [DataField] public EntityUid? Opening;
    [DataField] public TimeSpan OpeningStart;
    [DataField] public TimeSpan OpeningEnd;

    /// <summary>What the swing being worked out right now is.</summary>
    [DataField] public bool SwingIsCounter;
    [DataField] public bool SwingIsFinisher;

    /// <summary>Punches in a row on the same person.</summary>
    [DataField] public EntityUid? ComboTarget;
    [DataField] public int ComboCount;
    [DataField] public TimeSpan ComboEnd;

    /// <summary>How often you parried each weapon: the third time it snaps.</summary>
    [DataField] public Dictionary<EntityUid, int> Parries = new();

    [DataField] public TimeSpan NextPressurePoint;

    /// <summary>Who you're pinning to the ground.</summary>
    [DataField] public EntityUid? Pinning;

    /// <summary>Stare down: who you're facing and since when; people who already got the message.</summary>
    [DataField] public EntityUid? StaringAt;
    [DataField] public TimeSpan StareStart;
    [DataField] public Dictionary<EntityUid, TimeSpan> Stared = new();
}

/// <summary>What the Grapple button does if you press it now.</summary>
public enum GrappleMove : byte
{
    None,
    Reversal,
    CounterArmBar,
    CounterLegSweep,
    ArmBar,
    LegSweep,
    ChokeOut,
    ThrowDown,
    Pin,
    PinRelease,
    Hold,
}

/// <summary>Pinned to the ground by someone. Trying to move is struggling free.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GroundPinnedComponent : Component
{
    [DataField, AutoNetworkedField] public EntityUid By;
    [DataField] public TimeSpan NextRefresh;
}

/// <summary>On someone pinning another person down: they can't walk either.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GroundPinningComponent : Component;

/// <summary>Pressure point: a numb arm, its hand can't hold anything until then.</summary>
[RegisterComponent]
public sealed partial class NumbArmsComponent : Component
{
    [DataField] public Dictionary<EntityUid, TimeSpan> Blocks = new();
}

/// <summary>A held person thrown into someone else: whoever they reach goes down with them.</summary>
[RegisterComponent]
public sealed partial class ThrownIntoComponent : Component
{
    [DataField] public EntityUid Target;
    [DataField] public EntityUid Thrower;
    [DataField] public TimeSpan End;
}

/// <summary>A melee weapon someone with the skill threw: it sticks in who it hits. Goes back to normal afterwards.</summary>
[RegisterComponent]
public sealed partial class StickingThrowComponent : Component
{
    [DataField] public TimeSpan CheckAt;
}

/// <summary>Weapons a third parry can't snap (super sledges).</summary>
[RegisterComponent]
public sealed partial class ParryProofComponent : Component;

public sealed partial class CloseCombatCatchToggleEvent : Content.Shared.Actions.InstantActionEvent;

public sealed partial class CloseCombatGrappleEvent : Content.Shared.Actions.InstantActionEvent;

/// <summary>A slow disarm (muscle booster) is done.</summary>
[Serializable, NetSerializable]
public sealed partial class CloseCombatDisarmDoAfterEvent : Content.Shared.DoAfter.SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class GroundPinEscapeDoAfterEvent : Content.Shared.DoAfter.SimpleDoAfterEvent;

/// <summary>Raised on someone about to be hit by a melee attack that reaches them. Caught = it does nothing.</summary>
[ByRefEvent]
public record struct MeleeCatchAttemptEvent(EntityUid Attacker, EntityUid Weapon, bool Caught = false);

/// <summary>Raised on the attacker for each target, just before the damage.</summary>
[ByRefEvent]
public record struct MeleeStrikeEvent(EntityUid Target, EntityUid Weapon, bool Heavy, float Multiplier = 1f);

/// <summary>Raised on the attacker for each target that really took damage.</summary>
[ByRefEvent]
public readonly record struct MeleeStruckEvent(EntityUid Target, EntityUid Weapon, bool Heavy);

/// <summary>Raised on someone right-clicking a person with empty hands (or the gun they just took), before the normal shove.</summary>
[ByRefEvent]
public record struct CloseCombatRightClickEvent(EntityUid Target, bool InReach, bool Handled = false);
