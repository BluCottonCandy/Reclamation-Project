using Robust.Shared.GameObjects;

namespace Content.Shared._ReclamationProject.Nutrition;

/// <summary>
/// Explicit nutrition policy for NPC prototypes. Player species are not opted in.
/// Pets can override the hostile base policy. Pack animals are always exempt.
/// </summary>
[RegisterComponent]
public sealed partial class NpcNutritionComponent : Component
{
    [DataField]
    public bool NeedsFood;
}
