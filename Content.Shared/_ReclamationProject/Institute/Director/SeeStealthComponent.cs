using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>
/// #Reclamation Project - the Director's eyes (user, 2026-12-21): invisible people (Stealth Boys, cloaks, stealth
/// spells, Nightkin) show up faintly on this player's screen, and they can still examine them.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SeeStealthComponent : Component
{
    /// <summary>The least visible a stealthed thing looks to this player (0 = gone, 1 = fully seen).</summary>
    [DataField, AutoNetworkedField]
    public float MinVisibility = 0.6f;

    /// <summary>How visible stealthed things are while this player's thermal sight is on (1 = fully seen).</summary>
    [DataField, AutoNetworkedField]
    public float ThermalVisibility = 1f;
}
