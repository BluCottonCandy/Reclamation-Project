using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>
/// #Reclamation Project - the Director's eyes (user, 2026-12-21): while thermal is on, invisible people (Stealth Boys,
/// cloaks, stealth spells, Nightkin) show up on this player's screen, and they can examine them. With thermal off they
/// stay invisible (user, 2026-12-28).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SeeStealthComponent : Component
{
    /// <summary>How visible stealthed things are while this player's thermal sight is on (1 = fully seen).</summary>
    [DataField, AutoNetworkedField]
    public float ThermalVisibility = 1f;
}
