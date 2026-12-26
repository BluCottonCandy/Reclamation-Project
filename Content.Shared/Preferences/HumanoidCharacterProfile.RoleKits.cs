using System.Linq;
using Content.Shared.Customization.Systems;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared._Misfits.Supporter;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Clothing.Loadouts.Systems;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Preferences;

[Serializable, NetSerializable]
[DataDefinition]
public sealed partial class RoleKitPreferences
{
    [DataField]
    public List<LoadoutPreference> Loadouts { get; set; } = new();
    [DataField]
    public List<LoadoutKitPick> Gear { get; set; } = new();
}

public sealed partial class HumanoidCharacterProfile
{
    [DataField]
    public Dictionary<string, RoleKitPreferences> RoleKits { get; private set; } = new();

    public bool HasRoleLoadout(string job) => RoleKits.ContainsKey(job);

    public List<LoadoutKitPick> RoleGear(string job) =>
        RoleKits.TryGetValue(job, out var kit) ? new(kit.Gear) : new();

    public List<LoadoutPreference> RoleLoadouts(string job, IPrototypeManager prototypes)
    {
        var picks = RoleKits.TryGetValue(job, out var kit)
            ? kit.Loadouts.Concat(LoadoutPreferences.Where(p => IsSupporter(p, prototypes)))
            : LoadoutPreferences.AsEnumerable();
        // Recheck saved picks when reopening the sheet after changing SPECIAL.
        var factoryUnlocked = CharacterFactoryWeaponRequirement.Unlocked(this);
        picks = picks.Where(p => !prototypes.TryIndex<LoadoutPrototype>(p.LoadoutName, out var proto)
            || (factoryUnlocked || !proto.Requirements.Any(r => r is CharacterFactoryWeaponRequirement))
            && WastelanderArmorLoadouts.Allowed(job, this, proto, prototypes));

        return picks.Select(p => new LoadoutPreference(p.LoadoutName, p.CustomName, p.CustomDescription,
            p.CustomColorTint, p.CustomHeirloom) { Selected = p.Selected }).ToList();
    }

    public HumanoidCharacterProfile ForRoleLoadout(string job, IPrototypeManager prototypes) =>
        new(this) { _loadoutPreferences = RoleLoadouts(job, prototypes).ToHashSet() };

    public HumanoidCharacterProfile WithRoleLoadout(string job, IEnumerable<LoadoutPreference> loadouts, IPrototypeManager prototypes)
    {
        var copy = new HumanoidCharacterProfile(this);
        copy.RoleKits[job] = new RoleKitPreferences
        {
            Loadouts = loadouts.Where(p => !IsSupporter(p, prototypes)).DistinctBy(p => p.LoadoutName).ToList(),
            Gear = RoleGear(job),
        };
        return copy;
    }

    public HumanoidCharacterProfile WithRoleGear(string job, List<LoadoutKitPick> gear)
    {
        var copy = new HumanoidCharacterProfile(this);
        copy.RoleKits[job] = new RoleKitPreferences
        {
            Loadouts = RoleKits.TryGetValue(job, out var kit) ? new(kit.Loadouts) : new(),
            Gear = new(gear),
        };
        return copy;
    }

    public HumanoidCharacterProfile WithRoleKits(Dictionary<string, RoleKitPreferences>? kits) =>
        new(this) { RoleKits = kits ?? new() };

    private static bool IsSupporter(LoadoutPreference p, IPrototypeManager prototypes) =>
        prototypes.TryIndex<LoadoutPrototype>(p.LoadoutName, out var proto) && proto.SupporterTier != SupporterTier.None;

    private void ValidateRoleKits(IPrototypeManager prototypes)
    {
        var valid = new Dictionary<string, RoleKitPreferences>();
        foreach (var (job, kit) in RoleKits)
        {
            if (kit == null || !prototypes.HasIndex<JobPrototype>(job))
                continue;

            valid[job] = new RoleKitPreferences
            {
                Loadouts = (kit.Loadouts ?? new()).Where(p => p?.LoadoutName != null &&
                    prototypes.HasIndex<LoadoutPrototype>(p.LoadoutName) && !IsSupporter(p, prototypes) &&
                    (p.CustomColorTint == null || Color.TryFromHex(p.CustomColorTint, out _)))
                    .DistinctBy(p => p.LoadoutName).Take(64).ToList(),
                Gear = (kit.Gear ?? new()).Where(p => p?.Slot != null && p.Item != null &&
                    (p.Item == LoadoutKitPick.Empty || prototypes.HasIndex<EntityPrototype>(p.Item)))
                    .Take(40).ToList(),
            };
        }
        RoleKits = valid;
    }

    private bool RoleKitsEqual(HumanoidCharacterProfile other)
    {
        return RoleKits.Count == other.RoleKits.Count && RoleKits.All(pair =>
            other.RoleKits.TryGetValue(pair.Key, out var kit) &&
            pair.Value.Gear.SequenceEqual(kit.Gear) &&
            pair.Value.Loadouts.Select(Values).SequenceEqual(kit.Loadouts.Select(Values)));

        static (string, bool, string?, string?, string?, bool?) Values(LoadoutPreference pick) =>
            (pick.LoadoutName, pick.Selected, pick.CustomName, pick.CustomDescription, pick.CustomColorTint, pick.CustomHeirloom);
    }
}
