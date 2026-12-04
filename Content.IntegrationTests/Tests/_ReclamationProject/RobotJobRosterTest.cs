using System.Linq;
using Content.Server.Maps;
using Content.Server.Station.Components;
using Content.Shared.Customization.Systems;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class RobotJobRosterTest
{
    [Test]
    public async Task RobotJobsAcceptTheirWhitelistedModelsOnReclamationMaps()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        string[] enabled = ["SyntheticAssaultron", "SyntheticProtectron", "SyntheticProtectronTribal", "SyntheticMrGutsy", "SyntheticMrHandy"];

        await pair.Server.WaitAssertion(() =>
        {
            foreach (var mapId in new[] { "CommonWealth", "ReclamationWendover", "ReclamationMercerIsland" })
            {
                var station = prototypes.Index<GameMapPrototype>(mapId).Stations.Values.Single();
                var roster = station.StationComponentOverrides.Values.Select(c => c.Component)
                    .OfType<StationJobsComponent>().Single().SetupAvailableJobs;

                foreach (var job in enabled)
                    Assert.That(roster[job], Is.EqualTo(new int?[] { 1, job == "SyntheticProtectronTribal" ? 1 : 3 }), $"{mapId}: {job}");

                Assert.That(roster["DiamondCityTakahashi"], Is.EqualTo(new int?[] { 1, 1 }), mapId);
                foreach (var excluded in new[] { "SyntheticSentryBot", "SyntheticRobobrain", "C27" })
                {
                    if (roster.TryGetValue(excluded, out var slots))
                        Assert.That(slots, Is.EqualTo(new int?[] { 0, 0 }), $"{mapId}: {excluded}");
                }
            }

            foreach (var id in enabled)
            {
                var job = prototypes.Index<JobPrototype>(id);
                Assert.That(job.Whitelisted && job.HideWithoutJobWhitelist, Is.True, id);
                var models = prototypes.EnumeratePrototypes<SpeciesPrototype>()
                    .Where(s => s.RoundStart && s.JobWhitelistUnlock?.Id == id).ToArray();
                Assert.That(models, Is.Not.Empty, id);
                foreach (var model in models)
                {
                    Assert.That(model.WhitelistRequired, Is.True, model.ID);
                    Assert.That(model.RestrictedJobs?.Any(j => j.Id == id), Is.True, model.ID);
                }
                var allowed = job.Requirements!.OfType<CharacterSpeciesRequirement>().Single().Species;
                Assert.That(allowed.Select(s => s.Id), Is.EquivalentTo(models.Select(s => s.ID)), id);
            }
        });
        await pair.CleanReturnAsync();
    }
}
