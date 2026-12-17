using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.SkinWalker;

public sealed partial class SkinWalkerFeedEvent : EntityTargetActionEvent;
public sealed partial class SkinWalkerShiftEvent : InstantActionEvent;
public sealed partial class SkinWalkerShopEvent : InstantActionEvent;
public sealed partial class SkinWalkerWakeEvent : InstantActionEvent;
public sealed partial class SkinWalkerRegrowEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class SkinWalkerRegrowCompleteEvent : SimpleDoAfterEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyRegrowEvent : EntityEventArgs;

public sealed partial class SkinWalkerStingEvent : EntityTargetActionEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyStingEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyChameleonEvent : EntityEventArgs;

[Serializable, NetSerializable]
public enum FaceWheelKey : byte { Choose }

[Serializable, NetSerializable]
public sealed class FaceRequest(int index = -1, string name = "", bool forget = false) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
    public readonly string Name = name;
    public readonly bool Forget = forget;
}

[Serializable, NetSerializable]
public sealed class FaceWheelPage(string[] names, int current) : BoundUserInterfaceMessage
{
    public readonly string[] Names = names;
    public readonly int Current = current;
}

[Serializable, NetSerializable]
public sealed partial class SkinWalkerWindupEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class SkinWalkerConsumeEvent : SimpleDoAfterEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyBladeEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyRegenerationEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyArmorEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyHybernateEvent : EntityEventArgs;
