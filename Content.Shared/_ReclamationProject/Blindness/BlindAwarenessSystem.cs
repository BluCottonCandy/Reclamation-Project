using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;

namespace Content.Shared._ReclamationProject.Blindness;

/// <summary>Combines passive awareness aids with the blindness trait's concentration radius.</summary>
public sealed class BlindAwarenessSystem : EntitySystem
{
    private const float PassiveRadiusMultiplier = 3f;
    private static readonly string[] BlindfoldSlots = { "eyes", "head", "mask" };
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public float GetRadiusMultiplier(EntityUid uid, TimeSpan now)
    {
        if (!TryComp<BlindConcentrationComponent>(uid, out var focus))
            return 1f;
        var radius = 1f + (focus.MaximumRadiusMultiplier - 1f) * focus.Progress(now);
        var aidRadius = focus.LastInterruption is { } interrupted
            ? 1f + (PassiveRadiusMultiplier - 1f) * Math.Clamp((float) (now - interrupted).TotalSeconds / BlindConcentrationComponent.BuildSeconds, 0f, 1f)
            : PassiveRadiusMultiplier;
        if (radius >= aidRadius)
            return radius;

        foreach (var slot in BlindfoldSlots)
        {
            if (_inventory.TryGetSlotEntity(uid, slot, out var item) && HasComp<BlindfoldComponent>(item.Value))
                return aidRadius;
        }

        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (HasComp<WhiteCaneComponent>(held))
                return aidRadius;
        }

        return radius;
    }

    public float GetVisualProgress(EntityUid uid, BlindConcentrationComponent focus, TimeSpan now)
        => (GetRadiusMultiplier(uid, now) - 1f) / (focus.MaximumRadiusMultiplier - 1f);
}
