using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Shared._ReclamationProject.Pack;

[RegisterComponent]
public sealed partial class PackCrossbowBoltComponent : Component;

public sealed class PackCrossbowBoltSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<PackCrossbowBoltComponent, TakeAmmoEvent>(OnLoadBolt);
    }

    private void OnLoadBolt(EntityUid bolt, PackCrossbowBoltComponent component, TakeAmmoEvent args)
    {
        // Magazine loading asks a loose round to supply itself. Keep this very bolt,
        // including its reservoir, throughout loading and firing.
        if (args.Shots > 0)
            args.Ammo.Add((bolt, EnsureComp<AmmoComponent>(bolt)));
    }
}
