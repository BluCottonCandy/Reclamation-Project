using Content.Shared._ReclamationProject.PowerArmor;
using System.IO;
using Content.Server._Reclamation.Bunkers;
using Content.Shared.Access.Components;
using Content.Shared._ReclamationProject.Cryptids;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests;

/// <summary>
/// #Reclamation Project - a bunker save turns IDs into decorations (IdCard/Access stripped).
/// An access terminal holding one of those must still load instead of breaking the whole room.
/// </summary>
[TestFixture]
public sealed class BunkerIdConsoleLoadTest
{
    [Test]
    public async Task ModularPlatesStayDecorativeAfterBunkerReload()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var maps = em.System<SharedMapSystem>();
        var loader = em.System<MapLoaderSystem>();
        await server.WaitAssertion(() =>
        {
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            maps.SetTile(grid, Vector2i.Zero, new Tile(1));
            var coords = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);
            var displays = em.System<BunkerDisplayWeaponSystem>();
            var slots = em.System<ItemSlotsSystem>();
            var frame = em.SpawnEntity("N14ClothingOuterPowerArmorT45", coords);
            displays.Decommission(frame);
            Assert.That(em.HasComponent<ModularPowerArmorComponent>(frame), Is.False);
            foreach (var slot in PowerArmorPlates.Slots)
            {
                var piece = slots.GetItemOrNull(frame, PowerArmorPlates.Container(slot));
                Assert.That(piece, Is.Not.Null);
                Assert.That(em.HasComponent<PowerArmorPlateComponent>(piece!.Value), Is.False);
                Assert.That(em.GetComponent<BunkerDisplayPlateComponent>(piece.Value).Slot, Is.EqualTo(slot));
            }

            var loose = em.SpawnEntity("ReclamationT51PlateChest", coords);
            var model = em.GetComponent<PowerArmorPlateComponent>(loose).Model;
            displays.Decommission(loose);
            displays.Decommission(loose);
            var active = em.SpawnEntity("ReclamationPowerArmorFrame", coords);
            var chest = PowerArmorPlates.Container(ArmorPlateSlot.Chest);
            Assert.That(slots.TryInsert(active, chest, loose, null), Is.False);
            em.DeleteEntity(active);

            using var writer = new StringWriter();
            Assert.That(loader.TrySaveGrid(grid.Owner, writer), Is.True);
            using var reader = new StringReader(writer.ToString());
            Assert.That(loader.TryLoadGrid(reader, "bunker-plates-test", out Entity<MapComponent>? room, out Entity<MapGridComponent>? restored,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            Assert.That(restored, Is.Not.Null);
            var children = em.GetComponent<TransformComponent>(restored!.Value.Owner).ChildEnumerator;
            var count = 0;
            while (children.MoveNext(out var child))
            {
                Assert.That(em.HasComponent<ModularPowerArmorComponent>(child), Is.False);
                if (em.TryGetComponent<BunkerDisplayPlateComponent>(child, out var display))
                {
                    Assert.That(display.Model, Is.EqualTo(model));
                    count++;
                }
                Assert.That(em.HasComponent<PowerArmorPlateComponent>(child), Is.False);
                var nested = em.GetComponent<TransformComponent>(child).ChildEnumerator;
                while (nested.MoveNext(out var part))
                {
                    Assert.That(em.HasComponent<PowerArmorPlateComponent>(part), Is.False);
                    if (em.HasComponent<BunkerDisplayPlateComponent>(part))
                        count++;
                }
            }
            Assert.That(count, Is.EqualTo(5));
            em.DeleteEntity(room?.Owner);
            maps.DeleteMap(mapId);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("CryptidUndertakerMagazine")]
    [TestCase("CryptidUndertakerBox")]
    public async Task DecorativeUndertakerAmmoLoadsWithoutProvider(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var maps = em.System<SharedMapSystem>();
        var loader = em.System<MapLoaderSystem>();
        await server.WaitAssertion(() =>
        {
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            maps.SetTile(grid, Vector2i.Zero, new Tile(1));
            var item = em.SpawnEntity(prototype, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            Assert.That(em.HasComponent<BallisticAmmoProviderComponent>(item), Is.True);
            em.System<BunkerDisplayWeaponSystem>().Decommission(item);
            Assert.That(em.HasComponent<UndertakerFeedComponent>(item), Is.True);
            Assert.That(em.HasComponent<BallisticAmmoProviderComponent>(item), Is.False);

            using var writer = new StringWriter();
            Assert.That(loader.TrySaveGrid(grid.Owner, writer), Is.True);
            using var reader = new StringReader(writer.ToString());
            Assert.That(loader.TryLoadGrid(reader, "bunker-undertaker-test", out Entity<MapComponent>? room, out Entity<MapGridComponent>? restored,
                new DeserializationOptions { InitializeMaps = true }), Is.True);
            Assert.That(restored, Is.Not.Null);
            var children = em.GetComponent<TransformComponent>(restored!.Value.Owner).ChildEnumerator;
            var found = false;
            while (children.MoveNext(out var child))
            {
                if (!em.HasComponent<UndertakerFeedComponent>(child))
                    continue;

                found = true;
                Assert.That(em.HasComponent<BallisticAmmoProviderComponent>(child), Is.False);
            }
            Assert.That(found, Is.True);
            em.DeleteEntity(room?.Owner);
            maps.DeleteMap(mapId);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task TerminalWithDecorativeIdLoads(bool backgroundSave, bool retiredCard)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var maps = entMan.System<SharedMapSystem>();
        var loader = entMan.System<MapLoaderSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var displays = entMan.System<BunkerDisplayWeaponSystem>();

        await server.WaitAssertion(() =>
        {
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            maps.SetTile(grid, Vector2i.Zero, new Tile(1));
            var coords = new EntityCoordinates(grid.Owner, 0.5f, 0.5f);

            var terminal = entMan.SpawnEntity("N14ComputerIDAccess", coords);
            var card = entMan.SpawnEntity("PassengerIDCard", coords);
            var console = entMan.GetComponent<IdCardConsoleComponent>(terminal);
            Assert.That(slots.TryInsert(terminal, console.TargetIdSlot, card, null), "card should go into the target slot");

            // Same call the bunker makes when it saves a vacant room.
            displays.Decommission(card);
            Assert.That(entMan.HasComponent<IdCardComponent>(card), Is.False, "card should now be decorative");

            using var writer = new StringWriter();
            if (backgroundSave)
            {
                var folder = Path.Combine(Path.GetTempPath(), "bunker-roundtrip-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var (snapshot, category) = loader.SerializeEntitiesRecursive([grid.Owner],
                        new SerializationOptions { Category = FileCategory.Grid, ExpectPreInit = false });
                    Assert.That(category, Is.EqualTo(FileCategory.Grid));
                    var saves = new BunkerSaveQueue();
                    var key = new string('a', 64);
                    saves.Enqueue(key, snapshot);
                    foreach (var result in saves.Flush(folder)) Assert.That(result.Error, Is.Null);
                    writer.Write(File.ReadAllText(BunkerSaveQueue.SafeFile(folder, BunkerSaveQueue.ReadManifest(folder)[key])));
                }
                finally
                {
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                }
            }
            else
                Assert.That(loader.TrySaveGrid(grid.Owner, writer), "grid should save");

            var source = writer.ToString();
            if (retiredCard)
            {
                source = source.Replace("PassengerIDCard", "RetiredBunkerTestCard");
                Assert.That(source, Does.Contain("RetiredBunkerTestCard"));
            }

            var directory = Directory.CreateTempSubdirectory("bunker-recovery-");
            try
            {
                var path = Path.Combine(directory.FullName, "room.yml");
                var backup = Path.Combine(directory.FullName, "recovery", "room.yml");
                File.WriteAllText(path, source);
                var bunkers = entMan.System<PersonalBunkerSystem>();
                if (retiredCard)
                {
                    // Losing the console would recursively delete its valid card.
                    var unsafeRoom = writer.ToString().Replace("N14ComputerIDAccess", "RetiredBunkerTestConsole");
                    File.WriteAllText(path, unsafeRoom);
                    Assert.Throws<IOException>(() => bunkers.LoadBunkerSnapshot(path, "test-room"));
                    Assert.That(File.ReadAllText(path), Is.EqualTo(unsafeRoom));
                    Assert.That(File.Exists(backup), Is.False);
                    File.WriteAllText(path, source);
                }

                for (var visit = 0; visit < 2; visit++)
                {
                    var (room, restored) = bunkers.LoadBunkerSnapshot(path, "test-room");
                    Assert.That(File.ReadAllText(path), Is.EqualTo(source));
                    Assert.That(File.Exists(backup), Is.EqualTo(retiredCard));
                    if (retiredCard)
                        Assert.That(File.ReadAllBytes(backup), Is.EqualTo(File.ReadAllBytes(path)));

                    var children = entMan.GetComponent<TransformComponent>(restored).ChildEnumerator;
                    var found = false;
                    while (children.MoveNext(out var child))
                    {
                        if (!entMan.TryGetComponent<IdCardConsoleComponent>(child, out var restoredConsole))
                            continue;
                        found = true;
                        Assert.That(restoredConsole.TargetIdSlot.Item == null, Is.EqualTo(retiredCard));
                    }
                    Assert.That(found, Is.True);
                    entMan.DeleteEntity(room);
                }
            }
            finally
            {
                directory.Delete(true);
            }

            using var reader = new StringReader(writer.ToString());
            Entity<MapComponent>? loadedMap = null;
            Entity<MapGridComponent>? loadedGrid = null;
            Assert.DoesNotThrow(() => loader.TryLoadGrid(reader, "bunker-id-console-test", out loadedMap, out loadedGrid,
                new DeserializationOptions { InitializeMaps = true }));
            Assert.That(loadedGrid, Is.Not.Null, "grid should load");

            entMan.DeleteEntity(loadedMap?.Owner);
            maps.DeleteMap(mapId);
        });

        await pair.CleanReturnAsync();
    }
}
