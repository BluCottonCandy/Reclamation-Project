using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Lock;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.ScribeResearch;

[RegisterComponent]
public sealed partial class ScribeRelicCaseComponent : Component;

public sealed class ScribeRelicCaseSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeRelicCaseComponent, ContainerGettingInsertedAttemptEvent>(OnStowCase);
        SubscribeLocalEvent<ScribeRelicCaseComponent, ContainerIsInsertingAttemptEvent>(OnLoad);
        SubscribeLocalEvent<ScribeRelicCaseComponent, ContainerIsRemovingAttemptEvent>(OnUnload);
    }

    private void OnStowCase(EntityUid uid, ScribeRelicCaseComponent component, ContainerGettingInsertedAttemptEvent args)
    {
        if (TryComp<StorageComponent>(uid, out var storage) && storage.Container.ContainedEntities.Count > 0
            && !IsHand(args.Container))
            args.Cancel();
    }

    private void OnLoad(EntityUid uid, ScribeRelicCaseComponent component, ContainerIsInsertingAttemptEvent args)
    {
        if (args.Container.ID != StorageComponent.ContainerId)
            return;

        if (Comp<LockComponent>(uid).Locked || _containers.TryGetContainingContainer(uid, out var parent) && !IsHand(parent))
            args.Cancel();
    }

    private void OnUnload(EntityUid uid, ScribeRelicCaseComponent component, ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID == StorageComponent.ContainerId && Comp<LockComponent>(uid).Locked)
            args.Cancel();
    }

    private bool IsHand(BaseContainer container)
    {
        return TryComp<HandsComponent>(container.Owner, out var hands)
            && _hands.TryGetHand(container.Owner, container.ID, out _, hands);
    }
}
