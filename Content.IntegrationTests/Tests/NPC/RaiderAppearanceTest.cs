using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.NPC;

[TestFixture]
public sealed class RaiderAppearanceTest
{
    [Test]
    public async Task RaidersSpawnWithCompatibleHair()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();
        var markings = pair.Server.ResolveDependency<MarkingManager>();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var prototype in new[] { "N14MobRaiderPsycho", "N14MobRaiderPsychoRanged",
                         "N14MobRaiderBoss", "N14MobRaiderHunter", "N14MobRaiderSkrimisher" })
            {
                var raider = entities.SpawnEntity(prototype, map.GridCoords);
                var body = entities.GetComponent<HumanoidAppearanceComponent>(raider);
                var profile = body.LastProfileLoaded!;
                Assert.That(body.Sex, Is.AnyOf(Sex.Male, Sex.Female));
                Assert.That(body.Gender, Is.EqualTo(body.Sex == Sex.Female ? Gender.Female : Gender.Male));
                var hair = profile.Appearance.HairStyleId;
                Assert.That(hair, Is.Not.EqualTo(HairStyles.DefaultHairStyle));
                Assert.That(markings.MarkingsByCategoryAndSpeciesAndSex(MarkingCategories.Hair,
                    profile.Species, body.Sex).ContainsKey(hair), Is.True, prototype);
                entities.DeleteEntity(raider);
            }
        });
        await pair.CleanReturnAsync();
    }
}
