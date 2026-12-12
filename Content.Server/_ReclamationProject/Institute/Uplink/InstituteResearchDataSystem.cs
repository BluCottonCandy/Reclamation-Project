// #Reclamation Project - physical research points: use the disk in your hand to upload it to your Institute uplink.
using Content.Server.Popups;
using Content.Server.Store.Systems;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Store.Components;

namespace Content.Server._ReclamationProject.Institute.Uplink;

/// <summary>On research data disks: using one in hand uploads it to the user's own Institute uplink.</summary>
[RegisterComponent]
public sealed partial class InstituteResearchDataComponent : Component;

public sealed class InstituteResearchDataSystem : EntitySystem
{
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteResearchDataComponent, UseInHandEvent>(OnUseInHand);
    }

    private void OnUseInHand(Entity<InstituteResearchDataComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;
        args.Handled = true;

        if (FindUplink(args.User) is not { } uplink)
        {
            _popup.PopupEntity(Loc.GetString("institute-research-data-no-uplink"), args.User, args.User);
            return;
        }

        if (!_store.TryAddCurrency((ent.Owner, null), (uplink.Owner, uplink.Comp)))
            return;

        _store.UpdateUserInterface(null, uplink, uplink.Comp);
        _popup.PopupEntity(Loc.GetString("institute-research-data-uploaded"), args.User, args.User);
    }

    /// <summary>The Institute uplink implant in this body, if it has one.</summary>
    public Entity<StoreComponent>? FindUplink(EntityUid body)
    {
        if (!TryComp<ImplantedComponent>(body, out var implanted))
            return null;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (HasComp<InstituteUplinkComponent>(implant) && TryComp<StoreComponent>(implant, out var store))
                return (implant, store);
        }

        return null;
    }
}
