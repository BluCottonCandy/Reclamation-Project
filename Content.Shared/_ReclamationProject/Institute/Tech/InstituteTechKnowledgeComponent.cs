using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Institute.Tech;

/// <summary>
/// #Reclamation Project - tells a player's own game that they're in the Institute faction, so a plain human on its staff
/// doesn't see "???". Factions aren't sent to anyone, and this only goes to the person it's on, so nobody else's game
/// knows who is Institute. The server keeps it up to date (InstituteTechKnowledgeSystem).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class InstituteTechKnowledgeComponent : Component
{
    public override bool SendOnlyToOwner => true;
}
