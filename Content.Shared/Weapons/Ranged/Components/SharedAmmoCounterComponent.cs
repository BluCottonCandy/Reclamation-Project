using Robust.Shared.GameStates;

namespace Content.Shared.Weapons.Ranged.Components;

/// <summary>
/// Shows an ItemStatus with the ammo of the gun. Adjusts based on what the ammoprovider is.
/// </summary>
[NetworkedComponent]
public abstract partial class SharedAmmoCounterComponent : Component
{
    /// <summary>Also show the remaining rounds as a number on the standard ammo display.</summary>
    [DataField]
    public bool ShowCount;
}
