// #Reclamation Project - draws a disguised relay pad as whatever it's disguised as.
using Content.Shared._ReclamationProject.Institute.Relay;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Institute.Comms;

public sealed class InstituteRelayPadDisguiseVisualSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteRelayPadDisguiseComponent, AfterAutoHandleStateEvent>((uid, comp, _) => UpdateLook(uid, comp));
        SubscribeLocalEvent<InstituteRelayPadDisguiseComponent, ComponentStartup>((uid, comp, _) => UpdateLook(uid, comp));
    }

    private void UpdateLook(EntityUid uid, InstituteRelayPadDisguiseComponent comp)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        EntityPrototype? source = null;
        if (comp.Disguise is { } id)
            _proto.TryIndex(id, out source);
        source ??= MetaData(uid).EntityPrototype;

        if (source != null && source.TryGetComponent(out SpriteComponent? look, _factory))
            sprite.CopyFrom(look);
    }
}
