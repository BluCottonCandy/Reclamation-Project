// #Reclamation Project - character editor: see and remove the augments saved on a character (user, 2026-12-10).
using Content.Shared.Traits;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Client asks for the augments saved on one of their characters.</summary>
[Serializable, NetSerializable]
public sealed class CyberSavedAugmentsRequestEvent(string character) : EntityEventArgs
{
    public readonly string Character = character;
}

/// <summary>Client removes one saved augment (by its place in the list) from one of their characters.</summary>
[Serializable, NetSerializable]
public sealed class CyberSavedAugmentsRemoveEvent(string character, int index) : EntityEventArgs
{
    public readonly string Character = character;
    public readonly int Index = index;
}

[Serializable, NetSerializable]
public sealed class CyberSavedAugmentEntry(string name, bool broken, bool shutDown)
{
    public readonly string Name = name;
    public readonly bool Broken = broken;
    public readonly bool ShutDown = shutDown;
}

/// <summary>Server's answer: what is saved, the points, and whether the player keeps augments at all.</summary>
[Serializable, NetSerializable]
public sealed class CyberSavedAugmentsEvent(string character, bool whitelisted, List<CyberSavedAugmentEntry> augments, int expanderDoses)
    : EntityEventArgs
{
    public readonly string Character = character;
    public readonly bool Whitelisted = whitelisted;
    public readonly List<CyberSavedAugmentEntry> Augments = augments;
    public readonly int ExpanderDoses = expanderDoses;
}

[Serializable, NetSerializable]
public sealed class AugmentWhitelistStatusEvent(bool whitelisted) : EntityEventArgs
{
    public readonly bool Whitelisted = whitelisted;
}

/// <summary>Only the augment whitelist waives this perk's normal point cost.</summary>
public abstract class SharedAugmentWhitelistSystem : EntitySystem
{
    public const string KeepTrait = "ReclamationKeepAugments";

    public abstract bool IsWhitelisted(NetUserId user);

    public static int PointsFor(TraitPrototype trait, bool augmentWhitelisted) =>
        augmentWhitelisted && trait.ID == KeepTrait ? 0 : trait.Points;
}
