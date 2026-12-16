using Content.Server.Body.Systems;
using Content.Server._ReclamationProject.Cryptids;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class HunterNocturineTest
{
    [Test]
    public async Task HunterImmunityIsSpecificToNocturine()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var metabolism = em.System<MetabolizerSystem>();
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            var hunter = em.SpawnEntity("MobCryptidHunterSpecies", map.GridCoords);
            Assert.That(metabolism.IsHunterImmune(human, "Nocturine"), Is.False);
            em.EnsureComponent<CryptidHunterComponent>(human);
            foreach (var target in new[] { human, hunter })
            {
                Assert.That(metabolism.IsHunterImmune(target, "Nocturine"), Is.True);
                Assert.That(metabolism.IsHunterImmune(target, "ChloralHydrate"), Is.False);
            }
            em.DeleteEntity(human);
            em.DeleteEntity(hunter);
        });
        await pair.CleanReturnAsync();
    }
}
