using System.Linq;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared.Roles;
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
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var department = prototypes.Index<DepartmentPrototype>("TriesteCompany");
            Assert.That(department.UICategory, Is.EqualTo(DepartmentUICategory.Whitelist));
            Assert.That(department.Roles.Distinct().Count(), Is.EqualTo(8));
            var kit = prototypes.Index<LoadoutKitPrototype>("TriesteCompany");
            Assert.That(kit.JobTiers.Keys, Is.EquivalentTo(department.Roles));
            var items = kit.Sections.SelectMany(section => section.Entries).Select(entry => entry.Id).ToList();
            Assert.That(items.Distinct().Count(), Is.EqualTo(29));
            foreach (var item in items)
            {
                Assert.That(item.Id, Does.StartWith("TriesteCompany"));
                Assert.That(prototypes.HasIndex<EntityPrototype>(item.Id), Is.True, item.Id);
            }

            foreach (var role in department.Roles)
            {
                var job = prototypes.Index<JobPrototype>(role.Id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist && job.AlwaysUseSpawner, Is.True, job.ID);
                Assert.That(job.StartingGear?.Id, Is.EqualTo(job.ID + "Gear"));
                var hats = kit.ItemsFor(job.ID, "Helmet").Select(id => id.Id);
                Assert.That(hats, Does.Contain(job.ID + "Beret"));
                Assert.That(hats.Count(id => id.EndsWith("Beret", StringComparison.Ordinal)), Is.EqualTo(1));
                Assert.That(kit.Allows(job.ID, "Helmet", "ClothingHeadHatBeretHoS"), Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }
}
