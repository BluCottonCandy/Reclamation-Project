using Content.Shared.Inventory;
using Content.Shared.Whitelist;
using Content.Shared.Stacks;
using Robust.Shared.Prototypes;

namespace Content.Server.Storage.Components;

/// <summary>
/// Applies an ongoing pickup area around the attached entity.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class MagnetPickupComponent : Component
{
    [ViewVariables(VVAccess.ReadWrite), DataField("nextScan")]
    [AutoPausedField]
    public TimeSpan NextScan = TimeSpan.Zero;

    /// <summary>
    /// What container slot the magnet needs to be in to work.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField("slotFlags")]
    public SlotFlags SlotFlags = SlotFlags.BELT;

    [ViewVariables(VVAccess.ReadWrite), DataField("range")]
    public float Range = 1f;

    /// <summary>
    /// Optional pickup filter. When omitted, the attached storage whitelist is used.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField("whitelist")]
    public EntityWhitelist? Whitelist;

    /// Null keeps the always-on behavior of ordinary pickup bags.
    [DataField]
    public bool? AutoPickupEnabled;

    [DataField]
    public HashSet<ProtoId<StackPrototype>>? AllowedStacks;
}
