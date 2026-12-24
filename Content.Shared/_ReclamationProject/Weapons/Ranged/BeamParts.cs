// #Reclamation Project - laser beam parts.
namespace Content.Shared._ReclamationProject.Weapons.Ranged;

/// <summary>
/// Splits a beam into the sprites that draw it: the muzzle, then travel pieces about one tile long (each one is a
/// light, so the whole path glows), then the impact.
/// </summary>
public static class BeamParts
{
    public enum Kind : byte
    {
        Muzzle,
        Travel,
        Impact,
    }

    /// <param name="Center">Distance from the start of the beam to the middle of the sprite.</param>
    /// <param name="Length">Length of the sprite in tiles.</param>
    public readonly record struct Part(Kind Kind, float Center, float Length);

    public const float MuzzleLength = 1f;
    public const float ImpactHalf = 0.5f;

    /// <summary>Below this length there's nothing to see but the impact.</summary>
    private const float Shortest = 0.05f;

    public static List<Part> Split(float distance)
    {
        var parts = new List<Part>();
        var travel = distance - MuzzleLength - ImpactHalf;

        if (travel < Shortest)
        {
            // Point blank: one short piece that covers the whole gap, so the shot is still visible.
            if (distance >= Shortest)
                parts.Add(new Part(Kind.Travel, distance / 2f, distance));
        }
        else
        {
            parts.Add(new Part(Kind.Muzzle, MuzzleLength / 2f, MuzzleLength));

            var pieces = Math.Max(1, (int) MathF.Round(travel));
            var length = travel / pieces;
            for (var i = 0; i < pieces; i++)
            {
                parts.Add(new Part(Kind.Travel, MuzzleLength + length * (i + 0.5f), length));
            }
        }

        parts.Add(new Part(Kind.Impact, distance, 1f));
        return parts;
    }
}
