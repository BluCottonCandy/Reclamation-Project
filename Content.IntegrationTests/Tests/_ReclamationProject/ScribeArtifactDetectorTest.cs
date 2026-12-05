using System.Linq;
using System.Numerics;
using Content.Server.Station.Systems;
using Content.Shared.Beeper.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.ProximityDetection.Components;
using Content.Shared.ProximityDetection.Systems;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class ScribeArtifactDetectorTest
{
    [Test]
    public async Task HandheldTracksTheNearestArtifactWithoutACell()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var locator = em.SpawnEntity("BoSScribeArtifactDetector", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickup(user, locator));
            Assert.That(em.HasComponent<PowerCellSlotComponent>(locator), Is.False);
            Assert.That(em.HasComponent<PowerCellDrawComponent>(locator), Is.False);

            var toggle = em.System<ItemToggleSystem>();
            var detector = em.GetComponent<ProximityDetectorComponent>(locator);
            var beeper = em.GetComponent<BeeperComponent>(locator);
            var proximity = em.System<ProximityDetectionSystem>();
            em.SpawnEntity("AnomalyGravity", map.GridCoords.Offset(new Vector2(1, 0)));
            Assert.That(toggle.TryActivate(locator, user));
            Assert.That(detector.TargetEnt, Is.Null);
            Assert.That(beeper.IsMuted);

            var far = em.SpawnEntity("SimpleXenoArtifactItem", map.GridCoords.Offset(new Vector2(16, 0)));
            proximity.ForceUpdate(locator);
            Assert.That(detector.TargetEnt, Is.EqualTo(far));
            Assert.That(beeper.IsMuted, Is.False);
            var farInterval = beeper.Interval;
            var near = em.SpawnEntity("BoSWarpedRelay", map.GridCoords.Offset(new Vector2(3, 0)));
            proximity.ForceUpdate(locator);
            Assert.That(detector.TargetEnt, Is.EqualTo(near));
            Assert.That(beeper.Interval, Is.LessThan(farInterval));

            Assert.That(toggle.TryDeactivate(locator, user));
            Assert.That(beeper.IsMuted);
            Assert.That(toggle.TryActivate(locator, user));
            Assert.That(detector.TargetEnt, Is.EqualTo(near));
            Assert.That(beeper.IsMuted, Is.False);

            var transform = em.System<SharedTransformSystem>();
            transform.SetCoordinates(near, map.GridCoords.Offset(new Vector2(25, 0)));
            transform.SetCoordinates(far, map.GridCoords.Offset(new Vector2(25, 1)));
            proximity.ForceUpdate(locator);
            Assert.That(detector.TargetEnt, Is.Null);
            Assert.That(beeper.IsMuted);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("BoSScribe")]
    [TestCase("BoSMidScribe")]
    [TestCase("BoSWestScribe")]
    public async Task ScribesReceiveOneDetectorInTheirBag(string role)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var job = pair.Server.ProtoMan.Index<JobPrototype>(role);
            em.System<StationSpawningSystem>().EquipStartingGear(user, job.StartingGear);
            Assert.That(em.System<InventorySystem>().TryGetSlotEntity(user, "back", out var bag));
            var items = em.GetComponent<StorageComponent>(bag!.Value).Container.ContainedEntities;
            Assert.That(items.Count(item => em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID == "BoSScribeArtifactDetector"), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
