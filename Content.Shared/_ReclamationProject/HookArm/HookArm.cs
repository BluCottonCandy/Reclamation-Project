// #Reclamation Project - a hook on a line that grabs people, like the hunter's harpoon but built in (user, 2026-12-25).
// The Director just has it (a power, no augment). Anyone else gets a weaker one from the advanced hook arm.
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.HookArm;

[RegisterComponent]
public sealed partial class HookArmComponent : Component
{
    [DataField] public EntProtoId ActionProto = "RPActionHookArm";
    [DataField] public EntProtoId HookProto = "RPHookArmHook";
    [DataField] public EntProtoId StakeProto = "CryptidLineStake";
    [DataField] public EntityUid? Action;

    [DataField] public float Range = 5f;
    [DataField] public TimeSpan Recharge = TimeSpan.FromSeconds(30);

    /// <summary>Tiles a second.</summary>
    [DataField] public float ReelSpeed = 4f;

    /// <summary>Whoever arrives is already held (the Director's).</summary>
    [DataField] public bool HoldOnArrival;

    [DataField] public SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/harpoon.ogg");

    /// <summary>The hook that's out right now.</summary>
    [DataField] public EntityUid? Hook;
}

/// <summary>The hook, stuck in someone.</summary>
[RegisterComponent]
public sealed partial class HookArmLineComponent : Component
{
    [DataField] public EntityUid Shooter;
    [DataField] public EntityUid Victim;
    [DataField] public EntityUid? Stake;
    [DataField] public bool Reeling = true;
    [DataField] public float Length;
    [DataField] public TimeSpan End;
}

/// <summary>On the person the hook is stuck in.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HookedComponent : Component
{
    [DataField] public EntityUid Hook;
}

public sealed partial class HookArmActionEvent : EntityWorldTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class HookPullOutDoAfterEvent : SimpleDoAfterEvent;
