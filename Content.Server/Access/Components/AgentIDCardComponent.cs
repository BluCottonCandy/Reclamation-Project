namespace Content.Server.Access.Components;

/// <summary>
///     Allows an ID card to copy accesses from other IDs and to change the name, job title and job icon via an interface.
/// </summary>
[RegisterComponent]
public sealed partial class AgentIDCardComponent : Component
{
    [DataField]
    public bool AllowJobIconChange = true;

    /// <summary>#Reclamation Project - off for blank faction tags: they only take a name and rank.</summary>
    [DataField]
    public bool CopyAccess = true;
}
