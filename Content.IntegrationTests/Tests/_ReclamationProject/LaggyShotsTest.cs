// #Reclamation Project - a player with lag shoots a running target. What hit on their screen has to hit (user, 2026-12-27).
using System.Collections.Generic;
using System.Numerics;
using Content.Client._Misfits.Movement;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.NPC.HTN;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Misfits.Weapons.Ranged.Prediction;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

public sealed class LaggyShotsTest : InteractionTest
{
    private const int Shots = 6;

    private EntityUid _roach;
    private NetEntity _gun;
    private EntityCoordinates _center;
    private float _speed;
    private float _side;
    private int _step;
    /// <summary>Which step the target was at on each server tick, to know what the client saw.</summary>
    private readonly Dictionary<GameTick, int> _steps = new();

    protected override string PlayerPrototype => "MobHuman";

    /// <summary>Lasers: aimed right at the target as it is on the shooter's screen.</summary>
    [TestCase(4, 0f)]
    [TestCase(0, 5f)]
    [TestCase(4, 5f)]
    [TestCase(10, 5f)]
    public async Task LasersHitWhatTheShooterClickedOn(int lag, float speed)
    {
        await Prepare("N14WeaponLaserPistol", speed, 3f);
        var hits = new List<bool>();
        for (var shot = 0; shot < Shots; shot++)
        {
            RequestShootEvent click = null!;
            await Client.WaitPost(() => click = Click(ClientRoach().Coordinates));
            await Run(lag);
            await Send(click);
            await Run(3);
            hits.Add(WasHurt());
            await Next(shot);
        }

        Assert.That(hits, Has.Count.EqualTo(Shots).And.All.True, string.Join(", ", hits));
    }

    /// <summary>A click somewhere else must still miss, however old it is.</summary>
    [TestCase(0)]
    [TestCase(10)]
    public async Task LasersStillMissWhenAimedBadly(int lag)
    {
        await Prepare("N14WeaponLaserPistol", 5f, 3f);
        for (var shot = 0; shot < 3; shot++)
        {
            RequestShootEvent click = null!;
            await Client.WaitPost(() => click = Click(ClientRoach().Coordinates.Offset(new Vector2(0, 1.2f))));
            await Run(lag);
            await Send(click);
            await Run(3);
            Assert.That(WasHurt(), Is.False);
            await Next(shot);
        }
    }

    /// <summary>
    /// Bullets: aimed ahead of the target. The shooter's own game sees the bullet touch it, and says so to the server.
    /// </summary>
    /// <param name="late">Ticks the second message is late by: connections hiccup.</param>
    [TestCase(0, 60f, 0f, 0)]
    [TestCase(0, 60f, 0f, 2)]
    [TestCase(2, 35f, 5f, 0)]
    [TestCase(2, 35f, 5f, 2)]
    [TestCase(2, 60f, 5f, 0)]
    [TestCase(2, 60f, 5f, 1)]
    [TestCase(2, 80f, 5f, 1)]
    [TestCase(8, 60f, 5f, 0)]
    public async Task BulletsHitWhatTheyTouchedOnTheShootersScreen(int lag, float bulletSpeed, float speed, int late)
    {
        await Prepare("N14WeaponPistol9mm", speed, 7f, bulletSpeed);
        var hits = await Shoot(lag, bulletSpeed, late);
        Assert.That(hits, Has.Count.EqualTo(Shots).And.All.True, string.Join(", ", hits));
    }

    /// <summary>The bullet must not be gone, into the wall, before the hit counts.</summary>
    [TestCase(35f)]
    [TestCase(60f)]
    [TestCase(80f)]
    public async Task BulletsHitTargetsWithAWallBehindThem(float bulletSpeed)
    {
        await Prepare("N14WeaponPistol9mm", 5f, 7f, bulletSpeed);
        await Wall(8);
        var hits = await Shoot(2, bulletSpeed, 0);
        Assert.That(hits, Has.Count.EqualTo(Shots).And.All.True, string.Join(", ", hits));
    }

    /// <summary>Whatever the shooter's game says.</summary>
    [TestCase(35f)]
    [TestCase(60f)]
    [TestCase(80f)]
    public async Task BulletsDoNotGoThroughWalls(float bulletSpeed)
    {
        await Prepare("N14WeaponPistol9mm", 5f, 7f, bulletSpeed);
        await Wall(6);
        var hits = await Shoot(2, bulletSpeed, 0);
        Assert.That(hits, Has.Count.EqualTo(Shots).And.All.False, string.Join(", ", hits));
    }

    private async Task Wall(int x)
    {
        for (var y = -4; y <= 4; y++)
        {
            var at = _center.Offset(new Vector2(x, y));
            await SetTile(Plating, SEntMan.GetNetCoordinates(at), MapData.Grid);
            await Server.WaitPost(() =>
            {
                var wall = SEntMan.SpawnEntity("WallSolid", at);
                Assert.That(SEntMan.GetComponent<TransformComponent>(wall).Anchored, Is.True);
            });
        }

        await Run(5);
    }

