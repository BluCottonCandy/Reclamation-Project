using System.Threading;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Voting.Managers;
using Content.Shared._Misfits.RoundTimer;
using Content.Shared.CCVar;
using Content.Shared.Voting;
using Robust.Shared.Console;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests
{
    [TestFixture]
    public sealed class RoundEndTest
    {
        private sealed class RoundEndTestSystem : EntitySystem
        {
            public int RoundCount;
            public TimeSpan LastBroadcastDeadline;

            public override void Initialize()
            {
                base.Initialize();
                SubscribeLocalEvent<RoundEndSystemChangedEvent>(OnRoundEnd);
                SubscribeNetworkEvent<RoundTimerUpdatedEvent>(ev => LastBroadcastDeadline = ev.Deadline);
            }

            private void OnRoundEnd(RoundEndSystemChangedEvent ev)
            {
                Interlocked.Increment(ref RoundCount);
            }
        }

        [TestCase(false, 60)]
        [TestCase(true, 60)]
        [TestCase(false, 0)]
        [TestCase(true, 0)]
        public async Task ExtensionMovesDeadlinePastOriginalRoundEnd(bool vote, int shuttleExtension)
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings
            {
                InLobby = true, DummyTicker = false, Connected = true, Dirty = true,
            });
            var server = pair.Server;
            var ticker = server.System<GameTicker>();
            var roundEnd = server.System<RoundEndSystem>();
            var expectedStart = TimeSpan.Zero;
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(CCVars.EmergencyShuttleAutoCallTime, 30);
                server.CfgMan.SetCVar(CCVars.EmergencyShuttleAutoCallExtensionTime, shuttleExtension);
                server.CfgMan.SetCVar(CCVars.VoteExtendTime, 45);
                server.CfgMan.SetCVar(CCVars.VoteTimerAlone, 0);
                ticker.SetGamePreset("N14", force: true);
                Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo("N14"));
                var start = server.Timing.CurTime - TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(2);
                roundEnd.AutoCallStartTime = start;
                expectedStart = start + TimeSpan.FromMinutes(shuttleExtension > 0 ? shuttleExtension : 45);
                if (vote)
                    server.ResolveDependency<IVoteManager>()
                        .CreateStandardVote(pair.Player!, StandardVoteType.Extend);
                else
                    server.ResolveDependency<IConsoleHost>().ExecuteCommand("recallshuttle");
            });

            await pair.RunSeconds(3);
            await server.WaitAssertion(() =>
            {
                Assert.That(roundEnd.AutoCallStartTime, Is.EqualTo(expectedStart));
                Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            });
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(pair.Client.System<RoundEndTestSystem>().LastBroadcastDeadline,
                    Is.EqualTo(expectedStart + TimeSpan.FromMinutes(30)));
            });
            await pair.CleanReturnAsync();
        }

        [Test]
        public async Task Test()
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings
            {
                DummyTicker = false,
                Connected = true,
                Dirty = true
            });

            var server = pair.Server;

            var config = server.ResolveDependency<IConfigurationManager>();
            var sysManager = server.ResolveDependency<IEntitySystemManager>();
            var ticker = sysManager.GetEntitySystem<GameTicker>();
            var roundEndSystem = sysManager.GetEntitySystem<RoundEndSystem>();
            var sys = server.System<RoundEndTestSystem>();
            sys.RoundCount = 0;

            await server.WaitAssertion(() =>
            {
                config.SetCVar(CCVars.GameLobbyEnabled, true);
                config.SetCVar(CCVars.EmergencyShuttleMinTransitTime, 1f);
                config.SetCVar(CCVars.EmergencyShuttleDockTime, 1f);
                config.SetCVar(CCVars.RoundRestartTime, 1f);

                roundEndSystem.DefaultCooldownDuration = TimeSpan.FromMilliseconds(100);
                roundEndSystem.DefaultCountdownDuration = TimeSpan.FromMilliseconds(300);
            });

            await server.WaitAssertion(() =>
            {

                // Press the shuttle call button
                roundEndSystem.RequestRoundEnd();
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "Shuttle was called, but countdown time was not set");
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.False, "Started the shuttle, but didn't have to wait cooldown to press cancel button");
                });
                // Check that we can't recall the shuttle yet
                roundEndSystem.CancelRoundEndCountdown();
                Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "Shuttle was cancelled, even though the button was on cooldown");
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "We were waiting for the cooldown, but the round also ended");
                });
                // Recall the shuttle, which should trigger the cooldown again
                roundEndSystem.CancelRoundEndCountdown();
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Null, "Recalled shuttle, but countdown has not ended");
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.False, "Recalled shuttle, but cooldown has not been enabled");
                });
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                // Press the shuttle call button
                roundEndSystem.RequestRoundEnd();
            });

            await WaitForEvent(); // Wait for Cooldown

            await server.WaitAssertion(() =>
            {
                Assert.Multiple(() =>
                {
                    Assert.That(roundEndSystem.CanCallOrRecall(), Is.True, "We waited a while, but the cooldown is not expired");
                    Assert.That(roundEndSystem.ExpectedCountdownEnd, Is.Not.Null, "The countdown ended, but we just wanted the cooldown to end");
                });
            });

            await WaitForEvent(); // Wait for countdown to end round

            await CheckRunLevel(GameRunLevel.PostRound);

            await WaitForEvent(); // Wait for Restart

            await CheckRunLevel(GameRunLevel.PreRoundLobby);

            Task CheckRunLevel(GameRunLevel level)
            {
                return server.WaitAssertion(() =>
                {
                    Assert.That(ticker.RunLevel, Is.EqualTo(level));
                });
            }

            async Task WaitForEvent()
            {
                var timeout = Task.Delay(TimeSpan.FromSeconds(10));
                var currentCount = Thread.VolatileRead(ref sys.RoundCount);
                while (currentCount == Thread.VolatileRead(ref sys.RoundCount) && !timeout.IsCompleted)
                {
                    await pair.RunTicksSync(5);
                }
                if (timeout.IsCompleted) throw new TimeoutException("Event took too long to trigger");
            }

            // Need to clean self up
            await server.WaitAssertion(() =>
            {
                config.SetCVar(CCVars.GameLobbyEnabled, false);
                config.SetCVar(CCVars.EmergencyShuttleMinTransitTime, CCVars.EmergencyShuttleMinTransitTime.DefaultValue);
                config.SetCVar(CCVars.EmergencyShuttleDockTime, CCVars.EmergencyShuttleDockTime.DefaultValue);
                config.SetCVar(CCVars.RoundRestartTime, CCVars.RoundRestartTime.DefaultValue);

                roundEndSystem.DefaultCooldownDuration = TimeSpan.FromSeconds(30);
                roundEndSystem.DefaultCountdownDuration = TimeSpan.FromMinutes(4);
                ticker.RestartRound();
            });
            await pair.CleanReturnAsync();
        }
    }
}
