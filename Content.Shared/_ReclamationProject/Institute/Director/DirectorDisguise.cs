// #Reclamation Project - the Director's disguise (user, 2026-12-21). Coursers, Gen 3 Synths and Division Heads have it
// too (user, 2026-12-24). It's like a DNA scrambler that never runs out and can
// always be undone. From a K-menu button they can:
//   - get a new random look (face, hair, body, voice, name, DNA, fingerprints), as many times as they like;
//   - pick their own look, with a live preview: sex, hair, facial hair, colours, height, width, age, voice, markings;
//   - copy the face and name of someone close by whose face they can see (never a Director's own, user, 2026-12-24);
//   - set any name they want;
//   - save a disguise and use it again, in this round or any later one (user, 2026-12-24);
//   - go back to their own look and name at any time (cuffed, stunned, in crit: it always works).
// Every name change also renames the ID cards and PDAs they carry that show one of their names (any kind of ID).
using System.Linq;
using Content.Shared.Actions;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Director;

/// <summary>On the Director, Courser and Gen 3 Synth races, and on Division Heads. Remembers their real look the first time they change it.</summary>
[RegisterComponent]
public sealed partial class DirectorDisguiseComponent : Component
{
    [DataField]
    public string ActionProto = "ActionDirectorDisguise";

    [DataField] public EntityUid? Action;

    /// <summary>Their own look, saved the first time they change it. Null = never changed.</summary>
    [ViewVariables] public HumanoidCharacterProfile? OriginalProfile;
    /// <summary>The same look the way others see and copy it. A profile can hold things that never show, like a beard on a woman.</summary>
    [ViewVariables] public HumanoidCharacterProfile? OriginalLook;
    [ViewVariables] public string? OriginalName;
    [ViewVariables] public string? OriginalDna;
    [ViewVariables] public string? OriginalFingerprint;

    /// <summary>Their real name and every name they've used: IDs showing any of these are theirs.</summary>
    [ViewVariables] public HashSet<string> KnownNames = new();

    [ViewVariables] public bool Disguised;

    /// <summary>They wear another face, not only another name.</summary>
    [ViewVariables] public bool FaceChanged;

    /// <summary>The accent they are putting on, from the accent list (user, 2026-12-28). Null = their own voice.</summary>
    [ViewVariables] public string? Accent;

    /// <summary>The voice they had before the Institute's disguise gave them another (user, 2026-12-28).</summary>
    [ViewVariables] public string? OriginalBark;
}

[Serializable, NetSerializable]
public enum DirectorDisguiseUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class DirectorDisguiseBoundUiState(string currentName, string? originalName, bool disguised, List<DirectorDisguisePerson> people,
    List<string> saved, int maxSaved, List<DirectorDisguiseChoice> accents, string? accent,
    List<DirectorDisguiseChoice> barks, string? bark) : BoundUserInterfaceState
{
    /// <summary>Every accent they can put on, in picker order (user, 2026-12-28).</summary>
    public readonly List<DirectorDisguiseChoice> Accents = accents;
    /// <summary>The one they have on now, if any.</summary>
    public readonly string? Accent = accent;
    /// <summary>The Institute's own voices, their own voice first (user, 2026-12-28).</summary>
    public readonly List<DirectorDisguiseChoice> Barks = barks;
    /// <summary>The Institute voice they speak with now, or null for their own.</summary>
    public readonly string? Bark = bark;
    /// <summary>People close by whose face can be seen: their look and name can be copied.</summary>
    public readonly List<DirectorDisguisePerson> People = people;
    /// <summary>Names of the identities this player saved.</summary>
    public readonly List<string> Saved = saved;
    public readonly int MaxSaved = maxSaved;
    public readonly string CurrentName = currentName;
    public readonly string? OriginalName = originalName;
    public readonly bool Disguised = disguised;
}

/// <summary>An accent the picker can offer: its id and what to call it.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseChoice(string id, string name)
{
    public readonly string Id = id;
    public readonly string Name = name;
}

