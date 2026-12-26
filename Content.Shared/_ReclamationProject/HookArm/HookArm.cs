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

    /// <summary>The Stake line button: only there while the hook is in someone (user, 2026-12-26).</summary>
    [DataField] public EntProtoId StakeActionProto = "RPActionHookStake";
    [DataField] public EntityUid? StakeAction;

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
    /// <summary>Only while they want it: Z starts and stops it (user, 2026-12-26).</summary>
    [DataField] public bool Reeling;
    [DataField] public float Length;
    [DataField] public TimeSpan End;
}

/// <summary>On the person the hook is stuck in.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HookedComponent : Component
{
    [DataField] public EntityUid Hook;
}

/// <summary>On whoever has a hook in someone: their "use item in hand" key (Z) reels instead.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HookLineOutComponent : Component;

/// <summary>Raised on someone pressing "use item in hand" (Z), before the item is used. Handled = the item isn't used.</summary>
[ByRefEvent]
public record struct UseHandKeyEvent(bool Handled = false);

public sealed class HookLineOutSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        // Here and not on the server only, so the client doesn't use the item either. The reeling is in HookArmSystem.
        SubscribeLocalEvent<HookLineOutComponent, UseHandKeyEvent>((EntityUid _, HookLineOutComponent _, ref UseHandKeyEvent args) => args.Handled = true);
    }
}

public sealed partial class HookArmActionEvent : EntityWorldTargetActionEvent;

public sealed partial class HookStakeActionEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class HookPullOutDoAfterEvent : SimpleDoAfterEvent;
