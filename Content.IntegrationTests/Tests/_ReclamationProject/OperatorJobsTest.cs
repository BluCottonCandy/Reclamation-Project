using System.Linq;
using Content.Shared._ReclamationProject.Operators;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class OperatorJobsTest
{
    [Test]
    public async Task OperatorRosterMatchesWhitelistAndSpawnRouting()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
            var department = prototypes.Index<DepartmentPrototype>("Operators");
            Assert.That(department.UICategory, Is.EqualTo(DepartmentUICategory.Whitelist));
            Assert.That(OperatorJobs.Ids.Distinct().Count(), Is.EqualTo(7));
            Assert.That(department.Roles.Select(role => role.Id), Is.EquivalentTo(OperatorJobs.Ids));
            Assert.That(OperatorJobs.Contains("Wastelander"), Is.False);
            foreach (var id in OperatorJobs.Ids)
            {
                var job = prototypes.Index<JobPrototype>(id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist && job.AlwaysUseSpawner, Is.True, id);
                Assert.That(job.StartingGear?.Id, Is.EqualTo(id + "Gear"));
            }
        });
        await pair.CleanReturnAsync();
    }
}
