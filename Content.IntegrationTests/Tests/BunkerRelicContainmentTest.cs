using Content.Server._Reclamation.Bunkers;
using Content.Server._ReclamationProject.ScribeResearch;
using Content.Server.Xenoarchaeology.Equipment.Components;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests;

[TestFixture]
public sealed class BunkerRelicContainmentTest
{
    [Test]
    public async Task SavingContainsStoredRelicsAndRestoringContainsLegacyRelics()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var bunker = em.System<PersonalBunkerSystem>();
            var artifacts = em.System<ArtifactSystem>();
            var containers = em.System<SharedContainerSystem>();
            var maps = em.System<SharedMapSystem>();
            for (var x = 0; x <= 1; x++)
            for (var y = -3; y <= 0; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), new Tile(1));

            EntityUid Spawn(string id) => em.SpawnEntity(id, new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            var loose = Spawn("BoSSuspiciousMachine");
            var relic = em.GetComponent<ScribeRelicComponent>(loose);
            var artifact = em.GetComponent<ArtifactComponent>(loose);
            artifacts.AdjustConsumedPoints(loose, 1500, artifact);
            var emitter = Spawn("BoSScribeRelicRadiation");
            Assert.That(containers.Insert(emitter, containers.GetContainer(loose, "relic-radiation")));
            relic.RadiationEmitter = emitter;

            var stored = Spawn("BoSWarpedRelay");
            var carrier = Spawn("BoSScribeRelicCase");
            Assert.That(containers.Insert(stored, em.GetComponent<StorageComponent>(carrier).Container));
            var player = Spawn("MobHuman");
            var carried = Spawn("BoSTelemetryUnit");
            em.EnsureComponent<ScribeRelicProtectionComponent>(player);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(player, carried));

            bunker.PrepareRoomContentsForSave(map.Grid, occupied: true);
            Assert.That(artifact.Contained);
            Assert.That(em.GetComponent<ArtifactComponent>(stored).Contained);
            Assert.That(em.GetComponent<ArtifactComponent>(carried).Contained, Is.False);
            Assert.That(em.EntityExists(emitter), Is.False);
            Assert.That(artifact.ConsumedPoints, Is.EqualTo(1500));
            Assert.That(artifacts.ExtractResearchPoints(loose), Is.Zero);
            Assert.That(artifacts.ForceActivateArtifact(loose), Is.False);

            // A legacy save can include a live relic in mid-scan with only the scanner-side reference.
            var legacy = Spawn("BoSTelemetryUnit");
            var scanner = Spawn("BoSScribeFieldScanner");
            em.EnsureComponent<ActiveArtifactAnalyzerComponent>(scanner).Artifact = legacy;
            em.EnsureComponent<ActiveScannedArtifactComponent>(legacy);
            bunker.RestoreRoomContents(map.Grid, map.MapUid);
            em.CullRemovedComponents();
            Assert.That(em.GetComponent<ArtifactComponent>(legacy).Contained);
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);
            Assert.That(em.HasComponent<ActiveScannedArtifactComponent>(legacy), Is.False);
            Assert.That(artifact.ConsumedPoints, Is.EqualTo(1500));
        });
        await pair.CleanReturnAsync();
    }
}
