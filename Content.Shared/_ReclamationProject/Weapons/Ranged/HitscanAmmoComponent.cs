// #Reclamation Project - instant laser shots.
using Content.Shared.Weapons.Ranged;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.Weapons.Ranged;

/// <summary>
/// Put on a bolt prototype: guns that would shoot this bolt fire an instant beam instead. The bolt itself is only
/// spawned by things that aren't guns.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HitscanAmmoComponent : Component
{
    /// <summary>Null keeps it a bolt, for bolts that copy a laser bolt but do something special when they land.</summary>
    [DataField(required: true)]
    public ProtoId<HitscanPrototype>? Proto;
}
