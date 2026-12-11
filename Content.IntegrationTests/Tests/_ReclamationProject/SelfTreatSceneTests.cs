using System.IO;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - the self-treat minigame scenes draw the mock-up's art (rendered without a screen).
// Set RP_DUMP_SCENES to a folder to save each scene as a PNG for a visual check.
[TestFixture]
public sealed class SelfTreatSceneTests
{
    [Test]
    public async Task EveryMinigameSceneDraws()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        var dump = System.Environment.GetEnvironmentVariable("RP_DUMP_SCENES");

        await client.WaitAssertion(() =>
        {
            var cases = new (string Name, SelfTreatStartMessage Msg)[]
            {
                ("wrap", new SelfTreatStartMessage { Kind = SelfTreatKind.Wrap, Steps = 4 }),
                ("bone", new SelfTreatStartMessage { Kind = SelfTreatKind.SetBone, Steps = 1 }),
                ("pull", new SelfTreatStartMessage { Kind = SelfTreatKind.Pull, Steps = 1 }),
                ("pull-deep", new SelfTreatStartMessage { Kind = SelfTreatKind.Pull, Steps = 1, Deep = true }),
                ("pull-shrapnel", new SelfTreatStartMessage { Kind = SelfTreatKind.Pull, Steps = 1, Prototype = "Shrapnel" }),
                ("pack", new SelfTreatStartMessage { Kind = SelfTreatKind.Pack, Steps = 2 }),
            };

            foreach (var (name, msg) in cases)
            {
                var game = new SelfTreatGame(msg);
                var image = game.RenderScene();
                var opaque = 0;
                for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    if (image[x, y].A > 0)
                        opaque++;
                }

                if (!string.IsNullOrEmpty(dump))
                {
                    Directory.CreateDirectory(dump);
                    using var big = image.Clone(c => c.Resize(image.Width * 3, image.Height * 3, KnownResamplers.NearestNeighbor));
                    big.SaveAsPng(Path.Combine(dump, $"{name}.png"));
                }

                // 135 x 59 pixels. The arm in the wrap scene is the smallest thing drawn (about 30%).
                Assert.That(opaque, Is.GreaterThan(image.Width * image.Height / 5), $"{name} scene drew");

                game.Dispose();
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public void PullRipMapsOntoServerBands()
    {
        Assert.That(SelfTreatGame.RipToRough(0f), Is.LessThan(0.34f), "slow pull = clean");
        Assert.That(SelfTreatGame.RipToRough(0.3f), Is.InRange(0.34f, 0.7f), "a bit fast = extra bleeding");
        Assert.That(SelfTreatGame.RipToRough(0.8f), Is.GreaterThanOrEqualTo(0.7f), "ripped out = heavy bleeding");
    }
}
