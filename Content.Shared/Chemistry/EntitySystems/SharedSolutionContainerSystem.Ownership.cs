using System.Collections.Concurrent;
using Content.Shared.Chemistry.Components.SolutionManager;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;

namespace Content.Shared.Chemistry.EntitySystems;

public abstract partial class SharedSolutionContainerSystem
{
    // State requests can run on parallel PVS workers. Only the simulation thread
    // may repair links, touch container slots or queue entity deletion.
    private readonly ConcurrentQueue<EntityUid> _pendingOwnershipChecks = new();

    private void InitializeSolutionOwnership()
    {
        SubscribeLocalEvent<ContainedSolutionComponent, ComponentGetState>(GetContainedState);
        SubscribeLocalEvent<ContainedSolutionComponent, ComponentHandleState>(HandleContainedState);

        if (NetManager.IsServer)
        {
            SubscribeLocalEvent<ContainedSolutionComponent, ComponentStartup>(OnRelationStartup);
            SubscribeLocalEvent<ContainedSolutionComponent, EntGotRemovedFromContainerMessage>(OnSolutionDetached);
        }
    }

    private void GetContainedState(EntityUid uid, ContainedSolutionComponent component, ref ComponentGetState args)
    {
        if (!TryGetNetEntity(component.Container, out var owner) && NetManager.IsServer)
            _pendingOwnershipChecks.Enqueue(uid);

        args.State = new ContainedSolutionState(owner ?? NetEntity.Invalid, component.ContainerName);
    }

    private void HandleContainedState(EntityUid uid, ContainedSolutionComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not ContainedSolutionState state)
            return;

        component.Container = state.Container == NetEntity.Invalid
            ? EntityUid.Invalid
            : EnsureEntity<ContainedSolutionComponent>(state.Container, uid);
        component.ContainerName = state.ContainerName;
    }

    private void OnRelationStartup(EntityUid uid, ContainedSolutionComponent component, ComponentStartup args)
    {
        if (TerminatingOrDeleted(component.Container) || Transform(uid).ParentUid != component.Container)
            _pendingOwnershipChecks.Enqueue(uid);
    }

    private void OnSolutionDetached(EntityUid uid, ContainedSolutionComponent component, EntGotRemovedFromContainerMessage args)
    {
        if (!TerminatingOrDeleted(uid))
            _pendingOwnershipChecks.Enqueue(uid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Removal and reinsertion can happen in one operation. Check the final
        // container before acting, without scanning every solution each tick.
        while (_pendingOwnershipChecks.TryDequeue(out var uid))
        {
            if (TerminatingOrDeleted(uid) || !TryComp<ContainedSolutionComponent>(uid, out var relation))
                continue;

            if (ContainerSystem.TryGetContainingContainer(uid, out var slot))
            {
                if (slot.Owner != relation.Container &&
                    slot is ContainerSlot && slot.ID == $"solution@{relation.ContainerName}" &&
                    !TerminatingOrDeleted(slot.Owner) &&
                    TryComp<SolutionContainerManagerComponent>(slot.Owner, out var manager) &&
                    manager.Containers.Contains(relation.ContainerName))
                {
                    relation.Container = slot.Owner;
                    Dirty(uid, relation);
                }

                continue;
            }

            QueueDel(uid);
        }
    }
}