    private async Task<List<bool>> Shoot(int lag, float bulletSpeed, int late)
    {
        // The last tick it moved in is the one it touched in.
        var flight = (int) MathF.Ceiling(6.7f / (bulletSpeed / STiming.TickRate)) - 1;
        var hits = new List<bool>();
        for (var shot = 0; shot < Shots; shot++)
        {
            RequestShootEvent click = null!;
            PredictedProjectileHitEvent touch = null!;
            var id = 9000 + shot;
            await Client.WaitPost(() =>
            {
                click = Click(ClientRoach().Coordinates);
                click.Coordinates = SEntMan.GetNetCoordinates(At(_steps[click.LastRealTick!.Value] + flight));
                click.Shot = [id];
            });
            for (var tick = 0; tick <= flight + lag + late; tick++)
            {
                if (tick == lag)
                    await Send(click);
                if (tick == flight)
                    await Client.WaitPost(() => touch = Touch(id));
                if (tick == flight + lag + late)
                    await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(touch));
                await Run(1);
            }

            await Run(6);
            hits.Add(WasHurt());
            await Next(shot);
        }

        return hits;
    }

    #region Helpers

    private TransformComponent ClientRoach() => CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(_roach)));

    private bool WasHurt() => SEntMan.Deleted(_roach) || SEntMan.GetComponent<DamageableComponent>(_roach).TotalDamage > 0;

    private RequestShootEvent Click(EntityCoordinates at) => new()
    {
        Gun = _gun,
        Coordinates = CEntMan.GetNetCoordinates(at),
        LastRealTick = CEntMan.System<MisfitsLagCompensationSystem>().GetLastRealTick(),
    };

    private PredictedProjectileHitEvent Touch(int id)
        => new(id, [(SEntMan.GetNetEntity(_roach), CEntMan.System<SharedTransformSystem>().GetMapCoordinates(ClientRoach()))],
            CEntMan.System<MisfitsLagCompensationSystem>().GetLastRealTick());

    private async Task Send(RequestShootEvent click) => await Client.WaitPost(() =>
    {
        CEntMan.RaisePredictiveEvent(click);
        // Let go of the trigger: a pistol fires once a pull.
        CEntMan.RaisePredictiveEvent(new RequestStopShootEvent { Gun = _gun });
    });

    /// <summary>Back and forth past the shooter, 4 tiles each way.</summary>
    private EntityCoordinates At(int step)
    {
        var along = step * _speed / STiming.TickRate % 8f;
        return _center.Offset(new Vector2(_side, along < 4 ? along - 2 : 6 - along));
    }

    private async Task Prepare(string gunId, float speed, float side, float? bulletSpeed = null)
    {
        _speed = speed;
        _side = side;
        await Server.WaitPost(() =>
        {
            _center = SEntMan.GetCoordinates(PlayerCoords);
            _roach = Roach();
            var gun = SEntMan.SpawnEntity(gunId, _center);
            Assert.That(HandSys.TryPickup(SPlayer, gun), Is.True);
            _gun = SEntMan.GetNetEntity(gun);
#pragma warning disable RA0002
            var comp = SEntMan.GetComponent<GunComponent>(gun);
            comp.MinAngle = comp.MaxAngle = comp.AngleIncrease = comp.CurrentAngle = Angle.Zero;
            if (bulletSpeed is { } fast)
                comp.ProjectileSpeed = fast;
            SEntMan.System<GunSystem>().RefreshModifiers((gun, comp));
            Assert.That(comp.MaxAngleModified, Is.EqualTo(Angle.Zero));
            // Pistols start with the slide open.
            if (SEntMan.TryGetComponent<ChamberMagazineAmmoProviderComponent>(gun, out var chamber))
                SEntMan.System<GunSystem>().SetBoltClosed(gun, chamber, true, SPlayer);
#pragma warning restore RA0002
        });
        await Run(60);
        await Server.WaitPost(() => SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true));
        await Client.WaitPost(() => CEntMan.System<SharedCombatModeSystem>().SetInCombatMode(CPlayer, true));
        await Run(5);
    }

    private async Task Run(int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            await Server.WaitPost(() =>
            {
                _step++;
                // Seen by clients in the state of the tick that is about to run.
                _steps[STiming.CurTick] = _step;
                if (!SEntMan.Deleted(_roach))
                    SEntMan.System<SharedTransformSystem>().SetCoordinates(_roach, At(_step));
                // Nothing to stand on here: the recoil would push the shooter away.
                SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(SPlayer, Vector2.Zero);
                SEntMan.System<SharedTransformSystem>().SetCoordinates(SPlayer, _center);
            });
            await RunTicks(1);
        }
    }

    /// <summary>A fresh target for the next shot, at another point of its run.</summary>
    private async Task Next(int shot)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(_roach);
            _roach = Roach();
        });
        await Run(25 + shot);
    }

    private EntityUid Roach()
    {
        var roach = SEntMan.SpawnEntity("N14MobRadroach", At(_step));
        SEntMan.RemoveComponent<HTNComponent>(roach);
        return roach;
    }

    #endregion
}
