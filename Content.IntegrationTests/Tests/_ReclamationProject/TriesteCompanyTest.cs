using System.Linq;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared.Roles;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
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
            Assert.That(items.Distinct().Count(), Is.EqualTo(37));
            foreach (var item in items)
            {
                Assert.That(item.Id, Does.StartWith("TriesteCompany"));
                Assert.That(prototypes.HasIndex<EntityPrototype>(item.Id), Is.True, item.Id);
            }

            var entities = pair.Server.ResolveDependency<IEntityManager>();
            var channels = prototypes.EnumeratePrototypes<RadioChannelPrototype>();
            Assert.That(channels.Single(channel => channel.KeyCode == 'u').ID, Is.EqualTo("TriesteCompany"));
            foreach (var radio in new[] { "TriesteCompanyHeadset", "TriesteCompanyRadioPack" })
            {
                var device = entities.SpawnEntity(radio, map.GridCoords);
                var holder = entities.GetComponent<EncryptionKeyHolderComponent>(device);
                Assert.That(holder.Channels, Is.EquivalentTo(new[] { "TriesteCompany" }), radio);
                entities.DeleteEntity(device);
            }

            var spawning = entities.System<StationSpawningSystem>();
            foreach (var role in department.Roles)
            {
                var job = prototypes.Index<JobPrototype>(role.Id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist && job.AlwaysUseSpawner, Is.True, job.ID);
                Assert.That(job.StartingGear?.Id, Is.EqualTo(job.ID + "Gear"));
                var gear = prototypes.Index<StartingGearPrototype>(job.ID + "Gear");
                Assert.That(gear.Equipment["ears"].Id, Is.EqualTo("TriesteCompanyHeadset"));
                var defaultBag = job.ID == "TriesteCompanySquadLeader"
                    ? "TriesteCompanyRadioPack"
                    : "TriesteCompanyMarchingSatchel";
                Assert.That(gear.Equipment["back"].Id, Is.EqualTo(defaultBag), job.ID);
                Assert.That(kit.Allows(job.ID, "Backpack", "TriesteCompanyRadioPack"), Is.True);
                Assert.That(kit.Allows(job.ID, "Backpack", "TriesteCompanyMarchingSatchel"), Is.True);
                Assert.That(kit.ItemsFor(job.ID, "Gloves").Count, Is.EqualTo(2));
                Assert.That(kit.ItemsFor(job.ID, "Armband").Count, Is.EqualTo(2));
                Assert.That(kit.ItemsFor(job.ID, "Paint").Count, Is.EqualTo(4));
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
