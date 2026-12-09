using Content.Shared.Containers.ItemSlots;
using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Minutemen;

[RegisterComponent, NetworkedComponent]
public sealed partial class MilitiaArmorInsertComponent : Component
{
    [DataField(required: true)] public int MaxDurability;
    [DataField] public float Speed = 1;
    [DataField] public float RawStamina;
    [DataField] public float AbsorbedStamina;
    [DataField] public Dictionary<string, float> DamageToPlate = new();
    [DataField] public Dictionary<string, float> AbsorptionRatios = new();
}

[RegisterComponent, NetworkedComponent]
public sealed partial class MilitiaInsertCarrierComponent : Component
{
    [DataField] public ItemSlot Slot = new()
    {
        Name = "minutemen-armor-insert-slot",
        Whitelist = new EntityWhitelist { Components = new[] { "MilitiaArmorInsert" } },
        Swap = true,
    };
}

// Listen for incoming hits on the wearer once, before Reclamation distributes damage to limbs.
[RegisterComponent]
public sealed partial class MilitiaInsertWearerComponent : Component
{
    public EntityUid Carrier;
}