[Serializable, NetSerializable]
public sealed class DirectorDisguisePerson(NetEntity entity, string name, bool nameKnown)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
    /// <summary>False when they wear no ID: then Name is only "young man", and nobody should be called that.</summary>
    public readonly bool NameKnown = nameKnown;
}

/// <summary>Look again for people close by.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseRefreshMessage : BoundUserInterfaceMessage;

/// <summary>Save the disguise they have on, to use again in any round.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseSaveMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DirectorDisguiseUseSavedMessage(string name) : BoundUserInterfaceMessage
{
    public readonly string Name = name;
}

[Serializable, NetSerializable]
public sealed class DirectorDisguiseDeleteSavedMessage(string name) : BoundUserInterfaceMessage
{
    public readonly string Name = name;
}

/// <summary>Put an accent on, or take it off, on its own (user, 2026-12-28). Null or the plain entry = their own voice.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseAccentMessage(string? accent) : BoundUserInterfaceMessage
{
    public readonly string? Accent = accent;
}

/// <summary>Speak with one of the Institute's voices, or null to go back to their own (user, 2026-12-28).</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseBarkMessage(string? bark) : BoundUserInterfaceMessage
{
    public readonly string? Bark = bark;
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

    // Body options (user, 2026-12-22). Null = leave it as it is now.
    public Color? FacialHairColor;
    public List<Content.Shared.Humanoid.Markings.Marking>? Markings;
    public Robust.Shared.Enums.Gender? Gender;
    public int? Age;
    public float? Height;
    public float? Width;
    public string? Voice;
    public string? BarkVoice;
    /// <summary>Also go by this name. Empty = keep the current name.</summary>
    public string Name = string.Empty;
    /// <summary>The accent to put on, from the list the window was given. Null = leave it alone.</summary>
    public string? Accent;
}

public static class DirectorDisguiseLook
{
    /// <summary>How someone looks right now, as a profile of <paramref name="species"/>.</summary>
    public static HumanoidCharacterProfile From(HumanoidAppearanceComponent look, string species, string name)
    {
        var markings = look.MarkingSet.GetForwardEnumerator().Select(m => new Marking(m)).ToList();
        var hair = look.MarkingSet.Markings.GetValueOrDefault(MarkingCategories.Hair)?.FirstOrDefault();
        var facial = look.MarkingSet.Markings.GetValueOrDefault(MarkingCategories.FacialHair)?.FirstOrDefault();
        markings.RemoveAll(m => m.MarkingId == hair?.MarkingId || m.MarkingId == facial?.MarkingId);

        var appearance = HumanoidCharacterAppearance.DefaultWithSpecies(species)
            .WithHairStyleName(hair?.MarkingId ?? HairStyles.DefaultHairStyle)
            .WithHairColor(hair?.MarkingColors.FirstOrDefault() ?? Color.Black)
            .WithFacialHairStyleName(facial?.MarkingId ?? HairStyles.DefaultFacialHairStyle)
            .WithFacialHairColor(facial?.MarkingColors.FirstOrDefault() ?? Color.Black)
            .WithEyeColor(look.EyeColor)
            .WithSkinColor(look.SkinColor)
            .WithMarkings(markings);

        return HumanoidCharacterProfile.DefaultWithSpecies(species)
            .WithName(name)
            .WithSex(look.Sex)
            .WithGender(look.Gender)
            .WithAge(look.Age)
            .WithHeight(look.Height)
            .WithWidth(look.Width)
            .WithVoice(look.Voice)
            .WithBarkVoice(look.BarkVoice)
            .WithCharacterAppearance(HumanoidCharacterAppearance.EnsureValid(appearance, species, look.Sex));
    }
}

/// <summary>Back to their own look and name.</summary>
[Serializable, NetSerializable]
public sealed class DirectorDisguiseRevertMessage : BoundUserInterfaceMessage;

public sealed partial class OpenDirectorDisguiseEvent : InstantActionEvent;
