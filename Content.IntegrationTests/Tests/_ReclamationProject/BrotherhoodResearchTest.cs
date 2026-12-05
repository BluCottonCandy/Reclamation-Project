using System.Numerics;
using Content.Server.Research.Systems;
using Content.Server.Xenoarchaeology.Equipment.Components;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Content.Shared.Damage;
using Content.Shared.DeviceLinking;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Interaction;
using Content.Shared.Placeable;
using Content.Shared.Research.Components;
using Content.Shared.Xenoarchaeology.Equipment;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BrotherhoodResearchTest
{
    [Test]
    public async Task ExtractionRequiresLinkedDeployedScannerAndCreditsOnlyNewData()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        EntityUid scanner = default, analyzer = default, archive = default, relic = default;
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var rack = coords.Offset(new Vector2(2, 0));
            em.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp, rack, map.Tile.Tile);
            archive = em.SpawnEntity("BoSScribeResearchServer", rack);
            analyzer = em.SpawnEntity("BoSScribeAnalyzer", rack);
            scanner = em.SpawnEntity("BoSScribeFieldScanner", coords);
            relic = em.SpawnEntity("BoSSuspiciousMachine", coords);
            Assert.That(em.GetComponent<ResearchClientComponent>(analyzer).Server, Is.EqualTo(archive));
            Assert.That(em.GetComponent<AnalysisConsoleComponent>(analyzer).AnalyzerEntity, Is.Null);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, scanner);
            Assert.That(em.GetComponent<AnalysisConsoleComponent>(analyzer).AnalyzerEntity, Is.EqualTo(scanner));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored, Is.False);
        });

        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            var server = em.GetComponent<ResearchServerComponent>(archive);
            void Extract() => em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Extract();
            Assert.That(server.Points, Is.Zero);
            var technician = em.SpawnEntity("MobHuman", map.GridCoords);
            var tool = em.SpawnEntity("Multitool", map.GridCoords);
            var hands = em.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(technician, tool));
            var surfaceClick = new AfterInteractUsingEvent(technician, tool, scanner, map.GridCoords, true);
            em.EventBus.RaiseLocalEvent(scanner, surfaceClick);
            Assert.That(hands.IsHolding(technician, tool), "linking must leave the multitool in hand");
            em.DeleteEntity(technician);
            var fold = em.GetComponent<FoldableComponent>(scanner);
            Assert.That(em.System<FoldableSystem>().TryToggleFold(scanner, fold));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored);
        });
        await pair.Server.WaitRunTicks(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<ItemPlacerComponent>(scanner).PlacedEntities, Does.Contain(relic));
            var expected = em.System<ArtifactSystem>().GetResearchPointValue(relic);
            Assert.That(expected, Is.Positive);
            var server = em.GetComponent<ResearchServerComponent>(archive);
            em.System<SharedDeviceLinkSystem>().RemoveSinkFromSource(analyzer, scanner);
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Assert.That(server.Points, Is.Zero);
            em.System<SharedDeviceLinkSystem>().LinkDefaults(null, analyzer, scanner);
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleExtractButtonPressedMessage());
            Assert.That(server.Points, Is.EqualTo(expected));

            em.EventBus.RaiseLocalEvent(analyzer, new AnalysisConsoleScanButtonPressedMessage());
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner));
            Assert.That(em.System<FoldableSystem>().TryToggleFold(scanner, em.GetComponent<FoldableComponent>(scanner)));
            Assert.That(em.GetComponent<TransformComponent>(scanner).Anchored, Is.False);
            Assert.That(em.HasComponent<ActiveArtifactAnalyzerComponent>(scanner), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ArchiveUnlocksBrotherhoodDesignsAndInsulationDoesNotPreventPickupDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var coords = map.GridCoords;
            var station = em.SpawnEntity("ResearchAndDevelopmentServer", coords);
            var archive = em.SpawnEntity("BoSScribeResearchServer", coords);
            var analyzer = em.SpawnEntity("BoSScribeAnalyzer", coords);
            var user = em.SpawnEntity("MobHuman", coords);
            var research = em.System<ResearchSystem>();
            research.RegisterClient(analyzer, station);
            Assert.That(em.GetComponent<ResearchClientComponent>(analyzer).Server, Is.EqualTo(archive));
            Assert.That(research.UnlockTechnology(analyzer, "BoSSalvageFieldIssue", user), Is.False);
            research.ModifyServerPoints(archive, 1000);
            Assert.That(research.UnlockTechnology(analyzer, "BoSSalvageFieldIssue", user));
            Assert.That(em.GetComponent<ResearchServerComponent>(archive).Points, Is.Zero);
            Assert.That(em.GetComponent<TechnologyDatabaseComponent>(archive).UnlockedRecipes,
                Does.Contain("BoSDesignMisfitsBoSSquireArmor"));
            Assert.That(em.GetComponent<TechnologyDatabaseComponent>(station).UnlockedRecipes,
                Does.Not.Contain("BoSDesignMisfitsBoSSquireArmor"));

            var relic = em.SpawnEntity("BoSWarpedRelay", coords);
            var effects = new[] { "BoSRelicArc", "BoSRelicBlast", "BoSRelicSmoke", "EffectEmp" };
            Assert.That(em.GetComponent<ArtifactComponent>(relic).NodeTree.Select(n => n.Effect), Is.SubsetOf(effects));
            var gloves = em.SpawnEntity("ClothingHandsGlovesColorYellow", coords);
            Assert.That(em.System<InventorySystem>().TryEquip(user, gloves, "gloves", silent: true, force: true));
            var damage = em.GetComponent<DamageableComponent>(user);
            var before = damage.TotalDamage;
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, relic));
            Assert.That(damage.TotalDamage > before);
        });
        await pair.CleanReturnAsync();
    }
}
