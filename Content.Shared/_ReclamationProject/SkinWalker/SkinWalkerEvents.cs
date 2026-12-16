using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.SkinWalker;

public sealed partial class SkinWalkerFeedEvent : EntityTargetActionEvent;
public sealed partial class SkinWalkerShiftEvent : InstantActionEvent;
public sealed partial class SkinWalkerShopEvent : InstantActionEvent;
public sealed partial class SkinWalkerWakeEvent : InstantActionEvent;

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

public sealed partial class SkinWalkerRegrowEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class SkinWalkerRegrowCompleteEvent : SimpleDoAfterEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyRegrowEvent : EntityEventArgs;
