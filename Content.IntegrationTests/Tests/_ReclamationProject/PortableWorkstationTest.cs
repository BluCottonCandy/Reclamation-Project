using System.Numerics;
using Content.Shared._ReclamationProject.Music;
using Content.Server.Instruments;
using Content.Shared.Instruments;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// The portable audio workstation fits in a pocket and plays from there (user, 2026-12-28).
/// </summary>
[TestFixture]
public sealed class PortableWorkstationTest
{
    private const string Workstation = "ReclamationPortableWorkstation";

    [Test]
    public async Task ItFitsAPocketAndPlaysFromIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var protos = pair.Server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();

        await pair.Server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            var pockets = em.System<PocketInstrumentSystem>();
            var ui = em.System<SharedUserInterfaceSystem>();

            // Small or smaller is what a pocket takes.
            Assert.That(protos.Index<EntityPrototype>(Workstation).TryGetComponent<ItemComponent>(out var item));
            Assert.That(item!.Size.Id, Is.EqualTo("Small"), "it has to be pocket sized");

            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(inventory.TryEquip(user, em.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords),
                "jumpsuit", true, true), "pockets need a jumpsuit");

            var daw = em.SpawnEntity(Workstation, map.GridCoords);
            Assert.That(inventory.TryEquip(user, daw, "pocket1", true, true), "it goes in a pocket");
            Assert.That(pockets.Carrier(daw), Is.EqualTo(user), "a pocket counts as on you");

            // Open it from the pocket and it starts playing.
            Assert.That(em.System<SharedInteractionSystem>().InteractionActivate(user, daw), "it opens from the pocket");
            Assert.That(ui.IsUiOpen(daw, InstrumentUiKey.Key), "the keyboard window is up");
            Assert.That(em.HasComponent<ActiveInstrumentComponent>(daw), "and it is playing");

            // Out of the pocket and into a bag: that is not on you, so the music stops.
            var bag = em.SpawnEntity("ClothingBackpack", map.GridCoords);
            Assert.That(inventory.TryEquip(user, bag, "back", true, true));
            Assert.That(inventory.TryUnequip(user, "pocket1", true, true), "out of the pocket");
            Assert.That(em.System<SharedStorageSystem>().Insert(bag, daw, out _, playSound: false), "into the bag");
            Assert.That(pockets.Carrier(daw), Is.Null, "a bag is not on you");
            Assert.That(ui.IsUiOpen(daw, InstrumentUiKey.Key), Is.False, "the window shut");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Nobody plays it off the floor, or out of somebody else's pocket.</summary>
    [Test]
    public async Task OnlyWhoeverIsCarryingItCanPlayIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await pair.Server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            var ui = em.System<SharedUserInterfaceSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var thief = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0.2f, 0)));
            var daw = em.SpawnEntity(Workstation, map.GridCoords);

            // On the floor: no.
            Assert.That(em.System<SharedInteractionSystem>().InteractionActivate(user, daw), Is.False,
                "not off the floor");
            Assert.That(ui.IsUiOpen(daw, InstrumentUiKey.Key), Is.False);

            Assert.That(inventory.TryEquip(user, em.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords),
                "jumpsuit", true, true));
            Assert.That(inventory.TryEquip(user, daw, "pocket1", true, true));

            // In someone else's pocket: also no.
            Assert.That(em.System<SharedInteractionSystem>().InteractionActivate(thief, daw), Is.False,
                "not out of someone else's pocket");
            Assert.That(ui.IsUiOpen(daw, InstrumentUiKey.Key), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
