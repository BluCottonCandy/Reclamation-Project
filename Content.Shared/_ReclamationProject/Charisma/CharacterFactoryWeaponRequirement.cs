using Content.Shared._Misfits.Special;
using Content.Shared._NC.Sponsor;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Customization.Systems;

/// <summary>Checks the saved SPECIAL allocation, independent of in-round buffs or the item's holder.</summary>
[Serializable, NetSerializable]
public sealed partial class CharacterFactoryWeaponRequirement : CharacterRequirement
{
    // Only Wastelander laser selections override the normal factory weapon requirement.
    [DataField]
    public int MinimumIntelligence;

    public bool CanSelect(string? job, HumanoidCharacterProfile profile)
        => job == "Wastelander" && MinimumIntelligence > 0
            ? SpecialProfile.EnsureValid(profile.Special).Intelligence >= MinimumIntelligence
            : Unlocked(profile);

    public static bool Unlocked(HumanoidCharacterProfile profile) =>
        SpecialProfile.EnsureValid(profile.Special).Charisma >= 7;

    public override bool IsValid(
        JobPrototype job,
        HumanoidCharacterProfile profile,
        Dictionary<string, TimeSpan> playTimes,
        bool whitelisted,
        IPrototype prototype,
        IEntityManager entityManager,
        IPrototypeManager prototypeManager,
        IConfigurationManager configManager,
        ISharedSponsorManager sponsorManager,
        out string? reason,
        int depth = 0)
    {
        var allowed = CanSelect(job?.ID, profile);
        reason = allowed ? null : job?.ID == "Wastelander" && MinimumIntelligence > 0
            ? Loc.GetString("intelligence-laser-loadout-locked", ("level", MinimumIntelligence))
            : Loc.GetString("charisma-factory-loadout-locked");
        return allowed;
    }
}
