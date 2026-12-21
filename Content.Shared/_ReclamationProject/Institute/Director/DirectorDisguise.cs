// #Reclamation Project - the Director's disguise (user, 2026-12-21): like a DNA scrambler that never runs out and can
// always be undone. From a K-menu button the Director can:
//   - get a new random look (face, hair, body, voice, name, DNA, fingerprints), as many times as they like;
//   - pick their own look: sex, hair, facial hair, hair/skin/eye colour;
//   - set any name they want;
//   - go back to their own look and name at any time (cuffed, stunned, in crit: it always works).
// Every name change also renames the ID cards and PDAs they carry that show one of their names (any kind of ID).
using Content.Shared.Actions;
using Content.Shared.Preferences;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>On the Director race. Remembers their real look the first time they change it.</summary>
[RegisterComponent]
public sealed partial class DirectorDisguiseComponent : Component
{
    [DataField]
    public string ActionProto = "ActionDirectorDisguise";

    [DataField] public EntityUid? Action;

    /// <summary>Their own look, saved the first time they change it. Null = never changed.</summary>
    [ViewVariables] public HumanoidCharacterProfile? OriginalProfile;
    [ViewVariables] public string? OriginalName;
    [ViewVariables] public string? OriginalDna;
    [ViewVariables] public string? OriginalFingerprint;

    /// <summary>Their real name and every name they've used: IDs showing any of these are theirs.</summary>
    [ViewVariables] public HashSet<string> KnownNames = new();

    [ViewVariables] public bool Disguised;
}

[Serializable, NetSerializable]
public enum DirectorDisguiseUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class DirectorDisguiseBoundUiState(string currentName, string? originalName, bool disguised) : BoundUserInterfaceState
{
    public readonly string CurrentName = currentName;
    public readonly string? OriginalName = originalName;
    public readonly bool Disguised = disguised;
}

/// <summary>A new random look and name.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseRandomMessage : BoundUserInterfaceMessage;

/// <summary>Use this name (keeps the current look).</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseNameMessage(string name) : BoundUserInterfaceMessage
{
    public readonly string Name = name;
}

/// <summary>A look they picked themselves (keeps the current name).</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseLookMessage(Content.Shared.Humanoid.Sex sex, string hair, Color hairColor, string facialHair,
    Color skinColor, Color eyeColor) : BoundUserInterfaceMessage
{
    public readonly Content.Shared.Humanoid.Sex Sex = sex;
    public readonly string Hair = hair;
    public readonly Color HairColor = hairColor;
    public readonly string FacialHair = facialHair;
    public readonly Color SkinColor = skinColor;
    public readonly Color EyeColor = eyeColor;
}

/// <summary>Back to their own look and name.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseRevertMessage : BoundUserInterfaceMessage;

public sealed partial class OpenDirectorDisguiseEvent : InstantActionEvent;
