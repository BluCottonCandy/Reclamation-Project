using Content.Shared.Access.Systems;
using Content.Shared.UserInterface;
using Robust.Shared.Network;

namespace Content.Shared._RMC.Vendors;

public abstract partial class SharedCMAutomatedVendorSystem : EntitySystem
{
    [Dependency] protected readonly VendorAccessSystem VendorAccess = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMAutomatedVendorComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
    }

    protected virtual void OnOpenAttempt(Entity<CMAutomatedVendorComponent> vendor, ref ActivatableUIOpenAttemptEvent args)
    {
        // The client does not have authoritative job roles.
        if (_net.IsClient || vendor.Comp.Hacked || VendorAccess.IsAllowed(args.User, vendor))
            return;

        args.Cancel();
    }
}
