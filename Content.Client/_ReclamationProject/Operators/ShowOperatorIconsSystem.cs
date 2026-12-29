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

    private JobIconPrototype? _sourceIcon;
    private StatusIconData _goggleIcon = default!;

    protected override SlotFlags TargetSlots => SlotFlags.EYES;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OperatorJobMarkerComponent, GetStatusIconsEvent>(OnGetStatusIcons);
    }

    private void OnGetStatusIcons(EntityUid uid, OperatorJobMarkerComponent component, ref GetStatusIconsEvent args)
    {
        if (!IsActive || !_prototype.TryIndex<JobIconPrototype>(OperatorIcon, out var icon))
            return;

        // Keep the stealth exception local to this HUD. Refresh on prototype reload.
        if (!ReferenceEquals(icon, _sourceIcon))
        {
            _sourceIcon = icon;
            _goggleIcon = new StatusIconData
            {
                Icon = icon.Icon,
                Priority = icon.Priority,
                VisibleToGhosts = icon.VisibleToGhosts,
                HideInContainer = icon.HideInContainer,
                HideOnStealth = false,
                ShowTo = icon.ShowTo,
                LocationPreference = icon.LocationPreference,
                Layer = icon.Layer,
                IsShaded = icon.IsShaded,
            };
        }

        args.StatusIcons.Add(_goggleIcon);
    }
}
