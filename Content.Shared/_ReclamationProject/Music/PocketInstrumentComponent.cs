using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Music;

/// <summary>
/// #Reclamation Project - this instrument plays from a pocket as well as from the hand (user, 2026-12-28). It still
/// has to be on you: in a hand or in a slot you are wearing, never from a bag or off the floor.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class PocketInstrumentComponent : Component;
