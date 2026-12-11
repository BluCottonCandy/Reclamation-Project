// #Reclamation Project - augments: the Arm Laser's weak built-in charge, used when no cell is loaded.
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._ReclamationProject.Cyberware;

public sealed class CyberLaserSelfChargeSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly INetManager _net = default!;

    public const string CellSlot = "gun_magazine";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberLaserComponent, TakeAmmoEvent>(OnTakeAmmo);
        SubscribeLocalEvent<CyberLaserComponent, GetAmmoCountEvent>(OnAmmoCount);
    }

    public bool HasCell(EntityUid laser)
    {
        return _container.TryGetContainer(laser, CellSlot, out var slot) && slot.ContainedEntities.Count > 0;
    }

    private void OnTakeAmmo(Entity<CyberLaserComponent> ent, ref TakeAmmoEvent args)
    {
        // A loaded cell is used the normal way (even when it's flat).
        if (HasCell(ent))
            return;

        var shots = Math.Min(args.Shots, (int) MathF.Floor(ent.Comp.SelfCharge));
        if (shots <= 0)
            return;

        var beam = _proto.Index(ent.Comp.WeakShot);
        for (var i = 0; i < shots; i++)
            args.Ammo.Add((null, beam));

        ent.Comp.SelfCharge -= shots;
        Dirty(ent);
    }

    private void OnAmmoCount(Entity<CyberLaserComponent> ent, ref GetAmmoCountEvent args)
    {
        if (HasCell(ent))
            return;

        args.Count = (int) MathF.Floor(ent.Comp.SelfCharge);
        args.Capacity = (int) ent.Comp.SelfChargeMax;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<CyberLaserComponent>();
        while (query.MoveNext(out var uid, out var laser))
        {
            if (laser.SelfCharge >= laser.SelfChargeMax || laser.SelfRechargeSeconds <= 0)
                continue;

            var before = MathF.Floor(laser.SelfCharge);
            laser.SelfCharge = MathF.Min(laser.SelfChargeMax, laser.SelfCharge + frameTime / laser.SelfRechargeSeconds);
            if (MathF.Floor(laser.SelfCharge) != before)
                Dirty(uid, laser);
        }
    }
}
