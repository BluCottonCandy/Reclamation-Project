// #Reclamation Project - augments: the Cyberneticist trait and the workbenches that list augment recipes.
using Content.Shared.Lathe.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.Cyberware;

/// <summary>Given by the Cyberneticist trait. Lets you craft Normal augments at a workbench.</summary>
[RegisterComponent]
public sealed partial class CyberneticistComponent : Component;

/// <summary>
/// Adds every lathe recipe in <see cref="Categories"/> to this workbench.
/// Anyone can see them, only a character with <see cref="CyberneticistComponent"/> can queue them.
/// </summary>
[RegisterComponent]
public sealed partial class CyberneticistLatheComponent : Component
{
    [DataField(required: true)]
    public List<ProtoId<LatheCategoryPrototype>> Categories = new();

    [DataField]
    public LocId DeniedPopup = "cyber-lathe-denied";

    /// <summary>False on the Institute augment fabricator: no trait needed there (access is checked instead).</summary>
    [DataField]
    public bool RequireTrait = true;
}
