using Content.Shared.Customization.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared._NC.Sponsor;
using JetBrains.Annotations;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - magic whitelist. Whitelisted players keep their solved words and spells between rounds,
/// and may pick their own grimoire in the loadout editor. The server owns the list; it tells each client only
/// whether that client is on it, so the loadout editor can show or hide the grimoire.
/// </summary>
public abstract class SharedMagicWhitelistSystem : EntitySystem
{
    /// <summary>
    /// Client: is the local player on the magic whitelist. Server: always true here, because the loadout
    /// function checks the real player when the book spawns (anyone else's book is deleted).
    /// </summary>
    public abstract bool LocalWhitelisted { get; }
}

/// <summary>Server → one client: whether that player is on the magic whitelist.</summary>
[Serializable, NetSerializable]
public sealed class MagicWhitelistStatusEvent(bool whitelisted) : EntityEventArgs
{
    public bool Whitelisted = whitelisted;
}

/// <summary>Loadout requirement: only players on the magic whitelist can see or pick this.</summary>
[UsedImplicitly]
[Serializable, NetSerializable]
public sealed partial class CharacterMagicWhitelistRequirement : CharacterRequirement
{
    public override bool IsValid(JobPrototype job,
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
        reason = Loc.GetString("magic-whitelist-requirement", ("inverted", Inverted));
        return entityManager.EntitySysManager.TryGetEntitySystem<SharedMagicWhitelistSystem>(out var system)
               && system.LocalWhitelisted;
    }
}
