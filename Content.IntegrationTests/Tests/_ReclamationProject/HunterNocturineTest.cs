using Content.Server.Body.Systems;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.SkinWalker;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class HunterNocturineTest
{
    [Test]
    public async Task HunterAndShapeshifterImmunityIsSpecificToNocturine()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.ResolveDependency<IEntityManager>();
            var metabolism = em.System<MetabolizerSystem>();
            var human = em.SpawnEntity("MobHuman", map.GridCoords);
            var hunter = em.SpawnEntity("MobCryptidHunterSpecies", map.GridCoords);
            Assert.That(metabolism.IsImmuneToReagent(human, "Nocturine"), Is.False);
            em.EnsureComponent<CryptidHunterComponent>(human);
            var shifter = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SkinWalkerPredatorComponent>(shifter);
            var deerForm = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<SkinWalkerDeerFormComponent>(deerForm);
            foreach (var target in new[] { human, hunter, shifter, deerForm })
            {
                Assert.That(metabolism.IsImmuneToReagent(target, "Nocturine"), Is.True);
                Assert.That(metabolism.IsImmuneToReagent(target, "ChloralHydrate"), Is.False);
            }
            em.DeleteEntity(human);
            em.DeleteEntity(hunter);
            em.DeleteEntity(shifter);
            em.DeleteEntity(deerForm);
        });
        await pair.CleanReturnAsync();
    }
}
