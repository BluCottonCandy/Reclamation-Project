// #Reclamation Project - augments: components an augment puts on the body while it works (server only).
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Cyberware;

[RegisterComponent]
public sealed partial class CyberGrantComponentsComponent : Component
{
    /// <summary>Put on the body while the augment works (skipped if the body already has one).</summary>
    [DataField(required: true)]
    public ComponentRegistry Components = new();

    /// <summary>The ones really added, taken off again when it stops.</summary>
    [DataField]
    public List<string> Added = new();
}
