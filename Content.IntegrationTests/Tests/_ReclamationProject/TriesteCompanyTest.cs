using System.Linq;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared.Roles;
using Content.Shared.PDA;
using Content.Shared.Access.Components;
using Content.Server.Station.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class TriesteCompanyTest
{
    [Test]
    public async Task CompanyRolesHavePrivateKits()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var department = prototypes.Index<DepartmentPrototype>("TriesteCompany");
            Assert.That(department.UICategory, Is.EqualTo(DepartmentUICategory.Whitelist));
            Assert.That(department.Roles.Distinct().Count(), Is.EqualTo(8));
            var kit = prototypes.Index<LoadoutKitPrototype>("TriesteCompany");
            Assert.That(kit.JobTiers.Keys, Is.EquivalentTo(department.Roles));
            var items = kit.Sections.SelectMany(section => section.Entries).Select(entry => entry.Id).ToList();
            Assert.That(items.Distinct().Count(), Is.EqualTo(28));
            foreach (var item in items)
            {
                Assert.That(item.Id, Does.StartWith("TriesteCompany"));
                Assert.That(prototypes.HasIndex<EntityPrototype>(item.Id), Is.True, item.Id);
            }

            var entities = pair.Server.ResolveDependency<IEntityManager>();
            var spawning = entities.System<StationSpawningSystem>();
            foreach (var role in department.Roles)
            {
                var job = prototypes.Index<JobPrototype>(role.Id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist && job.AlwaysUseSpawner, Is.True, job.ID);
                Assert.That(job.StartingGear?.Id, Is.EqualTo(job.ID + "Gear"));
                var gear = prototypes.Index<StartingGearPrototype>(job.ID + "Gear");
                Assert.That(gear.Equipment["id"].Id, Is.EqualTo("TriesteCompanyPipBoy"));
                Assert.That(kit.TryGetSlot("PipBoy", out _), Is.False);
                var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
                spawning.EquipStartingGear(mob, gear, raiseEvent: false);
                spawning.EquipIdCard(mob, "Casey Wells", job, null);
                var inventory = entities.System<Content.Shared.Inventory.InventorySystem>();
                Assert.That(inventory.TryGetSlotEntity(mob, "id", out var pipBoy), Is.True);
                var cardUid = entities.GetComponent<PdaComponent>(pipBoy!.Value).ContainedId;
                Assert.That(cardUid, Is.Not.Null);
                var card = entities.GetComponent<IdCardComponent>(cardUid!.Value);
                Assert.That(entities.GetComponent<MetaDataComponent>(cardUid!.Value).EntityPrototype?.ID,
                    Is.EqualTo("TriesteCompanyID"));
                Assert.That(card.FullName, Is.EqualTo("Casey Wells"));
                Assert.That(card.LocalizedJobTitle, Is.EqualTo(job.LocalizedName));
                entities.DeleteEntity(mob);
                var hats = kit.ItemsFor(job.ID, "Helmet").Select(id => id.Id);
                Assert.That(hats, Does.Contain(job.ID + "Beret"));
                Assert.That(hats.Count(id => id.EndsWith("Beret", StringComparison.Ordinal)), Is.EqualTo(1));
                Assert.That(kit.Allows(job.ID, "Helmet", "ClothingHeadHatBeretHoS"), Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }
}
