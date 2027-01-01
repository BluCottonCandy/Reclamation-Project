// #Reclamation Project - armour-piercing and hollow-point rounds for any gun of that calibre.
using Content.Server._Misfits.Weapons;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Armor;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;

namespace Content.Server._ReclamationProject.GunPlatforms;

public sealed class SpecialRoundSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;

    public override void Initialize()
    {
        base.Initialize();
        // After range has taken its share, so a round is not at full strength across the map.
        SubscribeLocalEvent<SpecialRoundComponent, ProjectileHitEvent>(OnHit, after: new[] { typeof(BallisticDamageFalloffSystem) });
    }

    private void OnHit(Entity<SpecialRoundComponent> round, ref ProjectileHitEvent args)
    {
        if (!HasComp<MobStateComponent>(args.Target))
            return;

        var armoured = _inventory.TryGetSlotEntity(args.Target, "outerClothing", out var worn) && HasComp<ArmorComponent>(worn);
        args.Damage *= armoured ? round.Comp.Armoured : round.Comp.Bare;
    }
}
