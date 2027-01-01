// #Reclamation Project - robots and turrets, which pulse weapons hit harder.
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Weapons.Ranged;

/// <summary>
/// A robot or turret: pulse weapons do extra damage to it (see HitscanPrototype.MachineDamageMultiplier).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MachineTargetComponent : Component;
