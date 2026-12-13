#nullable enable

using System.Linq;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class ModSuitAccessTest
{
    [Test]
    public async Task OnlyCurrentWearerCanToggleSuitPieces()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var inventory = em.System<InventorySystem>();
            var verbs = em.System<SharedVerbSystem>();
            var wearer = em.SpawnEntity("MobHuman", map.GridCoords);
            var other = em.SpawnEntity("MobHuman", map.GridCoords);
            Verb? Toggle(EntityUid target, EntityUid user) =>
                verbs.GetLocalVerbs(target, user, typeof(EquipmentVerb), force: true)
                    .FirstOrDefault(v => v.Text == "Toggle Suit Piece");

            foreach (var id in new[] { "ClothingModsuitStandardPowerCell", "ReclamationClothingModsuitInstitute",
                         "InstituteCommandMODSuit", "InstituteResearchMODSuit", "InstituteSecurityMODSuit" })
            {
                var suit = em.SpawnEntity(id, map.GridCoords);
                Assert.That(inventory.TryEquip(wearer, suit, "back", force: true), Is.True, id);
                var original = Toggle(wearer, wearer);
                Assert.That(original?.Act, Is.Not.Null, id);
                Assert.That(Toggle(wearer, other), Is.Null, id);
                Assert.That(Toggle(suit, other), Is.Null, id);

                Assert.That(inventory.TryUnequip(wearer, "back", force: true), Is.True, id);
                Assert.That(inventory.TryEquip(other, suit, "back", force: true), Is.True, id);
                original!.Act!();
                Assert.That(inventory.TryGetSlotEntity(other, "head", out _), Is.False, id);
                Assert.That(Toggle(other, wearer), Is.Null, id);
                Toggle(other, other)!.Act!();
                Assert.That(inventory.TryGetSlotEntity(other, "head", out var helmet), Is.True, id);
                Assert.That(Toggle(helmet!.Value, wearer), Is.Null, id);
                Toggle(other, other)!.Act!();
                Assert.That(inventory.TryUnequip(other, "back", force: true), Is.True, id);
                em.DeleteEntity(suit);
            }

            em.DeleteEntity(other);
            em.DeleteEntity(wearer);
        });
        await pair.CleanReturnAsync();
    }
}
