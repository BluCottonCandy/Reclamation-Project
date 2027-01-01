using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Institute.Tech;

/// <summary>
/// #Reclamation Project - Institute technology (user, 2026-12-21). Anyone who isn't Institute (an Institute race, or in
/// the Institute faction) sees it as "???", is told they have no idea what it is, and can't use it: no shooting,
/// swinging, using, activating or wearing it. Augments never get this.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class InstituteTechComponent : Component;
