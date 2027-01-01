// #Reclamation Project - heavy guns slow you down while firing.
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._ReclamationProject.Weapons.Ranged;

/// <summary>Slows down whoever is firing this gun, from the first shot until shortly after the last one.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(FiringSlowdownSystem))]
public sealed partial class FiringSlowdownComponent : Component
{
    /// <summary>Speed multiplier while firing, on top of the gun's normal held slowdown.</summary>
    [DataField]
    public float SpeedModifier = 0.1f;

    /// <summary>Holders with at least this much effective Strength aren't slowed.</summary>
    [DataField]
    public int IgnoreStrength = 10;

    /// <summary>How long the slowdown lasts after a shot. Longer than the gap between shots, so it doesn't flicker.</summary>
    [DataField]
    public TimeSpan Linger = TimeSpan.FromSeconds(0.5);

    /// <summary>Who is being slowed right now.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Shooter;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan EndTime;
}
