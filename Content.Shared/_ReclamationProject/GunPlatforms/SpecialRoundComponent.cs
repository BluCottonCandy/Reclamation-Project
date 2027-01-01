// #Reclamation Project - armour-piercing and hollow-point rounds for any gun of that calibre.
namespace Content.Shared._ReclamationProject.GunPlatforms;

/// <summary>Sits on a bullet and changes what it does to whoever it hits.</summary>
[RegisterComponent]
public sealed partial class SpecialRoundComponent : Component
{
    /// <summary>Damage against somebody with no armour on.</summary>
    [DataField] public float Bare = 1f;

    /// <summary>Damage against somebody wearing armour. The armour still takes its share of all of it.</summary>
    [DataField] public float Armoured = 1f;

    /// <summary>
    /// The least share of a hit that gets past power armour plates that are still holding, after the armour took its cut.
    /// The plates soak up the rest as usual. Zero leaves it to the suit.
    /// </summary>
    [DataField] public float PastPlates;
}
