#nullable enable
using System.Linq;
using Content.Shared._ReclamationProject.GunPlatforms;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - pressing a barrel in and tightening it down: every job can be won, and good work scores better.</summary>
public sealed class FitBenchTest
{
    [Test]
    public async Task EveryJobCanBeDone()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var random = server.ResolveDependency<IRobustRandom>();

        await server.WaitAssertion(() =>
        {
            foreach (var slot in Enum.GetValues<BallisticPartSlot>())
            foreach (var easy in new[] { false, true })
            for (var i = 0; i < 50; i++)
            {
                var board = FitBoard.Make(slot, 1 + i % 10, random, easy);
                Assert.Multiple(() =>
                {
                    Assert.That(board.Bolts, Is.InRange(1, 3), "too many bolts to be fun, or none at all");
                    Assert.That(board.SpecLow, Is.LessThan(board.SpecHigh));
                    Assert.That(board.SpecHigh, Is.LessThan(board.Stretch), "the green runs into the point where the bolt snaps");
                    // The press starts at nothing and jams at the end, so the whole green has to be between the two.
                    if (FitBoard.Headspaces(slot))
                    {
                        Assert.That(board.Headspace - board.Band, Is.GreaterThan(0f));
                        Assert.That(board.Headspace + board.Band, Is.LessThan(FitBoard.MaxDepth));
                    }
                    else
                    {
                        Assert.That(board.Headspace, Is.Zero);
                    }
                });
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheScoreMeansSomething()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var random = server.ResolveDependency<IRobustRandom>();

        await server.WaitAssertion(() =>
        {
            var board = FitBoard.Make(BallisticPartSlot.Barrel, 6, random);
            var right = Enumerable.Repeat(1f, board.Bolts).ToList();
            var tight = Enumerable.Repeat(board.SpecHigh + 0.05f, board.Bolts).ToList();
            var best = board.Score(right, board.Headspace, 0);

            Assert.Multiple(() =>
            {
                Assert.That(FitBoard.Grade(best), Is.EqualTo(FitGrade.Tuned), "a perfect job is not perfect");
                Assert.That(board.Score(right, board.Headspace, 1), Is.LessThan(best), "a slip cost nothing");
                Assert.That(board.Score(tight, board.Headspace, 0), Is.LessThan(best), "a bolt pulled too tight cost nothing");
                Assert.That(FitBoard.Grade(board.Score(tight, board.Headspace + board.Band, 2)), Is.EqualTo(FitGrade.Rough));

                Assert.That(board.Call(board.Headspace), Is.EqualTo(GaugeCall.Go));
                Assert.That(board.Call(0f), Is.EqualTo(GaugeCall.Shallow));
                Assert.That(board.Call(FitBoard.MaxDepth), Is.EqualTo(GaugeCall.Deep));
                Assert.That(board.Judge(1f), Is.EqualTo(BoltTorque.Spec));
                Assert.That(board.Judge(0.1f), Is.EqualTo(BoltTorque.Loose));
                Assert.That(board.Judge(board.Stretch), Is.EqualTo(BoltTorque.Stretched));

                var easy = FitBoard.Make(BallisticPartSlot.Barrel, 6, random, true);
                Assert.That(easy.Band, Is.GreaterThan(board.Band), "knowing the rifle did not help");
                Assert.That(easy.SpecHigh - easy.SpecLow, Is.GreaterThan(board.SpecHigh - board.SpecLow));
            });
        });

        await pair.CleanReturnAsync();
    }
}
