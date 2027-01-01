using Robust.Shared.GameStates;
using Robust.Shared.Physics.Events;

namespace Content.Shared._ReclamationProject.AntAgonizer;

/// <summary>Only commander followers pass through other commander followers.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CommanderFollowerPassComponent : Component;

public sealed class CommanderFollowerPassSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CommanderFollowerPassComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(EntityUid uid, CommanderFollowerPassComponent component, ref PreventCollideEvent args)
    {
        if (HasComp<CommanderFollowerPassComponent>(args.OtherEntity))
            args.Cancelled = true;
    }
}
