using Content.Server._ReclamationProject.Triggermen;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture, NonParallelizable]
public sealed class CasinoPlaytestSmokeTests
{
    [Test]
    public async Task CasinoGamesSpawnWithFundedBanks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var slots = entities.SpawnEntity("TriggermenGamblingMachine", map.GridCoords);
            var blackjack = entities.SpawnEntity("TriggermenBlackjackTable", map.GridCoords);
            var roulette = entities.SpawnEntity("TriggermenRouletteTable", map.GridCoords);
            var pool = entities.SpawnEntity("TriggermenPoolTable", map.GridCoords);
            var caps = entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords);
            Assert.Multiple(() =>
            {
                Assert.That(entities.GetComponent<GamblingMachineComponent>(slots).Bank, Is.EqualTo(1000));
                Assert.That(entities.GetComponent<GamblingMachineComponent>(slots).Blackjack, Is.False);
                Assert.That(entities.GetComponent<GamblingMachineComponent>(blackjack).Bank, Is.EqualTo(1000));
                Assert.That(entities.GetComponent<GamblingMachineComponent>(blackjack).Blackjack, Is.True);
                Assert.That(entities.GetComponent<GamblingMachineComponent>(roulette).Bank, Is.EqualTo(1000));
                Assert.That(entities.HasComponent<PoolTableComponent>(pool), Is.True);
                Assert.That(entities.System<SharedStackSystem>().GetCount(caps), Is.EqualTo(1000));
            });
            entities.DeleteEntity(slots);
            entities.DeleteEntity(blackjack);
            entities.DeleteEntity(roulette);
            entities.DeleteEntity(pool);
            entities.DeleteEntity(caps);
        });
        await pair.CleanReturnAsync();
    }
}
