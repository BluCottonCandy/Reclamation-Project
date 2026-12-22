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
        var allowed = Unlocked(profile);
        reason = allowed ? null : Loc.GetString("charisma-factory-loadout-locked");
        return allowed;
    }
}
