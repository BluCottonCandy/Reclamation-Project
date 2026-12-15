using Content.Shared._ReclamationProject.Pack;
using Content.Shared.NPC.Components;
using Content.Shared.Mind.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    // Cache prototype ancestry, not entity relationships: factions can change during play.
    private readonly Dictionary<string, (bool Warhound, bool Passive, bool Brahdo)> _companionAnimalKinds = new();

    private (bool Warhound, bool Passive, bool Brahdo) GetCompanionAnimalKind(EntityUid uid)
    {
        if (MetaData(uid).EntityPrototype is not { } prototype)
            return default;
        if (_companionAnimalKinds.TryGetValue(prototype.ID, out var kind))
            return kind;

        var simpleAnimal = false;
        var hostileAnimal = false;
        var petAnimal = false;
        foreach (var (id, _) in _proto.EnumerateAllParents<EntityPrototype>(prototype.ID, includeSelf: true))
        {
            kind.Warhound |= id == "N14MobPetDogLegion";
            kind.Brahdo |= id is "N14MobBrahdo" or "PackBrahdo" or "MisfitsMobBrahdo_Base";
            kind.Passive |= kind.Brahdo;
            simpleAnimal |= id == "N14MobBaseSimple";
            petAnimal |= id == "N14MobPetBasic";
            hostileAnimal |= id.StartsWith("N14MobBaseHostile", StringComparison.Ordinal);
        }
        kind.Passive |= simpleAnimal && !hostileAnimal || petAnimal && !kind.Warhound;
        _companionAnimalKinds[prototype.ID] = kind;
        return kind;
    }

    public bool IsPackGuard(EntityUid uid) => HasComp<PackAnimalGuardComponent>(uid);

    public bool IsProtectedFromPackGuard(EntityUid source, EntityUid target) =>
        IsPackGuard(source) && !CanPackGuardAttack(source, target);

    public bool CanPackGuardAttack(EntityUid guard, EntityUid target)
    {
        if (IsIgnored(guard, target) || IsOverrideProtectedPlayer(target) ||
            TryComp<MindContainerComponent>(target, out var mind) && mind.OriginalMind != null ||
            !TryComp<NpcFactionMemberComponent>(target, out var member) ||
            member.Factions.Contains("Pack") || member.FriendlyFactions.Contains("Pack") || IsPassiveCompanionTarget(target))
            return false;

        // Use wasteland and pet faction relationships in either wilderness or station encounters.
        return _factions["Wastelander"].Hostile.Overlaps(member.Factions) ||
               member.HostileFactions.Contains("Wastelander") ||
               _factions["PetsNT"].Hostile.Overlaps(member.Factions);
    }

    /// <summary>
    /// Companions do not hunt livestock, pets or passive wildlife. Predators retain their
    /// existing relationships; sharing WastelandAnimal with a rabbit is not enough to qualify.
    /// Applies before retaliation exceptions as well as ordinary faction targeting.
    /// </summary>
    private bool IsCompanionProtectedAnimal(EntityUid source, EntityUid target)
    {
        if (GetCompanionAnimalKind(target).Brahdo && IsPassiveCompanionTarget(source))
            return true;
        if (!HasComp<PackAnimalComponent>(source) && !GetCompanionAnimalKind(source).Warhound)
            return false;
        return IsPassiveCompanionTarget(target);
    }

    private bool IsPassiveCompanionTarget(EntityUid target)
    {
        // A player or humanoid NPC does not become protected livestock by changing factions.
        if (HasComp<Content.Shared.Humanoid.HumanoidAppearanceComponent>(target) || IsOverrideRobot(target))
            return false;
        if (GetCompanionAnimalKind(target).Passive)
            return true;
        if (!TryComp<NpcFactionMemberComponent>(target, out var member) || member.Factions.Count == 0)
            return false;

        // Mixed hostile factions must not acquire immunity just by also belonging to a pet faction.
        foreach (var faction in member.Factions)
        {
            if (faction.Id is not ("Passive" or "PetsNT" or "AnimalFriend" or "Birb" or "Cat" or "Mouse" or "Pibble"))
                return false;
        }
        return true;
    }
}
