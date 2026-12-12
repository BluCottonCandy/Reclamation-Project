using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Minutemen;

/// <summary>Settlement NPCs use ordinary mob health and can be resuscitated without a player mind.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SettlerHealthComponent : Component;

[ByRefEvent]
public readonly record struct RestraintStartedEvent(EntityUid User);
