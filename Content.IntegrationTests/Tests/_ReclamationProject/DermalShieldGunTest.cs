using System.Collections.Generic;
using System.Numerics;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared._Misfits.CCVar;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Throwing;
using Robust.Shared.Containers;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - Dermal Shields against real gunfire: a bullet fired at the wearer from the front is blocked.
/// </summary>
[TestFixture]
public sealed class DermalShieldGunTest
{
    [Test]
    public async Task RealBulletFromTheFrontIsBlocked()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var cfg = pair.Server.ResolveDependency<IConfigurationManager>();
        EntityUid target = default, shooter = default;
        CyberDermalShieldComponent shield = default!;
        List<EntityUid> bullets = default!;

        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            cfg.SetCVar(PerformanceCVars.GunPrediction, false);
            target = em.SpawnEntity("MobHuman", map.GridCoords);
            var aug = em.System<SharedSubdermalImplantSystem>().AddImplant(target, "RPAugDermalShieldsAdv")!.Value;
            shield = em.GetComponent<CyberDermalShieldComponent>(aug);
            Assert.That(em.GetComponent<CyberAugmentComponent>(aug).Active, "the shield isn't switched on after fitting");

            var facing = em.System<SharedTransformSystem>().GetWorldRotation(target).ToWorldVec();
            shooter = em.SpawnEntity("MobHuman", map.GridCoords.Offset(facing * 4));
            var gun = em.SpawnEntity("N14WeaponRifle556R91", map.GridCoords.Offset(facing * 4));
            Assert.That(em.System<SharedHandsSystem>().TryPickup(shooter, gun));
            var ammo = em.SpawnEntity("N14Cartridge556Rifle", map.GridCoords.Offset(facing * 4));
            var gunComp = em.GetComponent<GunComponent>(gun);
            pair.Server.ResolveDependency<Robust.Shared.Random.IRobustRandom>().SetSeed(73421);
            bullets = em.System<GunSystem>().Shoot(gun, gunComp,
                new List<(EntityUid?, IShootable)> { (ammo, em.GetComponent<CartridgeAmmoComponent>(ammo)) },
                map.GridCoords.Offset(facing * 4), map.GridCoords, out _, shooter)!;
            Assert.That(bullets, Has.Count.EqualTo(1));
        });

        await pair.RunTicksSync(60);
        await pair.Server.WaitAssertion(() =>
        {
            var bullet = bullets[0];
            var bulletInfo = em.EntityExists(bullet)
                ? $"bullet at {em.System<SharedTransformSystem>().GetWorldPosition(bullet)}, shooter now {em.GetComponentOrNull<Content.Shared.Projectiles.ProjectileComponent>(bullet)?.Shooter}"
                : "bullet gone";
            Assert.That(shield.Charges, Is.EqualTo(5), $"the bullet never reached the shield ({bulletInfo}; target at {em.System<SharedTransformSystem>().GetWorldPosition(target)}, damage {em.GetComponent<DamageableComponent>(target).TotalDamage})");
            Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage, Is.EqualTo(FixedPoint2.Zero),
                "a bullet from the front got through the dermal shield");
            Assert.That(em.GetComponent<DamageableComponent>(shooter).TotalDamage, Is.EqualTo(FixedPoint2.Zero),
                "the bounce should glance off to the side, not straight back into the shooter");
        });

        await pair.Server.WaitPost(() => cfg.SetCVar(PerformanceCVars.GunPrediction, true));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ThrownSpearFromTheFrontBouncesOff()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid target = default, spear = default;
        CyberDermalShieldComponent shield = default!;

        await pair.RunTicksSync(30);
        await pair.Server.WaitAssertion(() =>
        {
            target = em.SpawnEntity("MobHuman", map.GridCoords);
            var aug = em.System<SharedSubdermalImplantSystem>().AddImplant(target, "RPAugDermalShieldsAdv")!.Value;
            shield = em.GetComponent<CyberDermalShieldComponent>(aug);

            var facing = em.System<SharedTransformSystem>().GetWorldRotation(target).ToWorldVec();
            var thrower = em.SpawnEntity("MobHuman", map.GridCoords.Offset(facing * 3));
            spear = em.SpawnEntity("Spear", map.GridCoords.Offset(facing * 2));
            em.System<ThrowingSystem>().TryThrow(spear, -facing * 4, 12f, thrower, recoil: false);
        });

        await pair.RunTicksSync(60);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(shield.Charges, Is.EqualTo(5), "the spear never reached the shield");
            Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage, Is.EqualTo(FixedPoint2.Zero),
                "a thrown spear from the front got through the dermal shield");
            Assert.That(em.System<SharedContainerSystem>().IsEntityInContainer(spear), Is.False, "the spear stuck in");
        });

        await pair.CleanReturnAsync();
    }
}
