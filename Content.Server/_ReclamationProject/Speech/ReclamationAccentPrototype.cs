using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Speech;

/// <summary>
/// #Reclamation Project - an accent somebody can put on (user, 2026-12-28). Server only, because the accents
/// themselves are server components: the window gets its list from the server instead of reading prototypes.
/// </summary>
[Prototype("reclamationAccent")]
public sealed partial class ReclamationAccentPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>What the picker calls it.</summary>
    [DataField(required: true)]
    public LocId Name { get; private set; } = default!;

    /// <summary>Lower sorts earlier in the picker. Plain speech sits at the top.</summary>
    [DataField]
    public int Order { get; private set; }

    /// <summary>What gets put on them. Empty means plain speech.</summary>
    [DataField]
    public ComponentRegistry Components { get; private set; } = new();
}
