// #Reclamation Project - "quiet steps" mode for MOD suit boots.
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Clothing;

/// <summary>
/// Shoes with this component make no footstep sounds for the wearer.
/// The MOD suit boots add and remove it with their "quiet steps" toggle (ComponentToggler).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class QuietFootstepsComponent : Component;
