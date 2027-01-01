using Robust.Shared.GameStates;

namespace Content.Shared._ReclamationProject.Operators;

[RegisterComponent, NetworkedComponent]
public sealed partial class ShowOperatorIconsComponent : Component { }

// Granted by the job, independent of the dog tags or Pip-Boy being worn.
[RegisterComponent, NetworkedComponent]
public sealed partial class OperatorJobMarkerComponent : Component { }
