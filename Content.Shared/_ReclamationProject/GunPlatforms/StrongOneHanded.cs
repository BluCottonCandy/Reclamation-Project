// #Reclamation Project - muscle augments let you fire any two-handed gun with one hand (user, 2026-12-30).
using Content.Shared._ReclamationProject.Cyberware;

namespace Content.Shared._ReclamationProject.GunPlatforms;

public sealed class StrongOneHandedSystem : EntitySystem
{
    /// <summary>
    /// Whether this person can fire two-handed guns without their other hand. Only muscle augments add grab strength, the
    /// Director's own one included, and one that is switched off adds nothing.
    /// </summary>
    public bool CanFire(EntityUid user)
        => TryComp<CyberBodyComponent>(user, out var body) && body.GrabStrengthBonus > 0;
}
