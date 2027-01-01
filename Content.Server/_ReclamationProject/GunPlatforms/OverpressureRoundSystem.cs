// #Reclamation Project - overpressure rounds kick harder than the normal load, in any gun of that calibre.
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._ReclamationProject.GunPlatforms;

public sealed class OverpressureRoundSystem : EntitySystem
{
    [Dependency] private readonly SharedGunSystem _guns = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OverpressureRoundComponent, AmmoShotEvent>(OnShot);
    }

    private void OnShot(Entity<OverpressureRoundComponent> round, ref AmmoShotEvent args)
    {
        // One shell is one kick, however many pellets came out of it.
        if (args.FiredProjectiles.Count == 0
            || !TryComp<ProjectileComponent>(args.FiredProjectiles[0], out var bullet)
            || bullet.Weapon is not { } weapon
            || !TryComp<GunComponent>(weapon, out var gun))
            return;

        _guns.AddClimb((weapon, gun), round.Comp.Kick);
    }
}
