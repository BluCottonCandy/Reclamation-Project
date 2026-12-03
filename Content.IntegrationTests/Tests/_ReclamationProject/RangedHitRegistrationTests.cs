using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Movement.Components;
using Content.Server.NPC.HTN;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Damage;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ReclamationProject;

public sealed class RangedHitRegistrationTests : InteractionTest
{
    [Test]
    public async Task MusketShooterSeesConfirmedBeamAndGhoulKeepsHeatDamage()
    {
        var beams = 0;
        void CountBeam(Entity<MetaDataComponent> ent)
        {
            if (ent.Comp.EntityPrototype?.ID == "HitscanEffect")
                beams++;
        }

        EntityUid ghoul = default;
        NetEntity target = default;
        await Server.WaitPost(() =>
        {
            ghoul = SpawnStationaryGhoul();
            target = SEntMan.GetNetEntity(ghoul);
        });
        await RunTicks(5);

        await Client.WaitPost(() => CEntMan.EntityInitialized += CountBeam);
        try
        {
            await Server.WaitAssertion(() =>
            {
                var origin = SEntMan.GetCoordinates(PlayerCoords);
                var gun = SEntMan.SpawnEntity("MinutemenWeaponLaserMusket", origin);
                Assert.That(HandSys.TryPickup(SPlayer, gun), Is.True);
                var beam = ProtoMan.Index<HitscanPrototype>("MinutemenLaserMusketBeam");
                var comp = SEntMan.GetComponent<GunComponent>(gun);
                SEntMan.System<GunSystem>().ChangeTarget(ghoul, comp);
                SEntMan.System<GunSystem>().Shoot(gun, comp, [(null, beam)], origin,
                    SEntMan.GetCoordinates(TargetCoords), out _, SPlayer, userSession: ServerSession);
                Assert.That(SEntMan.GetComponent<DamageableComponent>(ghoul).Damage.DamageDict["Heat"].Float(),
                    Is.GreaterThan(0));
            });
            await RunSeconds(5);
            await Client.WaitAssertion(() =>
            {
                Assert.That(beams, Is.GreaterThan(0), "The shooter must receive the server's beam.");
                var damage = CEntMan.GetComponent<DamageableComponent>(CEntMan.GetEntity(target));
                Assert.That(damage.Damage.DamageDict["Heat"].Float(), Is.GreaterThan(0));
            });
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.GetComponent<DamageableComponent>(ghoul).Damage.DamageDict["Heat"].Float(),
                    Is.GreaterThan(0)));
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.EntityInitialized -= CountBeam);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PhysicalBulletUsesActualContactWithMovingTarget(bool crossesTarget)
    {
        EntityUid ghoul = default;
        await Server.WaitPost(() =>
        {
            ghoul = SpawnStationaryGhoul();
            var current = SEntMan.GetCoordinates(TargetCoords);
            var previous = current.Offset(Vector2.UnitY * 3);
            var history = SEntMan.EnsureComponent<LagCompensationComponent>(ghoul);
            // The previous movement sample lies outside the bullet's path.
            history.Positions.Clear();
            history.Positions.Enqueue((STiming.CurTick, previous, Angle.Zero));

            var origin = SEntMan.GetCoordinates(PlayerCoords);
            var gun = SEntMan.SpawnEntity("N14WeaponSMG10mm", origin);
            Assert.That(HandSys.TryPickup(SPlayer, gun), Is.True);
            var cartridge = SEntMan.SpawnEntity("N14CartridgePistol10", origin);
            var ammo = SEntMan.GetComponent<CartridgeAmmoComponent>(cartridge);
            var aim = crossesTarget ? current : origin.Offset(Vector2.UnitY);
            var shots = SEntMan.System<GunSystem>().Shoot(gun, SEntMan.GetComponent<GunComponent>(gun),
                [(cartridge, ammo)], origin, aim, out _, SPlayer, predictedProjectiles: [1], userSession: ServerSession);
            Assert.That(shots, Has.Count.EqualTo(1));
        });
        await RunTicks(12);
        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.GetComponent<DamageableComponent>(ghoul).TotalDamage.Float();
            Assert.That(damage > 0, Is.EqualTo(crossesTarget));
        });
    }

    private EntityUid SpawnStationaryGhoul()
    {
        var ghoul = SEntMan.SpawnEntity("N14MobGhoulFeral", SEntMan.GetCoordinates(TargetCoords));
        SEntMan.RemoveComponent<HTNComponent>(ghoul);
        return ghoul;
    }
}
