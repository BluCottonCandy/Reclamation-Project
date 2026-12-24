using Content.Server._ReclamationProject.SkinWalker;
using Content.Shared.FixedPoint;
using Content.Shared.Language;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>Everything the cells know. It moves with the person: body, slug, borrowed body, and back.</summary>
public sealed class ChangelingState
{
    /// <summary>Their real body, kept safe with every augment and implant while they are out of it.</summary>
    public EntityUid? Original;
    public List<SkinWalkerPredatorComponent.Face> Faces = new();
    public List<string> Forms = new();
    public int Current;
    public GlandStore Gland = new();

    /// <summary>
    /// A normal Shapeshifter who used Last Resort (user, 2026-12-23). They borrow a body without the injector's healing and shop.
    /// Their DNA, faces and adaptations stay with their real body.
    /// </summary>
    public bool Shapeshifter;

    /// <summary>A Shapeshifter who bought Evolution: as strong as an injector user in every body (user, 2026-12-24).</summary>
    public bool Evolved;

    /// <summary>A normal Shapeshifter, with all the weaknesses.</summary>
    public bool Weak => Shapeshifter && !Evolved;

    public FixedPoint2 Dna;
    public HashSet<string> Bought = new();

    /// <summary>What their own body understands and speaks.</summary>
    public HashSet<ProtoId<LanguagePrototype>> Understood = new();
    public HashSet<ProtoId<LanguagePrototype>> Spoken = new();
}

/// <summary>A body with the injector's cells in it.</summary>
[RegisterComponent]
public sealed partial class ChangelingCellsComponent : Component
{
    [ViewVariables] public ChangelingState State = new();
    [ViewVariables] public EntityUid? Implant;
    [ViewVariables] public readonly Dictionary<string, EntityUid> Actions = new();
}

/// <summary>Abilities bought with DNA. Injector users and the normal Shapeshifter share them (user, 2026-12-23).</summary>
[RegisterComponent]
public sealed partial class ChangelingAdaptationsComponent : Component
{
    [ViewVariables] public HashSet<string> Bought = new();
    [ViewVariables] public readonly Dictionary<string, EntityUid> Actions = new();
    [ViewVariables] public string? VoiceName;
    [ViewVariables] public string? VoiceId;
}

/// <summary>The implant the injector puts in: holds the DNA shop and the shape wheel.</summary>
[RegisterComponent]
public sealed partial class ChangelingGlandComponent : Component;

/// <summary>The slug that crawls out after Last Resort. It is also a brain, so a surgeon can put it in a body.</summary>
[RegisterComponent]
public sealed partial class ChangelingSlugComponent : Component
{
    [ViewVariables] public ChangelingState State = new();
    [ViewVariables] public EntityUid? TakeOverAction;
    [ViewVariables] public EntityUid? ChameleonAction;
}
