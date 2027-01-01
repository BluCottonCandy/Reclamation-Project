using Content.Server._ReclamationProject.EnergyWeapons;
using Content.Shared._ReclamationProject.Mechanist;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._ReclamationProject.Mechanist;

public sealed class MechanistRobotLaserSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GunComponent, GunHitscanDamageEvent>(OnBeam);
    }

    private void OnBeam(Entity<GunComponent> gun, ref GunHitscanDamageEvent args)
    {
        // Null prevents the gun from adding bonus damage or applying lens effects.
        if (HasComp<MechanistRobotLaserImmunityComponent>(args.Target) &&
            MechanistRobotLaserImmunityComponent.IsLaser(args.Hitscan.ID))
            args.Damage = null;
    }
}
