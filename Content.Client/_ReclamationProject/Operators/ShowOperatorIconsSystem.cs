using Content.Client.Overlays;
using Content.Shared._ReclamationProject.Operators;
using Content.Shared.Inventory;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Operators;

public sealed class ShowOperatorIconsSystem : EquipmentHudSystem<ShowOperatorIconsComponent>
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    private static readonly ProtoId<JobIconPrototype> OperatorIcon = "JobIconOperators";

    protected override SlotFlags TargetSlots => SlotFlags.EYES;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OperatorJobMarkerComponent, GetStatusIconsEvent>(OnGetStatusIcons);
    }

    private void OnGetStatusIcons(EntityUid uid, OperatorJobMarkerComponent component, ref GetStatusIconsEvent args)
    {
        if (IsActive && _prototype.TryIndex<JobIconPrototype>(OperatorIcon, out var icon))
            args.StatusIcons.Add(icon);
    }
}
