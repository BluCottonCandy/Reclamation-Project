using System.Linq;
using Content.Server._ReclamationProject.Triggermen;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.Triggermen;
using Content.Shared.Humanoid;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>
/// #Reclamation Project - the Director race wins every Triggermen gambling game (user, 2026-12-21):
/// blackjack, slots and roulette.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class DirectorGamblingTest
{
    [Test]
    public async Task TheDirectorWinsEveryTime()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hands = entities.System<SharedHandsSystem>();
            var director = entities.SpawnEntity("MobInstituteDirector", map.GridCoords);
            var human = entities.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(GamblingMachineSystem.AlwaysWins(director, entities), "the Director race always wins");
            Assert.That(GamblingMachineSystem.AlwaysWins(human, entities), Is.False, "a normal human doesn't");
            Assert.That(hands.TryPickupAnyHand(director, entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords)));

            // Blackjack: a natural 21 every hand and the house pays out.
            var bjTable = entities.SpawnEntity("TriggermenBlackjackTable", map.GridCoords);
            var bj = entities.GetComponent<GamblingMachineComponent>(bjTable);
            bj.Bank = 100000;
            for (var hand = 0; hand < 40; hand++)
            {
                var bank = bj.Bank;
                entities.EventBus.RaiseLocalEvent(bjTable, new BlackjackMove(10) { Actor = director, UiKey = BlackjackKey.Key });
                Assert.That(bj.BlackjackPlayer, Is.Null, "the hand ends at once on a natural 21");
                Assert.That(bj.PlayerCards.Count, Is.EqualTo(2));
                Assert.That(bj.PlayerCards.Any(c => c % 13 == 0), "the Director gets an ace");
                Assert.That(bj.Bank, Is.EqualTo(bank - 10), "the Director wins the bet every hand");
                var cards = bj.PlayerCards.Concat(bj.DealerCards).Concat(bj.BlackjackDeck).ToArray();
                Assert.That(cards, Is.EquivalentTo(Enumerable.Range(0, 52)), "still one normal deck");
            }

            // Slots: jackpot every spin.
            var slots = entities.SpawnEntity("TriggermenGamblingMachine", map.GridCoords);
            var machine = entities.GetComponent<GamblingMachineComponent>(slots);
            machine.Bank = 100000;
            for (var spin = 0; spin < 40; spin++)
            {
                machine.NextSpin = System.TimeSpan.Zero;
                var bank = machine.Bank;
                entities.EventBus.RaiseLocalEvent(slots, new SlotsBet(10) { Actor = director, UiKey = SlotsKey.Key });
                Assert.That(machine.Bank, Is.EqualTo(bank + 10 - 30), "jackpot (3x) every spin");
            }

            // Roulette: the ball lands on a winning pocket every time, single numbers too.
            var wheel = entities.SpawnEntity("TriggermenRouletteTable", map.GridCoords);
            var roulette = entities.GetComponent<ReclamationRouletteTableComponent>(wheel);
            var wheelBank = entities.GetComponent<GamblingMachineComponent>(wheel);
            wheelBank.Bank = 100000;
            var system = entities.System<RouletteTableSystem>();
            foreach (var (kind, number) in new[]
                     {
                         (RouletteBetKind.Number, 17), (RouletteBetKind.Number, 0), (RouletteBetKind.Number, 37),
                         (RouletteBetKind.Red, 0), (RouletteBetKind.Black, 0), (RouletteBetKind.Odd, 0),
                         (RouletteBetKind.ThirdDozen, 0), (RouletteBetKind.Low, 0),
                     })
            {
                for (var round = 0; round < 5; round++)
                {
                    entities.EventBus.RaiseLocalEvent(wheel, new RouletteBet(kind, number, 1) { Actor = director, UiKey = RouletteKey.Key });
                    Assert.That(roulette.Player, Is.EqualTo(director));
                    Assert.That(RouletteRules.Wins(kind, number, roulette.PendingNumber), $"{kind} {number} must win");
                    roulette.FinishAt = System.TimeSpan.Zero;
                    system.Update(0.01f);
                    Assert.That(roulette.Player, Is.Null);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The wins and the eyes are the Director's only: not other Institute races, and not a copied look.</summary>
    [Test]
    public async Task NobodyElseGetsTheDirectorsPowers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hands = entities.System<SharedHandsSystem>();
            var looks = entities.System<Content.Server.Humanoid.HumanoidAppearanceSystem>();
            var director = entities.SpawnEntity("MobInstituteDirector", map.GridCoords);
            Assert.That(DirectorRace.Is(director, entities));

            foreach (var id in new[] { "MobHuman", "MobInstituteHuman", "MobAugmentedHuman", "MobGen3Synth", "MobCourser" })
            {
                var other = entities.SpawnEntity(id, map.GridCoords);
                Assert.That(entities.HasComponent<SeeStealthComponent>(other), Is.False, $"{id} has the Director's eyes");
                Assert.That(GamblingMachineSystem.AlwaysWins(other, entities), Is.False, $"{id} always wins");
            }

            // Copying the Director's look copies the species, but none of the powers.
            var copy = entities.SpawnEntity("MobHuman", map.GridCoords);
            looks.CloneAppearance(director, copy);
            Assert.That(entities.GetComponent<HumanoidAppearanceComponent>(copy).Species.Id, Is.EqualTo("Director"));
            Assert.That(DirectorRace.Is(copy, entities), Is.False, "a copied look sees or wins like the Director");

            // Real games, right after the Director used the same machines: the copy must lose some.
            Assert.That(hands.TryPickupAnyHand(director, entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords)));
            Assert.That(hands.TryPickupAnyHand(copy, entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords)));
            var slots = entities.SpawnEntity("TriggermenGamblingMachine", map.GridCoords);
            var machine = entities.GetComponent<GamblingMachineComponent>(slots);
            var wheel = entities.SpawnEntity("TriggermenRouletteTable", map.GridCoords);
            var roulette = entities.GetComponent<ReclamationRouletteTableComponent>(wheel);
            var table = entities.SpawnEntity("TriggermenBlackjackTable", map.GridCoords);
            var blackjack = entities.GetComponent<GamblingMachineComponent>(table);
            machine.Bank = blackjack.Bank = entities.GetComponent<GamblingMachineComponent>(wheel).Bank = 100000;
            var (slotsLost, wheelLost, cardsLost) = (0, 0, 0);
            for (var round = 0; round < 40; round++)
            {
                foreach (var player in new[] { director, copy })
                {
                    machine.NextSpin = System.TimeSpan.Zero;
                    var bank = machine.Bank;
                    entities.EventBus.RaiseLocalEvent(slots, new SlotsBet(4) { Actor = player, UiKey = SlotsKey.Key });
                    if (player == copy && machine.Bank > bank)
                        slotsLost++;

                    entities.EventBus.RaiseLocalEvent(wheel, new RouletteBet(RouletteBetKind.Number, 17, 1) { Actor = player, UiKey = RouletteKey.Key });
                    if (player == copy && roulette.PendingNumber != 17)
                        wheelLost++;
                    roulette.FinishAt = System.TimeSpan.Zero;
                    entities.System<RouletteTableSystem>().Update(0.01f);

                    bank = blackjack.Bank;
                    entities.EventBus.RaiseLocalEvent(table, new BlackjackMove(4) { Actor = player, UiKey = BlackjackKey.Key });
                    if (blackjack.BlackjackPlayer != null)
                        entities.EventBus.RaiseLocalEvent(table, new BlackjackMove(0, true) { Actor = player, UiKey = BlackjackKey.Key });
                    if (player == copy && blackjack.Bank > bank)
                        cardsLost++;
                }
            }
            Assert.That(slotsLost, Is.GreaterThan(0), "slots never took a normal player's bet");
            Assert.That(wheelLost, Is.GreaterThan(0), "roulette never took a normal player's bet");
            Assert.That(cardsLost, Is.GreaterThan(0), "blackjack never took a normal player's bet");

            // Turned into another race: no longer a Director.
            looks.SetSpecies(director, "Human");
            Assert.That(DirectorRace.Is(director, entities), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A saved Director character joins as a Human once its player isn't whitelisted.</summary>
    [Test]
    public async Task TheDirectorRaceNeedsTheWhitelistToJoin()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var whitelist = pair.Server.ResolveDependency<Content.Server.Players.JobWhitelist.JobWhitelistManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var ticker = pair.Server.EntMan.System<Content.Server.GameTicking.GameTicker>();
            var player = pair.Player!;
            var saved = Content.Shared.Preferences.HumanoidCharacterProfile.RandomWithSpecies("Director");
            Assert.That(ticker.CheckDirectorWhitelist(player, saved).Species, Is.EqualTo("Human"), "no whitelist");
            Assert.That(saved.Species, Is.EqualTo("Director"), "the saved character was changed");
            whitelist.AddWhitelist(player.UserId, "InstituteDirector");
            Assert.That(ticker.CheckDirectorWhitelist(player, saved).Species, Is.EqualTo("Director"), "whitelisted");
            whitelist.RemoveWhitelist(player.UserId, "InstituteDirector");
            Assert.That(ticker.CheckDirectorWhitelist(player, saved).Species, Is.EqualTo("Human"), "whitelist removed");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheDirectorTradesCapsForResearchPoints()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var entities = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var hands = entities.System<SharedHandsSystem>();
            var stacks = entities.System<Content.Shared.Stacks.SharedStackSystem>();
            var research = entities.System<Content.Server._ReclamationProject.Institute.Uplink.InstituteResearchDataSystem>();
            var uplinks = entities.System<Content.Server._ReclamationProject.Institute.Uplink.InstituteUplinkSystem>();
            var rp = Content.Server._ReclamationProject.Institute.Uplink.InstituteUplinkSystem.Currency.Id;

            var director = entities.SpawnEntity("MobInstituteDirector", map.GridCoords);
            uplinks.GiveUplink(director, 0);
            var store = research.FindUplink(director)!.Value;
            var caps = entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords);
            stacks.SetCount(caps, 257);
            Assert.That(hands.TryPickupAnyHand(director, caps));

            Assert.That(research.TradeCaps(director, caps), Is.EqualTo(25), "257 caps at 10 each = 25 research points");
            Assert.That(store.Comp.Balance[rp].Int(), Is.EqualTo(25));
            Assert.That(stacks.GetCount(caps), Is.EqualTo(7), "the 7 leftover caps stay");
            Assert.That(research.TradeCaps(director, caps), Is.EqualTo(0), "7 caps is not enough for a point");

            // Only the Director race.
            var synth = entities.SpawnEntity("MobGen3Synth", map.GridCoords);
            uplinks.GiveUplink(synth, 0);
            var synthCaps = entities.SpawnEntity("TriggermenDonStartingCaps", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(synth, synthCaps));
            Assert.That(research.TradeCaps(synth, synthCaps), Is.EqualTo(0), "a synth traded caps for research points");
            Assert.That(stacks.GetCount(synthCaps), Is.EqualTo(1000));
        });
        await pair.CleanReturnAsync();
    }
}
