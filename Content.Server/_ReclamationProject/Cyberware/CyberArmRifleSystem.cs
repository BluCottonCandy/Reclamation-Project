// #Reclamation Project - the arm rifle: each shot takes the next round from its 6-slot inventory
// (a loose round, or the next round out of a magazine / ammo box in there) into the chamber.
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.Audio;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberArmRifleSystem : EntitySystem
{
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly AudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberArmRifleComponent, TakeAmmoEvent>(OnTakeAmmo, before: new[] { typeof(SharedGunSystem) });
        SubscribeLocalEvent<CyberArmRifleComponent, GetAmmoCountEvent>(OnAmmoCount, after: new[] { typeof(SharedGunSystem) });
        SubscribeLocalEvent<CyberArmRifleComponent, GunShotEvent>(OnShot);
    }

    private void OnTakeAmmo(Entity<CyberArmRifleComponent> ent, ref TakeAmmoEvent args)
    {
        if (!TryComp<BallisticAmmoProviderComponent>(ent, out var chamber) || !TryComp<StorageComponent>(ent, out var storage))
            return;

        foreach (var item in new List<EntityUid>(storage.Container.ContainedEntities))
        {
            var need = Math.Min(args.Shots, chamber.Capacity) - chamber.AmmoCount;
            if (need <= 0)
                return;

            if (TryComp<CartridgeAmmoComponent>(item, out var cart) && cart.Spent)
                continue; // an empty casing someone put in: skip it

            var ammo = _gun.DoTakeAmmo(need, item, args.User);
            if (ammo.Count > 0)
                _gun.DoAmmoInsert(ammo, chamber, ent, args.User);
        }
    }

    /// <summary>
    /// The round comes out of the inventory on the server only, so the shooter's own game thinks the rifle is
    /// empty and plays nothing (its empty click is turned off). The server's normal gunshot skips the shooter,
    /// so play it to them here.
    /// </summary>
    private void OnShot(Entity<CyberArmRifleComponent> ent, ref GunShotEvent args)
    {
        if (TryComp<GunComponent>(ent, out var gun) && (gun.SoundGunshotModified ?? gun.SoundGunshot) is { } sound)
            _audio.PlayEntity(sound, Filter.Entities(args.User), ent, true);
    }

    /// <summary>The ammo counter shows the chamber plus every round in the inventory.</summary>
    private void OnAmmoCount(Entity<CyberArmRifleComponent> ent, ref GetAmmoCountEvent args)
    {
        var stored = StoredRounds(ent);
        args.Count += stored;
        args.Capacity = Math.Max(args.Capacity, args.Count);
    }

    public int StoredRounds(EntityUid rifle)
    {
        if (!TryComp<StorageComponent>(rifle, out var storage))
            return 0;

        var total = 0;
        foreach (var item in storage.Container.ContainedEntities)
        {
            if (TryComp<CartridgeAmmoComponent>(item, out var cart))
            {
                if (!cart.Spent)
                    total++;
                continue;
            }

            var count = new GetAmmoCountEvent();
            RaiseLocalEvent(item, ref count);
            total += count.Count;
        }

        return total;
    }
}
