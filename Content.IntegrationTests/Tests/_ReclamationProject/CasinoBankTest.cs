// #Reclamation Project - casino bank tests.
using System.Numerics;
using Content.Server._ReclamationProject.Triggermen;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class CasinoBankTest
{
    [Test]
    public async Task MoneyStaysBetweenRounds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false });
        var server = pair.Server;
        var em = server.ResolveDependency<IEntityManager>();
        var ticker = em.System<GameTicker>();
        var casino = em.System<CasinoBankSystem>();
        server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.GameMap, "Empty");

        EntityUid Place(string id, float x) => em.SpawnEntity(id, new MapCoordinates(new Vector2(x, 5f), ticker.DefaultMap));
        GamblingMachineComponent Machine(EntityUid uid) => em.GetComponent<GamblingMachineComponent>(uid);

        async Task NextRound()
        {
            await server.WaitPost(() => ticker.RestartRound());
            await pair.RunTicksSync(10);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        }

        await NextRound();
        await server.WaitAssertion(() =>
        {
            var broke = Machine(Place("TriggermenGamblingMachine", 5f));
            var rich = Machine(Place("TriggermenRouletteTable", 9f));
            Assert.That(broke.SaveKey, Is.Not.Null);
            Assert.That(broke.Bank, Is.EqualTo(1000), "a machine nobody used yet starts with its normal money");
            broke.Bank = 0;
            rich.Bank = 2500;
        });

        await NextRound();
        await server.WaitAssertion(() =>
        {
            var broke = Machine(Place("TriggermenGamblingMachine", 5f));
            Assert.That(broke.Bank, Is.Zero, "a new round filled it up again");
            Assert.That(Machine(Place("TriggermenRouletteTable", 9f)).Bank, Is.EqualTo(2500));
            Assert.That(Machine(Place("TriggermenGamblingMachine", 13f)).Bank, Is.EqualTo(1000), "another machine lost its money");
            broke.Bank = 40;
        });

        await NextRound();
        await server.WaitAssertion(() =>
        {
            // Read back from the file, like after a server restart.
            casino.Load();
            var uid = Place("TriggermenGamblingMachine", 5f);
            Assert.That(Machine(uid).Bank, Is.EqualTo(40), "the money someone added is gone");

            // Machines that are part of the map get theirs when the round starts.
            var machine = Machine(uid);
            machine.SaveKey = null;
            machine.Bank = 1000;
            casino.RestoreAll();
            Assert.That(machine.Bank, Is.EqualTo(40));

            // Destroying it doesn't bring the money back either.
            machine.Bank = 7;
            em.DeleteEntity(uid);
            Assert.That(Machine(Place("TriggermenGamblingMachine", 5f)).Bank, Is.EqualTo(7));
        });
        await pair.CleanReturnAsync();
    }
}
