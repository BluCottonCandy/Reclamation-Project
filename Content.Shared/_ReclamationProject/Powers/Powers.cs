// #Reclamation Project - the Director's powers and the weaker versions other people get (user, 2026-12-25):
// relay step, threat sense, command voice and mind read. Shock skin is an augment only.
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Powers;

/// <summary>Relay step: a short relay to a spot you can see. Director 5 tiles / 15 s, Coursers 3 tiles / 45 s.</summary>
[RegisterComponent]
public sealed partial class RelayStepComponent : Component
{
    [DataField] public EntProtoId ActionProto = "RPActionRelayStep";
    [DataField] public EntityUid? Action;
    [DataField] public float Range = 5f;
    [DataField] public TimeSpan Recharge = TimeSpan.FromSeconds(15);
}

/// <summary>Threat sense: tells you when someone aims a gun at you. The Director's shows from where.</summary>
[RegisterComponent]
public sealed partial class ThreatSenseComponent : Component
{
    /// <summary>Arrows that point at whoever aims at you. Off = only a buzz.</summary>
    [DataField] public bool Arrows;
    [DataField] public float Range = 12f;
    [DataField] public TimeSpan BuzzGap = TimeSpan.FromSeconds(6);

    [DataField] public TimeSpan NextBuzz;
    /// <summary>The last message had arrows in it, so an empty one still has to go out.</summary>
    [DataField] public bool Showing;
}

/// <summary>Where someone's gun really points (their body only faces 4 ways). Kept fresh by their game while they aim.</summary>
[RegisterComponent]
public sealed partial class GunAimComponent : Component
{
    [DataField] public Angle Angle;
    [DataField] public TimeSpan At;
}

/// <summary>A player with a gun up tells the server which way it points.</summary>
[Serializable, NetSerializable]
public sealed class GunAimEvent(Angle angle) : EntityEventArgs
{
    public Angle Angle = angle;
}

/// <summary>Where the people aiming at you are. Sent to that one player.</summary>
[Serializable, NetSerializable]
public sealed class ThreatSenseArrowsEvent(MapId map, List<System.Numerics.Vector2> from) : EntityEventArgs
{
    public MapId Map = map;
    public List<System.Numerics.Vector2> From = from;
}

/// <summary>Command voice: synths near you move faster and take less damage for a while.</summary>
[RegisterComponent]
public sealed partial class CommandVoiceComponent : Component
{
    [DataField] public EntProtoId ActionProto = "RPActionCommandVoice";
    [DataField] public EntityUid? Action;
    [DataField] public float Range = 8f;
    [DataField] public TimeSpan Duration = TimeSpan.FromSeconds(15);
    [DataField] public TimeSpan Recharge = TimeSpan.FromSeconds(60);
    [DataField] public float Speed = 1.2f;
    [DataField] public float DamageTaken = 0.8f;
}

/// <summary>On a synth following a command right now.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CommandedComponent : Component
{
    [DataField, AutoNetworkedField] public float Speed = 1f;
    [DataField] public float DamageTaken = 1f;
    [DataField] public TimeSpan End;
}

/// <summary>Mind read: touch someone who is knocked out to learn who they are.</summary>
[RegisterComponent]
public sealed partial class MindReadComponent : Component
{
    [DataField] public TimeSpan Time = TimeSpan.FromSeconds(3);
    /// <summary>Only their name, not their job and faction.</summary>
    [DataField] public bool NameOnly;
}

/// <summary>Shock skin: whoever hits you up close or grabs you gets a shock. Insulated gloves stop it.</summary>
[RegisterComponent]
public sealed partial class ShockSkinComponent : Component
{
    [DataField] public float Damage = 5f;
    [DataField] public TimeSpan Recharge = TimeSpan.FromSeconds(10);
    /// <summary>How long it slows them. 0 = not at all.</summary>
    [DataField] public TimeSpan Slow;
    /// <summary>Whoever has hold of you lets go.</summary>
    [DataField] public bool LetGo;
    [DataField] public TimeSpan Next;
}

public sealed partial class RelayStepActionEvent : WorldTargetActionEvent;

public sealed partial class CommandVoiceActionEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class MindReadDoAfterEvent : SimpleDoAfterEvent;

/// <summary>The speed half of command voice, on both sides so walking stays smooth.</summary>
public sealed class CommandedSpeedSystem : EntitySystem
{
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CommandedComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<CommandedComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<CommandedComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnSpeed(Entity<CommandedComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ModifySpeed(ent.Comp.Speed, ent.Comp.Speed);
    }

    private void OnState(Entity<CommandedComponent> ent, ref AfterAutoHandleStateEvent args) => _movement.RefreshMovementSpeedModifiers(ent);

    private void OnShutdown(Entity<CommandedComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            _movement.RefreshMovementSpeedModifiers(ent);
    }
}
