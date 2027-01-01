using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Overlays.Switchable;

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

    /// <summary>
    /// The Director's eyes: a Director, or anyone with the Director's muscles working in them (user, 2026-12-30).
    /// Only for what they see. It never makes anybody count as a Director.
    /// </summary>
    public static bool HasEyes(EntityUid uid, IEntityManager entMan)
        => Is(uid, entMan) || entMan.HasComponent<DirectorMusclesComponent>(uid);

    /// <summary>
    /// A Director sees invisible people only while thermal is on (user, 2026-12-28): their own eyes, or thermal gear
    /// they are wearing. With thermal off they see what everyone else sees.
    /// </summary>
    public static bool SeesInvisible(EntityUid uid, IEntityManager entMan)
    {
        if (!HasEyes(uid, entMan))
            return false;

        if (entMan.TryGetComponent<ThermalVisionComponent>(uid, out var own) && !own.IsEquipment && ThermalOn(own))
            return true;

        var worn = entMan.System<InventorySystem>().GetSlotEnumerator(uid, SlotFlags.WITHOUT_POCKET);
        while (worn.NextItem(out var item))
        {
            if (entMan.TryGetComponent<ThermalVisionComponent>(item, out var thermal) && thermal.IsEquipment && ThermalOn(thermal))
                return true;
        }

        return false;
    }

    // Pulsed thermal is never "active", it runs until its time is up.
    private static bool ThermalOn(ThermalVisionComponent thermal)
        => thermal.IsActive || thermal.PulseTime > 0f && thermal.PulseAccumulator < thermal.PulseTime;
}
