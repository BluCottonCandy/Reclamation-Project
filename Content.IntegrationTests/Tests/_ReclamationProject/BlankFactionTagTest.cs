using System.Linq;
using Content.Server.Access.Components;
using Content.Server.Access.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Nyanotrasen.NPC.Components.Faction;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Store;
using Content.Shared.Tag;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - blank tags of other factions in the Institute store (user, 2026-12-24).</summary>
[TestFixture]
public sealed class BlankFactionTagTest
{
    /// <summary>The blank lighter once looked for its layers in the ID card sprites and showed up broken.</summary>
    [Test]
    public async Task BlankTagsHaveTheirPictures()
    {
        await using var pair = await PoolManager.GetServerClient();
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var factory = client.ResolveDependency<IComponentFactory>();
            var tags = client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.ID.StartsWith("RPBlankTag")).ToList();
            Assert.That(tags, Has.Count.EqualTo(10));
            Assert.Multiple(() =>
            {
                foreach (var tag in tags)
                {
                    Assert.That(tag.TryGetComponent<SpriteComponent>(out var sprite, factory), tag.ID);
                    foreach (var layer in sprite!.AllLayers)
                    {
                        if (layer.RsiState.Name is { } state)
                            Assert.That(layer.ActualRsi?.TryGetState(state, out _), Is.True, $"{tag.ID} has no picture for {state}");
                    }
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BlankTagsArePlain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var protos = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            var offers = protos.EnumeratePrototypes<ListingPrototype>().Where(l => l.ProductEntity?.Id.StartsWith("RPBlankTag") == true).ToList();
            Assert.That(offers, Has.Count.EqualTo(10));

            var person = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(inventory.TryEquip(person, em.SpawnEntity("ClothingUniformJumpsuitColorGrey", map.GridCoords), "jumpsuit", force: true));
            var real = em.SpawnEntity("InstituteDirectorIDCard", map.GridCoords);
            Assert.That(em.GetComponent<AccessComponent>(real).Tags, Is.Not.Empty);

            Assert.Multiple(() =>
            {
                foreach (var offer in offers)
                {
                    var id = offer.ProductEntity!.Value.Id;
                    Assert.That(offer.Categories.Select(c => c.Id), Is.EqualTo(new[] { "InstituteInfiltration" }), id);
                    Assert.That(offer.Cost["ResearchPoint"].Int(), Is.EqualTo(5), id);

                    var tag = em.SpawnEntity(id, map.GridCoords);
                    var card = em.GetComponent<IdCardComponent>(tag);
                    Assert.That(card.FullName, Is.Null.Or.Empty, $"{id} already has a name");
                    Assert.That(card.LocalizedJobTitle, Is.Null.Or.Empty, $"{id} already has a rank");
                    Assert.That(em.HasComponent<PresetIdCardComponent>(tag), Is.False, id);
                    Assert.That(em.HasComponent<ClothingAddFactionComponent>(tag), Is.False, $"{id} puts you in the faction");
                    Assert.That(em.GetComponent<TagComponent>(tag).Tags.Any(t => t.Id.StartsWith("IdCard")), Is.False, $"{id} opens a faction's map");
                    Assert.That(em.GetComponent<AccessComponent>(tag).Tags, Is.Empty, $"{id} opens doors");

                    // Used on a real card, it copies nothing.
                    em.EventBus.RaiseLocalEvent(tag, new AfterInteractEvent(person, tag, real, map.GridCoords, true));
                    Assert.That(em.GetComponent<AccessComponent>(tag).Tags, Is.Empty, $"{id} copied access");

                    // It has the writing window, takes a name, and is worn like the real one.
                    Assert.That(em.System<SharedUserInterfaceSystem>().HasUi(tag, Content.Shared.Access.Systems.AgentIDCardUiKey.Key), $"{id} can't be written on");
                    Assert.That(em.System<IdCardSystem>().TryChangeFullName(tag, "Joe Test"));
                    Assert.That(em.GetComponent<MetaDataComponent>(tag).EntityName, Does.Contain("Joe Test"), id);
                    Assert.That(inventory.CanEquip(person, tag, "id", out var reason), $"{id} can't be worn: {reason}");
                }
            });
        });

        await pair.CleanReturnAsync();
    }
}
