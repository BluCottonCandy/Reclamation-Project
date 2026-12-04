using Robust.Shared.GameStates;

namespace Content.Shared._N14.Radiation.Components;

/// <summary>Grants innate radiation immunity to entities without a glowing ghoul species.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class RadiationImmuneComponent : Component;
