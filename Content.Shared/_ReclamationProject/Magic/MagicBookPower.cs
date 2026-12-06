namespace Content.Shared._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - book power. A grimoire can be made stronger, for this round only (nothing carries over):
/// Psy-Forge cast on it (+10%), Greater Psy-Forge cast on it (+10%), and up to two Resonance Stones set into it
/// (+15% each), so at most +50% spell power for spells cast from its pages. Every boost also makes those spells
/// cost 15% more mana. A stone forms in the owner's hands after every 50 spells they cast from their own book.
/// </summary>
public static class MagicBookPower
{
    public const float ForgeBonus = 0.10f;
    public const float StoneBonus = 0.15f;
    public const float ManaPerBoost = 0.15f;
    public const int CastsPerStone = 50;
    public const string StoneTag = "MagicResonanceStone";
    public static readonly string[] StoneSlots = { "stone_slot_1", "stone_slot_2" };
}
