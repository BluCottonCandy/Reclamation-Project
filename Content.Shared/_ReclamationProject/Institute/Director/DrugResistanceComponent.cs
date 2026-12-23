namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>
/// #Reclamation Project - the Director shrugs off knockout and sedative drugs (nocturine and the like) (user, 2026-12-21).
/// Status effects that a drug in their body gives them last <see cref="Multiplier"/> as long, for the keys listed.
/// Only drugs: the same effects from hits, spells or anything else are not changed.
/// </summary>
[RegisterComponent]
public sealed partial class DrugResistanceComponent : Component
{
    [DataField]
    public float Multiplier = 0.2f;

    /// <summary>Share of poison damage that gets through: 80% is blocked (user, 2026-12-22).</summary>
    [DataField]
    public float PoisonMultiplier = 0.2f;

    /// <summary>Drugs and stings can't cause these at all, so a sedative sting never puts them to sleep (user, 2026-12-22).</summary>
    [DataField]
    public HashSet<string> Immune = new() { "ForcedSleep", "Drowsiness" };

    [DataField]
    public HashSet<string> Keys = new()
    {
        "ForcedSleep",
        "Drowsiness",
        "KnockedDown",
        "Stun",
        "Muted",
        "TemporaryBlindness",
        "Pacified",
        "SeeingRainbows",
    };
}
