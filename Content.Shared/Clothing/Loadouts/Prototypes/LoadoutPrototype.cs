using Content.Shared._NC.Sponsor; // Forge-Change
using Content.Shared._Misfits.Supporter; // #Cythisiax Add - Patreon supporter loadouts
using Content.Shared.Customization.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Shared.Clothing.Loadouts.Prototypes;


[Prototype]
public sealed partial class LoadoutPrototype : IPrototype
{
    /// Formatted like "Loadout[Department/ShortHeadName][CommonClothingSlot][SimplifiedClothingId]", example: "LoadoutScienceOuterLabcoatSeniorResearcher"
    [IdDataField]
    public string ID { get; set; } = default!;

    [DataField]
    public ProtoId<LoadoutCategoryPrototype> Category = "Uncategorized";

    [DataField(required: true)]
    public List<ProtoId<EntityPrototype>> Items = new();

    /// Components to give each item on spawn
    [DataField]
    public ComponentRegistry Components = new();

    // Keep accepting existing YAML prices without charging any character loadout points.
    [DataField("cost")]
    public int LegacyCost;

    public int Cost => 0;

    /// Should this item override other items in the same slot
    [DataField]
    public bool Exclusive;

    /// <summary>Retains the prototype for saved references while disabling it as a loadout choice.</summary>
    [DataField]
    public bool Hidden;

    /// <summary>When false, send the item to normal loadout bag storage instead of equipping it.</summary>
    [DataField]
    public bool AutoEquip = true;

    [DataField]
    public bool CustomName = true;

    [DataField]
    public bool CustomDescription = true;

    [DataField]
    public bool CustomColorTint = false;

    [DataField]
    public bool CanBeHeirloom = false;

    [DataField]
    public List<CharacterRequirement> Requirements = new();

    [DataField]
    public string GuideEntry { get; set; } = "";

    [DataField(serverOnly: true)]
    public LoadoutFunction[] Functions { get; private set; } = Array.Empty<LoadoutFunction>();

    [DataField("sponsorLevel")]
    public SponsorLevel Level = SponsorLevel.None; // Forge-Change

    // #Cythisiax Added - Patreon supporter tier required to use this loadout. None = any player.
    // Mirrors sponsorLevel, but gated by the Misfits Patreon supporter system instead of Forge sponsors.
    [DataField("supporterTier")]
    public SupporterTier SupporterTier = SupporterTier.None;
}

/// This serves as a hook for loadout functions to modify one or more entities upon spawning in.
[ImplicitDataDefinitionForInheritors]
public abstract partial class LoadoutFunction
{
    public abstract void OnPlayerSpawn(
        EntityUid character,
        EntityUid loadoutEntity,
        IComponentFactory factory,
        IEntityManager entityManager,
        ISerializationManager serializationManager);
}
