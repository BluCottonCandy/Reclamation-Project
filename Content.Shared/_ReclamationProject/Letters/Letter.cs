using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Letters;

// #Reclamation Project - letters (user, 2026-12-27): fold blank paper into an envelope, put small things in, write on the
// front, seal it. A sealed letter has to be torn open, and stays torn. Anything inside keeps working, a ticking C4 too.

[Serializable, NetSerializable]
public enum LetterState : byte
{
    Open,
    Sealed,
    Torn,
}

[Serializable, NetSerializable]
public enum LetterVisuals : byte
{
    State,
    Layer,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LetterComponent : Component
{
    [DataField, AutoNetworkedField] public LetterState State = LetterState.Open;
    [DataField] public TimeSpan TearTime = TimeSpan.FromSeconds(1);
    /// <summary>An envelope shows that there's something thick inside, a parcel doesn't.</summary>
    [DataField] public bool ShowsThickness = true;
}

/// <summary>Click it with a pen to write a short line on the outside. Everyone who looks at it can read it.</summary>
[RegisterComponent]
public sealed partial class WritableTagComponent : Component
{
    [DataField] public string Text = string.Empty;
    [DataField] public int MaxLength = 80;
}

/// <summary>Blank paper that can be folded into an envelope.</summary>
[RegisterComponent]
public sealed partial class FoldsIntoLetterComponent : Component;

[Serializable, NetSerializable]
public sealed partial class LetterTearDoAfterEvent : SimpleDoAfterEvent;
