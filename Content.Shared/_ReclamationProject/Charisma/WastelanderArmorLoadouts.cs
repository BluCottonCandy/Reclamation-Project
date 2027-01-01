using Content.Shared._Misfits.Special;
using Content.Shared.Armor;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Robust.Shared.Prototypes;

namespace Content.Shared.Customization.Systems;

/// <summary>Starting gear only. Faction kits and items acquired in play are unaffected.</summary>
public static class WastelanderArmorLoadouts
{
    public static bool Allowed(string job, HumanoidCharacterProfile profile, LoadoutPrototype loadout,
        IPrototypeManager prototypes)
    {
        if (job != "Wastelander")
            return true;

        var charisma = SpecialProfile.EnsureValid(profile.Special).Charisma;
        foreach (var id in loadout.Items)
        {
            if (id.Id is "N14ClothingOuterCombatArmorMK2" or "N14ClothingOuterCombatArmorMK2Cargo" or
                "N14ClothingOuterRaiderCombat2" or "RailroadSurplusCombatArmorMK2")
            {
                if (charisma < 10)
                    return false;
                continue;
            }

            if (charisma >= 5 || !prototypes.TryIndex<EntityPrototype>(id, out var item) ||
                !item.Components.TryGetValue("Clothing", out var clothingEntry) ||
                clothingEntry.Component is not ClothingComponent clothing ||
                (clothing.Slots & SlotFlags.OUTERCLOTHING) == 0 ||
                !item.Components.TryGetValue("Armor", out var armorEntry) ||
                armorEntry.Component is not ArmorComponent armor)
                continue;

            // Coefficients are the fraction taken. Exactly 0.8 means 20% protection.
            foreach (var factor in armor.Modifiers.Coefficients.Values)
                if (factor < 0.8f)
                    return false;
        }

        return true;
    }
}
