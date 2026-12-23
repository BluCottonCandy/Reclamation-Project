using Content.Shared.Humanoid;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>
/// #Reclamation Project - who really is a Director (user, 2026-12-22). Copying a Director's look also copies their
/// species, so this needs a body that was made as a Director too. A Director turned into another race stops counting.
/// </summary>
public static class DirectorRace
{
    public const string Species = "Director";

    public static bool Is(EntityUid uid, IEntityManager entMan)
        => entMan.HasComponent<SeeStealthComponent>(uid) &&
           entMan.TryGetComponent<HumanoidAppearanceComponent>(uid, out var humanoid) &&
           humanoid.Species.Id == Species;
}
