// #Reclamation Project - the Institute changeling injector (user, 2026-12-22). Last Resort, the headslug, Biodegrade, voice
// mimicry and the stings are adapted from Space Wizards' Changeling (MIT). See SkinWalker-NOTICE.txt.
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingLastResortEvent : InstantActionEvent;
public sealed partial class ChangelingRestoreEvent : InstantActionEvent;
public sealed partial class ChangelingAcidEvent : InstantActionEvent;
public sealed partial class ChangelingSpitEvent : WorldTargetActionEvent;
public sealed partial class ChangelingNeedleEvent : WorldTargetActionEvent;
public sealed partial class ChangelingNeedleDoseEvent : InstantActionEvent;
public sealed partial class ChangelingFillGlandEvent : InstantActionEvent;
public sealed partial class ChangelingSenseEvent : InstantActionEvent;
public sealed partial class ChangelingDrawDnaEvent : EntityTargetActionEvent
{
    /// <summary>No sound, no pain and no message, so the victim never knows (user, 2026-12-24).</summary>
    [DataField]
    public bool Quiet;
}
public sealed partial class ChangelingVoiceEvent : EntityTargetActionEvent;
public sealed partial class ChangelingStealFaceEvent : EntityTargetActionEvent;
public sealed partial class ChangelingMuteStingEvent : EntityTargetActionEvent;
public sealed partial class ChangelingSlowStingEvent : EntityTargetActionEvent;
public sealed partial class ChangelingTakeOverEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class ChangelingTakeOverDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class ChangelingRestoreDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Bought in the DNA shop.</summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class ChangelingBuyAbilityEvent : EntityEventArgs
{
    [DataField(required: true)]
    public string Ability = string.Empty;
}
