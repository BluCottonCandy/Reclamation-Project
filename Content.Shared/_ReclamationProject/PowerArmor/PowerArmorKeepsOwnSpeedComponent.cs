namespace Content.Shared._ReclamationProject.PowerArmor;

/// <summary>
/// #Reclamation Project - non-powered power armour with this keeps its own ClothingSpeedModifier instead of the
/// Strength-based 55 / 60 / 65% speed (admin-only gear).
/// </summary>
[RegisterComponent]
public sealed partial class PowerArmorKeepsOwnSpeedComponent : Component;
