using Content.Shared.DoAfter;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Minutemen;

[RegisterComponent]
public sealed partial class ReliefCargoComponent : Component
{
    [DataField] public EntityUid? Origin;
    [DataField] public MapCoordinates DispatchPosition;
    [DataField] public bool Delivered;
}

public sealed class ReliefCargoSystem : EntitySystem
{
    public override void Initialize() =>
        SubscribeLocalEvent<ReliefCargoComponent, ContainerGettingInsertedAttemptEvent>((uid, comp, args) => args.Cancel());
}

[Serializable, NetSerializable]
public enum SettlementVisuals { Ripe }

[Serializable, NetSerializable]
public sealed partial class OutpostRepairDoAfterEvent : SimpleDoAfterEvent;
