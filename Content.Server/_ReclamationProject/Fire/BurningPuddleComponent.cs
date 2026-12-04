namespace Content.Server._ReclamationProject.Fire;

/// <summary>#Reclamation Project - a fuel puddle that is on fire (see <see cref="PuddleFireSystem"/>).</summary>
[RegisterComponent]
public sealed partial class BurningPuddleComponent : Component
{
    /// <summary>When it next burns fuel, lights the tile and spreads.</summary>
    [ViewVariables] public TimeSpan NextBurn;

    /// <summary>The flame on the tile while it burns.</summary>
    [ViewVariables] public EntityUid? Flame;

    /// <summary>How long it has been burning, in seconds.</summary>
    [ViewVariables] public int Seconds;
}

/// <summary>#Reclamation Project - a fuel container in a fire, about to explode (see <see cref="PuddleFireSystem"/>).</summary>
[RegisterComponent]
public sealed partial class CookingOffComponent : Component
{
    [ViewVariables] public TimeSpan ExplodeAt;
}
