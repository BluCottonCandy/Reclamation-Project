using Content.Shared._Misfits.Special;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Minutemen;

[RegisterComponent, NetworkedComponent]
public sealed partial class StrengthRequiredClothingComponent : Component
{
    [DataField(required: true)] public int Minimum;
}

public sealed class StrengthRequiredClothingSystem : EntitySystem
{
    [Dependency] private readonly SharedSpecialSystem _special = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<StrengthRequiredClothingComponent, BeingEquippedAttemptEvent>(OnEquipAttempt);
    }

    private void OnEquipAttempt(Entity<StrengthRequiredClothingComponent> item, ref BeingEquippedAttemptEvent args)
    {
        if (args.Cancelled || (args.SlotFlags & SlotFlags.OUTERCLOTHING) == 0 ||
            _special.GetEffective(args.EquipTarget, SpecialStat.Strength) >= item.Comp.Minimum)
            return;

        args.Cancel();
        args.Reason = "mm-armor-strength-required";
    }
}
