// #Reclamation Project - instant laser tests.
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Client._Misfits.Movement;
using Content.Server._Misfits.Movement;
using Content.Server.Movement.Components;
using Content.Server.NPC.HTN;
using Content.Server.Power.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.Special;
using Content.Shared._Misfits.Special.Components;
using Content.Shared._ReclamationProject.Weapons.Ranged;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Projectiles;
using Content.Shared.Research.Prototypes;
using Content.Shared.Store;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Reflect;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>Lasers hit instantly, start at the shooter, hit what the shooter saw, and light up the room.</summary>
public sealed class LaserHitscanTest : InteractionTest
{
    private const string Musket = "MinutemenWeaponLaserMusket";

    // The default test mob has no combat mode, so it can never shoot.
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task EveryBeamLightsTheRoomAndBoltsKeepTheirDamage()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var hitscan in ProtoMan.EnumeratePrototypes<HitscanPrototype>())
                {
                    Assert.That(hitscan.LightColor, Is.Not.Null, $"{hitscan.ID} has no light");
                    Assert.That(hitscan.Beams, Is.GreaterThan(0), hitscan.ID);
                }

                var factory = SEntMan.ComponentFactory;
                var checkedBolts = 0;
                foreach (var proto in ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (!proto.TryGetComponent<HitscanAmmoComponent>(out var ammo, factory))
                        continue;

                    if (ammo.Proto is not { } beamId)
                        continue;

                    checkedBolts++;
                    var beam = ProtoMan.Index(beamId);
                    var count = 1;
                    var pellet = proto;
                    if (proto.TryGetComponent<ProjectileSpreadComponent>(out var spread, factory))
                    {
                        count = spread.Count;
                        pellet = ProtoMan.Index<EntityPrototype>(spread.Proto);
                        Assert.That(beam.BeamSpread, Is.EqualTo((float) spread.Spread.Degrees).Within(0.01f), proto.ID);
                    }

                    Assert.That(pellet.TryGetComponent<ProjectileComponent>(out var bolt, factory), Is.True, proto.ID);
                    Assert.That(beam.Beams, Is.EqualTo(count), proto.ID);
                    Assert.That(beam.Damage!.GetTotal(), Is.EqualTo(bolt!.Damage.GetTotal()), $"{proto.ID} does different damage as a beam");
                }

                Assert.That(checkedBolts, Is.GreaterThanOrEqualTo(8));
            });
        });
    }

    [TestCase(0.3f)]
    [TestCase(1.2f)]
    [TestCase(1.5f)]
    [TestCase(1.6f)]
    [TestCase(7.3f)]
    [TestCase(20f)]
    public void BeamHasNoGapsAtAnyRange(float distance)
    {
        var parts = BeamParts.Split(distance);
        var reached = 0f;
        foreach (var part in parts.Where(p => p.Kind != BeamParts.Kind.Impact))
        {
            Assert.That(part.Length, Is.GreaterThan(0f));
            Assert.That(part.Center - part.Length / 2f, Is.EqualTo(reached).Within(0.001f), "gap or overlap");
            reached = part.Center + part.Length / 2f;
        }

        Assert.That(reached, Is.GreaterThanOrEqualTo(distance - BeamParts.ImpactHalf - 0.051f), "the beam stops short");
        Assert.That(parts[^1], Is.EqualTo(new BeamParts.Part(BeamParts.Kind.Impact, distance, 1f)));
    }

    [Test]
    public async Task YourOwnBeamIsDrawnAtOnceFromYouAndOnlyOnce()
    {
        EntityUid ghoul = default;
        NetEntity netGun = default;
        await Server.WaitPost(() =>
        {
            ghoul = SpawnGhoul(SEntMan.GetCoordinates(TargetCoords));
            // One-handed, so it fires without being wielded.
            var gun = SEntMan.SpawnEntity("N14WeaponLaserPistol", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(HandSys.TryPickup(SPlayer, gun), Is.True);
            netGun = SEntMan.GetNetEntity(gun);
        });
        // Picking a gun up starts its firing cooldown.
        await RunSeconds(2);
        await Server.WaitPost(() => SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true));
        await Client.WaitPost(() => CEntMan.System<SharedCombatModeSystem>().SetInCombatMode(CPlayer, true));

        var pieces = new List<EntityUid>();
        void Track(Entity<MetaDataComponent> ent)
        {
            if (ent.Comp.EntityPrototype?.ID == "HitscanEffect")
                pieces.Add(ent);
        }

        await Client.WaitPost(() => CEntMan.EntityInitialized += Track);
        try
        {
            var drawn = 0;
            await Client.WaitAssertion(() =>
            {
                var guns = CEntMan.System<Content.Client.Weapons.Ranged.Systems.GunSystem>();
                var xforms = CEntMan.System<SharedTransformSystem>();
                var target = CEntMan.GetNetEntity(CEntMan.GetEntity(SEntMan.GetNetEntity(ghoul)));

                var clientGun = CEntMan.GetEntity(netGun);
                var gunComp = CEntMan.GetComponent<GunComponent>(clientGun);
                var ammo = new GetAmmoCountEvent();
                CEntMan.EventBus.RaiseLocalEvent(clientGun, ref ammo);
                var state = $"combat {CEntMan.System<SharedCombatModeSystem>().IsInCombatMode(CPlayer)}, held {guns.TryGetGun(CPlayer, out var held, out _)} {held == clientGun}, ammo {ammo.Count}, wait {gunComp.NextFire - CTiming.CurTime}, predict {gunComp.PredictProjectiles}, first {CTiming.IsFirstTimePredicted}, session {ClientSession.AttachedEntity} {CPlayer}, rate {gunComp.FireRateModified}";
                guns.ShootRequested(netGun, TargetCoords, target, null, ClientSession);
                CEntMan.RaisePredictiveEvent(new RequestShootEvent
                {
                    Gun = netGun,
                    Coordinates = TargetCoords,
                    Target = target,
                    LastRealTick = CEntMan.System<MisfitsLagCompensationSystem>().GetLastRealTick(),
                });

                // Before the server has heard about the shot at all.
                drawn = pieces.Count;
                Assert.That(drawn, Is.GreaterThan(0), "the beam waited for the server: " + state + $", shots {gunComp.ShotCounter}, next {gunComp.NextFire - CTiming.CurTime}");
                var player = xforms.GetWorldPosition(CPlayer);
                Assert.Multiple(() =>
                {
                    foreach (var piece in pieces)
                    {
                        Assert.That(CEntMan.TryGetComponent<PointLightComponent>(piece, out var light), Is.True, "unlit piece");
                        Assert.That(light!.Radius, Is.EqualTo(5f));
                        Assert.That(light.Color, Is.EqualTo(Color.Red));
                    }

                    var first = pieces.Min(p => (xforms.GetWorldPosition(p) - player).Length() - CEntMan.GetComponent<SpriteComponent>(p).Scale.X / 2f);
                    Assert.That(first, Is.LessThanOrEqualTo(0.05f), "the beam starts away from the player");
                });
            });

            await RunTicks(10);
            Assert.That(pieces, Has.Count.EqualTo(drawn), "the server's copy was drawn as well");
            await Server.WaitAssertion(() => Assert.That(Heat(ghoul), Is.GreaterThan(0f), "the shot didn't hit"));
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.EntityInitialized -= Track);
        }
    }

    [Test]
    public async Task ReflectionsAndRobotMissesAreDrawn()
    {
        var starts = new List<Vector2>();
        void Track(Entity<MetaDataComponent> ent)
        {
            if (ent.Comp.EntityPrototype?.ID == "HitscanEffect")
                starts.Add(CEntMan.System<SharedTransformSystem>().GetWorldPosition(ent));
        }

        await Client.WaitPost(() => CEntMan.EntityInitialized += Track);
        try
        {
            // A robot's shot that hits nothing.
            await Server.WaitPost(() => FireFrom(SEntMan.GetCoordinates(TargetCoords), Musket, session: false));
            await RunTicks(5);
            var missed = starts.Count;
            Assert.That(missed, Is.GreaterThan(5), "a miss wasn't drawn along its whole path");

            EntityUid ghoul = default;
            await Server.WaitAssertion(() =>
            {
                ghoul = SpawnGhoul(SEntMan.GetCoordinates(TargetCoords));
                var reflect = SEntMan.EnsureComponent<ReflectComponent>(ghoul);
                reflect.ReflectProb = 1f;
                reflect.MinReflectProb = 1f;
                reflect.Innate = true;
                FireFrom(SEntMan.GetCoordinates(TargetCoords), Musket, session: false);
                Assert.That(Heat(ghoul), Is.Zero, "the reflected beam still hurt");
            });
            await RunTicks(5);

            // One short beam to the ghoul, then a long one away from it.
            Assert.That(starts, Has.Count.GreaterThan(missed + 3), "the reflected beam wasn't drawn");
        }
        finally
        {
            await Client.WaitPost(() => CEntMan.EntityInitialized -= Track);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ShotsHitWhereTheShooterSawTheTarget(bool wasInTheWay)
    {
        await Server.WaitAssertion(() =>
        {
            var inTheWay = SEntMan.GetCoordinates(TargetCoords);
            var aside = inTheWay.Offset(Vector2.UnitY * 1.4f);
            var ghoul = SpawnGhoul(wasInTheWay ? aside : inTheWay);

            // What the shooter's screen showed.
            var seen = STiming.CurTick - 3;
            var history = SEntMan.EnsureComponent<LagCompensationComponent>(ghoul);
            history.Positions.Clear();
            history.Positions.Enqueue((seen, wasInTheWay ? inTheWay : aside, Angle.Zero));
            history.Positions.Enqueue((STiming.CurTick, wasInTheWay ? aside : inTheWay, Angle.Zero));
            SEntMan.System<ServerMisfitsLagCompensationSystem>().SetLastRealTick(ServerSession.UserId, seen);

            FireFrom(inTheWay, Musket);
            Assert.That(Heat(ghoul) > 0f, Is.EqualTo(wasInTheWay));
        });
    }

    [Test]
    public async Task LaserShotgunAndRobotLasersFireBeams()
    {
        await Server.WaitAssertion(() =>
        {
            var origin = SEntMan.GetCoordinates(PlayerCoords);
            foreach (var id in new[] { "MinutemenWeaponLaserShotgun", "WeaponEnergyShotgun", "N14MobRobotProtectronPoliceHostile" })
            {
                var gun = SEntMan.SpawnEntity(id, origin);
                var ev = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), origin, SPlayer);
                SEntMan.EventBus.RaiseLocalEvent(gun, ev);
                Assert.That(ev.Ammo, Has.Count.EqualTo(1), id);
                Assert.That(ev.Ammo[0].Shootable, Is.InstanceOf<HitscanPrototype>(), $"{id} still fires a bolt");
                Assert.That(ev.Ammo[0].Entity, Is.Null, id);
                SEntMan.DeleteEntity(gun);
            }

            // The whole blast lands up close: five beams of 15.
            var ghoul = SpawnGhoul(SEntMan.GetCoordinates(TargetCoords));
            var before = Heat(ghoul);
            FireFrom(SEntMan.GetCoordinates(TargetCoords), "MinutemenWeaponLaserShotgun");
            Assert.That(Heat(ghoul) - before, Is.GreaterThan(30f));
        });
    }

    [Test]
    public async Task LaserGatlingNeedsNoSpinUp()
    {
        EntityUid gatling = default;
        bool Blocked()
        {
            var ev = new ShotAttemptedEvent { User = SPlayer, Used = (gatling, SEntMan.GetComponent<GunComponent>(gatling)) };
            SEntMan.EventBus.RaiseLocalEvent(gatling, ref ev);
            return ev.Cancelled;
        }

        await Server.WaitAssertion(() =>
        {
            gatling = SEntMan.SpawnEntity("N14WeaponLaserGatling", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(SEntMan.GetComponent<GunComponent>(gatling).FireRateModified, Is.EqualTo(8f));
            Assert.That(SEntMan.HasComponent<MinigunToggleComponent>(gatling), Is.False);
            Assert.That(SEntMan.HasComponent<ItemToggleComponent>(gatling), Is.False);

            // The 2.5 second grip delay after picking it up stays.
            Assert.That(HandSys.TryPickupAnyHand(SPlayer, gatling, checkActionBlocker: false), Is.True);
            Assert.That(Blocked(), Is.True, "it can fire before you have a grip on it");
        });

        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blocked(), Is.False, "it still can't fire after the grip delay");
            Assert.That(SEntMan.GetComponent<GunComponent>(gatling).FireRateModified, Is.EqualTo(8f));
        });
    }

    [Test]
    public async Task LaserGatlingSlowsOnlyWhileFiring()
    {
        EntityUid gatling = default;
        float ServerSpeed() => SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer).SprintSpeedModifier;
        float ClientSpeed() => CEntMan.GetComponent<MovementSpeedModifierComponent>(CPlayer).SprintSpeedModifier;
        void Fire()
        {
            var gun = SEntMan.GetComponent<GunComponent>(gatling);
            SEntMan.System<GunSystem>().AttemptShoot(SPlayer, gatling, gun, SEntMan.GetCoordinates(TargetCoords));
            Assert.That(SEntMan.GetComponent<FiringSlowdownComponent>(gatling).Shooter, Is.EqualTo(SPlayer), "it didn't fire");
        }

        async Task PickUp(int strength)
        {
            await Server.WaitAssertion(() =>
            {
                SEntMan.EnsureComponent<SpecialComponent>(SPlayer);
                Assert.That(SEntMan.System<SharedSpecialSystem>().TrySetBase(SPlayer, SpecialStat.Strength, strength), Is.True);
                Assert.That(HandSys.TryPickupAnyHand(SPlayer, gatling, checkActionBlocker: false), Is.True);
            });
            await RunSeconds(3);
        }

        await Server.WaitPost(() =>
        {
            gatling = SEntMan.SpawnEntity("N14WeaponLaserGatling", SEntMan.GetCoordinates(PlayerCoords));
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await Client.WaitPost(() => CEntMan.System<SharedCombatModeSystem>().SetInCombatMode(CPlayer, true));
        var free = ServerSpeed();
        await PickUp(5);
        var held = ServerSpeed();
        Assert.That(held, Is.EqualTo(free * 0.9f).Within(0.001f), "only the normal held slowdown applies before firing");

        // Your own game slows you at once, without waiting for the server.
        await Client.WaitAssertion(() =>
        {
            var netGun = SEntMan.GetNetEntity(gatling);
            CEntMan.System<Content.Client.Weapons.Ranged.Systems.GunSystem>().ShootRequested(netGun, TargetCoords, null, null, ClientSession);
            CEntMan.RaisePredictiveEvent(new RequestShootEvent
            {
                Gun = netGun,
                Coordinates = TargetCoords,
                LastRealTick = CEntMan.System<MisfitsLagCompensationSystem>().GetLastRealTick(),
            });
            Assert.That(ClientSpeed(), Is.EqualTo(held * 0.1f).Within(0.001f), "the slowdown isn't predicted");
        });

        // Stays slowed between shots, on both sides.
        for (var i = 0; i < 6; i++)
        {
            await RunSeconds(0.2f);
            Assert.That(ServerSpeed(), Is.EqualTo(held * 0.1f).Within(0.001f), $"not slowed after shot {i}");
            Assert.That(ClientSpeed(), Is.EqualTo(held * 0.1f).Within(0.001f), $"client not slowed after shot {i}");
            await Server.WaitAssertion(Fire);
        }

        await RunSeconds(1);
        Assert.That(ServerSpeed(), Is.EqualTo(held).Within(0.001f), "still slowed after firing stopped");
        Assert.That(ClientSpeed(), Is.EqualTo(held).Within(0.001f), "client still slowed after firing stopped");

        // Dropped in the middle of firing.
        await Server.WaitAssertion(() =>
        {
            Fire();
            Assert.That(ServerSpeed(), Is.EqualTo(held * 0.1f).Within(0.001f));
            Assert.That(HandSys.TryDrop(SPlayer, gatling, checkActionBlocker: false), Is.True);
            Assert.That(ServerSpeed(), Is.EqualTo(free).Within(0.001f), "still slowed after dropping it");
        });
        await RunTicks(5);
        Assert.That(ClientSpeed(), Is.EqualTo(free).Within(0.001f), "client still slowed after dropping it");

        await PickUp(10);
        var strong = ServerSpeed();
        await Server.WaitAssertion(() =>
        {
            Fire();
            Assert.That(ServerSpeed(), Is.EqualTo(strong).Within(0.001f), "Strength 10 was slowed");
            Assert.That(strong, Is.GreaterThanOrEqualTo(held));
        });
    }

    [Test]
    public async Task PortedGunsFireEveryModeAndSwitch()
    {
        await Server.WaitAssertion(() =>
        {
            var origin = SEntMan.GetCoordinates(PlayerCoords);
            var expected = new Dictionary<string, (string Name, float Damage)[]>
            {
                ["WeaponEnergyMagnum"] = [("RPMagnumBeam", 36), ("RPMagnumPiercingBeam", 24), ("BulletDisabler", 0)],
                ["WeaponTemperatureGun"] = [("BoltTempgunCold", 20), ("BoltTempgunHot", 20)],
                ["WeaponLaserCannonXenoborg"] = [("RPXenoborgHeavyBeam", 38)],
                ["WeaponEnergyShotgun"] = [("RPLaserSpreadNarrow", 20), ("BulletDisablerSmgSpread", 0)],
            };

            foreach (var (id, modes) in expected)
            {
                var gun = SEntMan.SpawnEntity(id, origin);
                Assert.That(SEntMan.HasComponent<BatterySelfRechargerComponent>(gun),
                    Is.EqualTo(id is "WeaponEnergyMagnum" or "WeaponLaserCannonXenoborg"), id);

                foreach (var (name, damage) in modes)
                {
                    var ev = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), origin, SPlayer);
                    SEntMan.EventBus.RaiseLocalEvent(gun, ev);
                    Assert.That(ev.Ammo, Has.Count.EqualTo(1), $"{id} {name}");
                    if (ev.Ammo[0].Shootable is HitscanPrototype beam)
                    {
                        Assert.That(beam.ID, Is.EqualTo(name));
                        Assert.That(beam.Damage!.GetTotal().Float(), Is.EqualTo(damage));
                    }
                    else
                    {
                        var bolt = ev.Ammo[0].Entity!.Value;
                        Assert.That(SEntMan.GetComponent<MetaDataComponent>(bolt).EntityPrototype!.ID, Is.EqualTo(name));
                        if (damage > 0)
                            Assert.That(SEntMan.GetComponent<ProjectileComponent>(bolt).Damage.GetTotal().Float(), Is.EqualTo(damage));
                        SEntMan.DeleteEntity(bolt);
                    }

                    SEntMan.EventBus.RaiseLocalEvent(gun, new ActivateInWorldEvent(SPlayer, gun, true));
                }

                SEntMan.DeleteEntity(gun);
            }
        });
    }

    [Test]
    public async Task PiercingModeGoesThroughWindowsAndNothingElseDoes()
    {
        await Server.WaitAssertion(() =>
        {
            var at = SEntMan.GetCoordinates(TargetCoords).Offset(Vector2.UnitX * 2f);
            var ghoul = SpawnGhoul(at);
            SEntMan.SpawnEntity("ReinforcedWindow", SEntMan.GetCoordinates(TargetCoords));

            FireFrom(at, "WeaponEnergyMagnum");
            Assert.That(Heat(ghoul), Is.Zero, "the normal beam went through the window");
            FireFrom(at, "WeaponEnergyMagnum", 1);
            Assert.That(Heat(ghoul), Is.GreaterThan(0f), "the piercing beam was stopped by the window");
        });
    }

    [Test]
    public async Task PulseDoublesAgainstMachinesOnly()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(ProtoMan.Index<HitscanPrototype>("RPPulseBeam").Damage!.GetTotal().Float(), Is.EqualTo(24f));
            foreach (var id in new[] { "N14PulseEnergyCell", "N14PulseMicrofusionCell" })
            {
                Assert.That(ProtoMan.Index<EntityPrototype>(id).TryGetComponent<HitscanBatteryAmmoProviderComponent>(out var cell, SEntMan.ComponentFactory));
                Assert.That(cell!.Prototype, Is.EqualTo("RPPulseBeam"), id);
            }

            var at = SEntMan.GetCoordinates(TargetCoords);
            foreach (var (id, machine) in new[] { ("N14MobRobotProtectronHostile", true), ("N14WeaponTurretRaider", true), ("N14MobGhoulFeral", false) })
            {
                var target = SEntMan.SpawnEntity(id, at);
                SEntMan.RemoveComponent<HTNComponent>(target);
                Assert.That(SEntMan.HasComponent<MachineTargetComponent>(target), Is.EqualTo(machine), id);

                FireFrom(at, "N14WeaponPulsePistol");
                var hit = SEntMan.GetComponent<DamageableComponent>(target).TotalDamage.Float();
                SEntMan.RemoveComponent<MachineTargetComponent>(target);
                FireFrom(at, "N14WeaponPulsePistol");
                var plain = SEntMan.GetComponent<DamageableComponent>(target).TotalDamage.Float() - hit;
                Assert.That(plain, Is.GreaterThan(0f), id);
                if (machine)
                    Assert.That(hit, Is.GreaterThan(plain * 1.5f), $"{id}: {hit} against {plain}");
                else
                    Assert.That(hit, Is.EqualTo(plain).Within(0.1f), id);
                SEntMan.DeleteEntity(target);
            }
        });
    }

    [Test]
    public async Task WizdenGunsAreAdminOnly()
    {
        await Server.WaitAssertion(() =>
        {
            var sold = ProtoMan.EnumeratePrototypes<ListingPrototype>()
                .Where(l => l.Categories.Contains("InstituteWeapons") && l.ProductEntity != null)
                .Select(l => l.ProductEntity!.Value.Id).ToHashSet();
            var made = ProtoMan.EnumeratePrototypes<LatheRecipePrototype>()
                .Where(r => r.ID.StartsWith("N14BPBoS") && r.Result != null)
                .Select(r => r.Result!.Value.Id).ToHashSet();
            var guns = new[]
            {
                "WeaponLaserCarbine", "WeaponLaserSvalinn", "WeaponAdvancedLaser", "WeaponLaserCannon", "WeaponXrayCannon",
                "WeaponPulsePistol", "WeaponPulseCarbine", "WeaponPulseRifle", "WeaponEnergyShotgun", "WeaponTeslaGun",
                "WeaponEnergyMagnum", "WeaponTemperatureGun", "WeaponLaserCannonXenoborg",
            };

            Assert.That(guns.Where(id => sold.Contains(id) || made.Contains(id)), Is.Empty);
        });
    }

    private void FireFrom(EntityCoordinates at, string gunId, int mode = 0, bool session = true)
    {
        var origin = SEntMan.GetCoordinates(PlayerCoords);
        var gun = SEntMan.SpawnEntity(gunId, origin);
        for (var i = 0; i < mode; i++)
            SEntMan.EventBus.RaiseLocalEvent(gun, new ActivateInWorldEvent(SPlayer, gun, true));
        var comp = SEntMan.GetComponent<GunComponent>(gun);
        var ev = new TakeAmmoEvent(1, new List<(EntityUid? Entity, IShootable Shootable)>(), origin, SPlayer);
        SEntMan.EventBus.RaiseLocalEvent(gun, ev);
        Assert.That(ev.Ammo, Has.Count.EqualTo(1));
#pragma warning disable RA0002
        comp.MinAngleModified = Angle.Zero;
        comp.MaxAngleModified = Angle.Zero;
        comp.CurrentAngle = Angle.Zero;
#pragma warning restore RA0002
        SEntMan.System<GunSystem>().Shoot(gun, comp, ev.Ammo, origin, at, out _, SPlayer, userSession: session ? ServerSession : null);
    }

    private float Heat(EntityUid uid) => SEntMan.GetComponent<DamageableComponent>(uid).Damage.DamageDict["Heat"].Float();

    private EntityUid SpawnGhoul(EntityCoordinates at)
    {
        var ghoul = SEntMan.SpawnEntity("N14MobGhoulFeral", at);
        SEntMan.RemoveComponent<HTNComponent>(ghoul);
        return ghoul;
    }
}
