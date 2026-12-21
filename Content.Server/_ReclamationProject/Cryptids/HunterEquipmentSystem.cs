using Content.Shared._ReclamationProject.Cryptids;
using Content.Shared.Armor;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class CryptidQuarryComponent : Component
{
    [DataField] public int BountyMultiplier = 1;
}

[RegisterComponent]
public sealed partial class HunterUndertakerRoundComponent : Component { }

[RegisterComponent]
public sealed partial class HunterSilverComponent : Component { }

[RegisterComponent]
public sealed partial class HunterGarmentComponent : Component
{
    [DataField] public float QuarryDamageCoefficient = 0.2f;
}

[RegisterComponent]
public sealed partial class HunterDeputyWeaponComponent : Component { }

[RegisterComponent]
public sealed partial class HunterBladeComponent : Component { }

[RegisterComponent]
public sealed partial class HunterRifleComponent : Component { }

public sealed class HunterEquipmentSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CryptidQuarryComponent, RefreshMovementSpeedModifiersEvent>(OnQuarrySpeed);
        SubscribeLocalEvent<HunterUndertakerRoundComponent, ProjectileHitEvent>(OnUndertakerHit);
        SubscribeLocalEvent<CryptidQuarryComponent, BeforeDamageChangedEvent>(OnQuarryDamage);
        SubscribeLocalEvent<InventoryComponent, BeforeDamageChangedEvent>(OnBypassDamage);
        SubscribeLocalEvent<HunterGarmentComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnProtection, after: [typeof(Content.Server.Armor.ArmorSystem)]);
    }

    private void OnQuarrySpeed(Entity<CryptidQuarryComponent> quarry, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.IgnoreSlowdowns = true;
    }

    private void OnUndertakerHit(Entity<HunterUndertakerRoundComponent> round, ref ProjectileHitEvent args)
    {
        // Recheck each impact so a projectile cannot carry the bypass to another target.
        var projectile = Comp<ProjectileComponent>(round.Owner);
        projectile.IgnoreResistances = HasComp<CryptidQuarryComponent>(args.Target);
    }

    // Only the specifically catalogued encounter variants receive the hunter damage profile.
    private void OnQuarryDamage(EntityUid uid, CryptidQuarryComponent component, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || args.DamageSource is not { } source || !args.Damage.AnyPositive())
            return;

        // Player cryptids have ordinary humanoid fixtures, so the melee radius check cannot identify them.
        if (!TerminatingOrDeleted(source) && MetaData(source).EntityPrototype?.ID == "CryptidSilverCrucifix")
        {
            args.Damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 40 } };
        }
        else if (HasComp<HunterUndertakerRoundComponent>(source))
        {
            args.Damage = new DamageSpecifier { DamageDict = { ["Piercing"] = 200 } };
        }
        else if (HasComp<BlacksmithSilverComponent>(source) ||
            HasComp<HunterSilverComponent>(source) || HasComp<HunterDeputyWeaponComponent>(source) ||
            (TryComp<ProjectileComponent>(source, out var round) && HasComp<HunterDeputyWeaponComponent>(round.Weapon)))
        {
            args.Damage = args.Damage * 2f;
        }
        else if (HasComp<HunterBladeComponent>(source))
        {
            args.Damage = new DamageSpecifier { DamageDict = { ["Slash"] = 72, ["Piercing"] = 8 } };
        }
        else if (TryComp<ProjectileComponent>(source, out var projectile) && HasComp<HunterRifleComponent>(projectile.Weapon))
        {
            args.Damage = new DamageSpecifier { DamageDict = { ["Piercing"] = 60 } };
        }
    }

    private bool FromQuarry(EntityUid? origin, EntityUid? source)
    {
        if (HasComp<CryptidQuarryComponent>(origin))
            return true;

        // A projectile may be supplied as the origin instead of its shooter.
        if (TryComp<ProjectileComponent>(origin, out var projectile))
            return HasComp<CryptidQuarryComponent>(projectile.Shooter);

        if (origin != null)
            return false;

        return HasComp<CryptidQuarryComponent>(source) ||
               TryComp<ProjectileComponent>(source, out var round) && HasComp<CryptidQuarryComponent>(round.Shooter);
    }

    private void OnBypassDamage(Entity<InventoryComponent> victim, ref BeforeDamageChangedEvent args)
    {
        // Bypassing ordinary armor skips DamageModifyEvent. Apply the quarry protection only here
        // for these hits, without re-enabling any other resistance or reducing healing.
        if (!args.IgnoreResistances || args.Cancelled || !args.Damage.AnyPositive() ||
            !FromQuarry(args.Origin, args.DamageSource) ||
            !_inventory.TryGetSlotEntity(victim.Owner, "outerClothing", out var chest) ||
            !TryComp<HunterGarmentComponent>(chest, out var garment))
            return;

        var result = new DamageSpecifier(args.Damage);
        foreach (var (type, amount) in args.Damage.DamageDict)
        {
            if (amount > 0)
                result.DamageDict[type] = amount * garment.QuarryDamageCoefficient;
        }
        args.Damage = result;
    }

    private void OnProtection(EntityUid uid, HunterGarmentComponent component, InventoryRelayedEvent<DamageModifyEvent> ev)
    {
        var wearer = Transform(uid).ParentUid;
        if (!FromQuarry(ev.Args.Origin, ev.Args.DamageSource) ||
            !_inventory.TryGetSlotEntity(wearer, "outerClothing", out var chest) || chest != uid ||
            !TryComp<ArmorComponent>(uid, out var armor))
            return;

        // Replace only this chest piece's contribution, leaving other modifiers intact.
        var result = new DamageSpecifier(ev.Args.Damage);
        foreach (var (type, amount) in ev.Args.Damage.DamageDict)
        {
            if (amount <= 0)
                continue;
            var normal = armor.Modifiers.Coefficients.TryGetValue(type, out var coefficient) ? coefficient : 1f;
            if (normal > component.QuarryDamageCoefficient)
                result.DamageDict[type] = amount * (component.QuarryDamageCoefficient / normal);
        }
        ev.Args.Damage = result;
    }
}
