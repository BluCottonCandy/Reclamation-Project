
namespace Content.Shared.Item.ItemToggle.Components;

/// <summary>
/// Handles changes to GunComponent when the item is toggled.
/// </summary>
[RegisterComponent, Access(typeof(MinigunToggleSystem))]
public sealed partial class MinigunToggleComponent : Component
{
    /// <summary>
    /// fire rate when the gun is "inactive"
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField("InactiveWeaponFireRate")]
    public float InactiveWeaponFireRate = 1f;

    /// <summary>
    /// speed modifier applied when the gun is "active"
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField("ActivatedSpeedModifier")]
    public float ActivatedSpeedModifier = 0.1f;

    /// <summary>If set, the wielder must meet this Strength requirement to spin up or fire.</summary>
    [DataField]
    public int? MinimumStrength;

    /// <summary>Use the active multiplier as the gun's entire movement penalty while spooled.</summary>
    [DataField]
    public bool ReplaceHeldSlowdown;

    /// <summary>
    /// fire rate when the gun is "active"
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField("ActivatedFireRate")]
    public float ActivatedFireRate = 8f;

}
