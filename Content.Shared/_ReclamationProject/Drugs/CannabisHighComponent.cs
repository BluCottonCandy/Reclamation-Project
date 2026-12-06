using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Drugs;

/// <summary>
/// #Reclamation Project - status effect for weed (THC). Shows the same rainbow screen as SeeingRainbows,
/// but the hallucination systems do not count it, so weed has no hallucinations, fake pain or Unstable roll.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CannabisHighComponent : Component { }
