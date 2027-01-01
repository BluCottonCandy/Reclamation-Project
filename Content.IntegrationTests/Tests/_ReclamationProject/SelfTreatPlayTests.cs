using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.Medical.BioMonitor;
using Content.Shared._ReclamationProject.Medical.BioMonitor;
using Content.Shared._Shitmed.Targeting;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.IntegrationTests.Tests._ReclamationProject;

// #Reclamation Project - plays every new medical minigame with a pretend mouse, the way the text on screen says to.
// Set RP_DUMP_SCENES to a folder to save pictures of each game being played.
[TestFixture]
public sealed class SelfTreatPlayTests
{
    /// <summary>A mouse with its own clock, moving at a chosen speed.</summary>
    private sealed class Player
    {
        private const float Frame = 1f / 60f;
        public readonly SelfTreatGame Game;
        public int Mistakes;
        private readonly string _name;
        private readonly string _dump = System.Environment.GetEnvironmentVariable("RP_DUMP_SCENES");
        private double _now = 100;
        private Vector2 _at = new(200, 20);
        private int _shots;

        public Player(string name, SelfTreatStartMessage msg)
        {
            _name = name;
            Game = new SelfTreatGame(msg, () => _now);
            Game.Mistake += () => Mistakes++;
        }

        public Player Down(float x, float y)
        {
            _at = new Vector2(x, y);
            Game.MouseTo(_at);
            Game.MouseDown(_at);
            return Hold(Frame);
        }

        public Player To(float x, float y, float speed = 250f)
        {
            var from = _at;
            var to = new Vector2(x, y);
            var frames = System.Math.Max(1, (int) (Vector2.Distance(from, to) / speed / Frame));
            for (var i = 1; i <= frames; i++)
            {
                _at = Vector2.Lerp(from, to, i / (float) frames);
                _now += Frame;
                Game.MouseTo(_at);
                Game.Tick(Frame);
            }

            return this;
        }

        public Player Hold(float seconds)
        {
            for (var t = 0f; t < seconds; t += Frame)
            {
                _now += Frame;
                Game.Tick(Frame);
            }

            return this;
        }

        public Player Up()
        {
            Game.MouseUp(_at);
            return Hold(Frame);
        }

        public Player Drag(float x0, float y0, float x1, float y1, float speed = 250f) => Down(x0, y0).To(x1, y1, speed).Up();

        public Player Shot()
        {
            if (string.IsNullOrEmpty(_dump))
                return this;
            Directory.CreateDirectory(_dump);
            var image = Game.RenderScene();
            using var big = image.Clone(c => c.Resize(image.Width * 3, image.Height * 3, KnownResamplers.NearestNeighbor));
            big.SaveAsPng(Path.Combine(_dump, $"play-{_name}-{++_shots}.png"));
            return this;
        }
    }

    private static readonly Dictionary<string, (SelfTreatStartMessage Msg, System.Action<Player> Play)> Games = new()
    {
        ["bodywrap-chest"] = (new() { Kind = SelfTreatKind.BodyWrap, Steps = 4, Part = (ushort) TargetBodyPart.Torso }, p => Wrap(p, 46, 140, 202, 126, 116, 110, 17, 290, 4)),
        ["bodywrap-head"] = (new() { Kind = SelfTreatKind.BodyWrap, Steps = 4, Part = (ushort) TargetBodyPart.Head }, p => Wrap(p, 60, 92, 222, 76, 124, 60, 15, 282, 4)),
        ["splint"] = (new() { Kind = SelfTreatKind.Splint }, p =>
        {
            p.Down(202, 158).To(202, 100).Shot().To(202, 56).Up().Drag(202, 158, 202, 128);
            foreach (var x in new[] { 104, 202, 300 })
                p.Down(x, 50).To(x, 110).Shot().To(x, 150).Up();
        }),
        ["tourniquet"] = (new() { Kind = SelfTreatKind.Tourniquet }, p =>
        {
            p.Down(90, 150).To(150, 120).Shot().To(202, 92).Up().Down(242, 92);
            for (var a = 0f; a < 17.2f; a += 0.15f)
                p.To(202 + System.MathF.Cos(a) * 40, 92 + System.MathF.Sin(a) * 40, 300);
            p.Shot().Up();
        }),
        ["drip-blood"] = (new() { Kind = SelfTreatKind.Drip }, Drip),
        ["drip-radaway"] = (new() { Kind = SelfTreatKind.Drip, Look = "radaway" }, Drip),
        ["stimpak"] = (new() { Kind = SelfTreatKind.AutoInject, Look = "stimpak" }, Auto),
        ["superstimpak"] = (new() { Kind = SelfTreatKind.AutoInject, Look = "superstimpak" }, Auto),
        ["antidote"] = (new() { Kind = SelfTreatKind.AutoInject, Look = "antidote" }, Auto),
        ["medx"] = (new() { Kind = SelfTreatKind.Syringe, Look = "medx" }, Plunger),
        ["syringe"] = (new() { Kind = SelfTreatKind.Syringe, Look = "syringe", Liquid = Robust.Shared.Maths.Color.Gold, LevelTo = 0.6f }, Plunger),
        ["burn"] = (new() { Kind = SelfTreatKind.Burn }, p =>
        {
            p.Down(85, 48);
            for (var y = 48; y <= 150; y += 20)
                p.To(320, y).To(320, y + 10).To(85, y + 10).Shot();
            p.Up();
        }),
        ["stitch"] = (new() { Kind = SelfTreatKind.Stitch }, p =>
        {
            p.Down(50, 50);
            for (var i = 0; i < 5; i++)
            {
                p.To(110 + i * 46, 72).To(118 + i * 46, 120);
                if (i == 2)
                    p.Shot();
            }

            p.Up().Down(200, 130).To(280, 130).Shot().To(345, 130).Up();
        }),
        ["clean"] = (new() { Kind = SelfTreatKind.Clean }, p =>
        {
            for (var i = 0; i < 5; i++)
            {
                p.Down(202 + System.MathF.Cos(i * 2.4f) * (20 + i * 9), 98 + System.MathF.Sin(i * 2.4f) * (8 + i * 3)).To(320, 150);
                if (i == 1)
                    p.Shot();
                p.Up();
            }

            p.Down(160, 80);
            for (var i = 0; i < 6; i++)
            {
                p.To(240, 80, 150).To(160, 80, 150);
                if (i == 1)
                    p.Shot();
            }

            p.Up();
        }),
        ["surgery"] = (new() { Kind = SelfTreatKind.Surgery, Look = "lungs" }, p => Operate(p, false)),
        ["cutoff-arm"] = (new() { Kind = SelfTreatKind.CutOff, Part = (ushort) TargetBodyPart.LeftArm, Tourniquet = true }, p => CutOff(p, 34)),
        ["cutoff-leg"] = (new() { Kind = SelfTreatKind.CutOff, Part = (ushort) TargetBodyPart.RightLeg }, p => CutOff(p, 42)),
        ["cutoff-hand"] = (new() { Kind = SelfTreatKind.CutOff, Part = (ushort) TargetBodyPart.LeftHand, Tourniquet = true }, p => CutOff(p, 26)),
        ["cutoff-foot"] = (new() { Kind = SelfTreatKind.CutOff, Part = (ushort) TargetBodyPart.LeftFoot, Tourniquet = true }, p => CutOff(p, 30)),
        ["cutoff-head"] = (new() { Kind = SelfTreatKind.CutOff, Part = (ushort) TargetBodyPart.Head }, p => CutOff(p, 26)),
        ["puton-arm"] = (new() { Kind = SelfTreatKind.PutOn, Part = (ushort) TargetBodyPart.LeftArm }, p => PutOn(p, 34)),
        ["puton-leg"] = (new() { Kind = SelfTreatKind.PutOn, Part = (ushort) TargetBodyPart.RightLeg }, p => PutOn(p, 42)),
        ["puton-hand"] = (new() { Kind = SelfTreatKind.PutOn, Part = (ushort) TargetBodyPart.LeftHand }, p => PutOn(p, 26)),
        ["puton-foot"] = (new() { Kind = SelfTreatKind.PutOn, Part = (ushort) TargetBodyPart.LeftFoot }, p => PutOn(p, 30)),
        ["puton-head"] = (new() { Kind = SelfTreatKind.PutOn, Part = (ushort) TargetBodyPart.Head }, p => PutOn(p, 26)),
        ["takeout-kidneys"] = (new() { Kind = SelfTreatKind.TakeOut, Look = "kidneys" }, TakeOut),
        ["takeout-brain"] = (new() { Kind = SelfTreatKind.TakeOut, Look = "brain" }, TakeOut),
        ["putin-heart"] = (new() { Kind = SelfTreatKind.PutIn, Look = "heart" }, PutIn),
        ["putin-appendix"] = (new() { Kind = SelfTreatKind.PutIn, Look = "appendix" }, PutIn),
        ["surgery-packed"] = (new() { Kind = SelfTreatKind.Surgery, Look = "heart", Packed = true }, p => Operate(p, true)),
    };

    private static void Wrap(Player p, float padX, float padY, float woundX, float woundY, float start, float y0, float step, float right, int strips)
    {
        p.Shot().Drag(padX, padY, woundX, woundY).Down(start, y0);
        for (var i = 0; i < strips; i++)
        {
            p.To(right, y0 + i * step, 600);
            if (i == 1)
                p.Shot();
            p.To((start + right) / 2, y0 + i * step, 600);
            if (i == 2)
                p.Shot();
            p.To(start - 8, y0 + i * step, 600);
        }

        p.Up().Shot();
    }

    private static void Drip(Player p) =>
        p.Down(336, 44).To(100, 131).Shot().Up().Down(322, 140).To(322, 44).Hold(1.5f).Shot().Hold(3f).Up();

    private static void Auto(Player p) =>
        p.Shot().Down(214, 126).To(112, 136).Up().Shot().Down(206, 60).To(166, 100).Hold(1.2f).Shot().Hold(1.6f).Up();

    private static void Plunger(Player p) =>
        p.Shot().Down(214, 126).To(112, 136).Up().Down(205, 40).To(175, 70, 70).Shot().To(140, 105, 70).Up().Shot();

    private static void Operate(Player p, bool packed)
    {
        p.Down(202, 38).To(202, 100, 120).Shot().To(202, 151, 120).Up();
        p.Drag(210, 96, 275, 96).Down(190, 96).To(150, 96).Shot().To(125, 96).Up();
        if (packed)
            p.Shot().Drag(202, 96, 310, 96);
        p.Shot();
        foreach (var (x, y) in new[] { (176, 86), (222, 112), (226, 74) })
            p.Down(x, y).Hold(0.8f).Up();
        p.Down(150, 80).To(172, 92).To(190, 104).Shot().To(208, 88).To(228, 100).Up();
        p.Down(202, 148).To(202, 90, 120).Shot().To(202, 37, 120).Up().Shot();
    }

    /// <param name="h">Half the thickness of the limb.</param>
    private static void CutOff(Player p, float h)
    {
        p.Shot().Down(170, 100 - h).To(170, 101 + h, 120).Up().Down(170, 75);
        for (var i = 0; i < 24; i++)
        {
            p.To(170, 125, 500).To(170, 75, 500);
            if (i is 2 or 10)
                p.Shot();
        }

        p.Up().Shot().Hold(1.2f).Shot();
        foreach (var (x, y) in new[] { (176, 74), (236, 88), (192, 134) })
            p.Down(x, y).Hold(0.9f).Up();
        p.Down(148, 48);
        for (var y = 48; y <= 156; y += 18)
        {
            p.To(256, y).To(256, y + 9).To(148, y + 9);
            if (y == 84)
                p.Shot();
        }

        p.Up().Shot();
    }

    private static void PutOn(Player p, float h)
    {
        p.Shot().Down(330, 134).To(260, 110).Shot().To(200, 100).Up().Down(130, 100 - h);
        for (var i = 0; i < 5; i++)
        {
            p.To(i % 2 == 0 ? 158 : 182, 109 - h + i * (h * 2 - 18) / 4);
            if (i == 2)
                p.Shot();
        }

        p.Up().Down(170, 100 + h).To(170, 100, 120).Shot().To(170, 99 - h, 120).Up().Shot();
    }

    private static readonly Vector2[] Connections = { new(158, 79), new(247, 81), new(204, 125) };

    private static void Opened(Player p) =>
        p.Shot().Drag(202, 38, 202, 151, 120).Drag(210, 96, 275, 96).Drag(190, 96, 125, 96);

    private static void TakeOut(Player p)
    {
        Opened(p);
        foreach (var (x, y) in new[] { (135, 69), (271, 72), (205, 140) })
            p.Down(x, y).Hold(0.4f).Shot().Hold(0.5f).Up();
        foreach (var at in Connections)
            p.Drag(at.X, at.Y + 8, at.X, at.Y - 8).Shot();
        p.Down(202, 98).To(280, 105).Shot().To(350, 112).Up().Drag(202, 148, 202, 37, 120).Shot();
    }

    private static void PutIn(Player p)
    {
        Opened(p);
        p.Shot().Down(350, 112).To(270, 105).Shot().To(204, 99).Up();
        foreach (var at in Connections)
            p.Drag(at.X, at.Y + 8, at.X, at.Y - 8).Shot();
        p.Drag(202, 148, 202, 37, 120).Shot();
    }

    [Test]
    public async Task EveryNewMinigameCanBeWonCleanly()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var (name, (msg, play)) in Games)
                {
                    var player = new Player(name, msg);
                    play(player);
                    Assert.That(player.Game.Finished, $"{name}: doing what it says wins it");
                    Assert.That(player.Mistakes, Is.Zero, $"{name}: no mistakes when done properly");
                    player.Game.Dispose();
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MessingUpCounts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            var sloppy = new Dictionary<string, System.Action<Player>>
            {
                ["tourniquet"] = p =>
                {
                    p.Drag(90, 150, 202, 92).Down(242, 92);
                    for (var a = 0f; a < 26f; a += 0.15f)
                        p.To(202 + System.MathF.Cos(a) * 40, 92 + System.MathF.Sin(a) * 40, 300);
                },
                ["drip-blood"] = p => p.Drag(336, 44, 100, 165),
                ["stimpak"] = p => p.Drag(214, 126, 112, 136).Down(206, 60).To(166, 100).Hold(0.3f).To(240, 100),
                ["medx"] = p => p.Drag(214, 126, 112, 136).Down(205, 40).To(140, 105, 400),
                ["burn"] = p => p.Down(85, 96).To(320, 96, 2000).To(85, 96, 2000),
                ["stitch"] = p => p.Down(50, 50).To(110, 72).To(300, 150, 2500),
                ["clean"] = p => p.Drag(222, 98, 230, 98),
                ["surgery"] = p => p.Down(202, 38).To(240, 60),
                ["cutoff-arm"] = p =>
                {
                    p.Drag(170, 66, 170, 135, 120).Down(170, 75);
                    for (var i = 0; i < 8; i++)
                        p.To(170, 125, 1600).To(170, 75, 1600);
                },
                ["cutoff-leg"] = p => p.Down(170, 58).To(210, 80),
                ["puton-arm"] = p =>
                {
                    p.Drag(330, 134, 200, 100).Down(130, 66);
                    for (var i = 0; i < 5; i++)
                        p.To(i % 2 == 0 ? 158 : 182, 75 + i * 12.5f);
                    p.Up().Down(170, 134).To(230, 120);
                },
                ["takeout-kidneys"] = p =>
                {
                    Opened(p);
                    foreach (var (x, y) in new[] { (135, 69), (271, 72), (205, 140) })
                        p.Down(x, y).Hold(0.9f).Up();
                    p.Drag(170, 98, 204, 98);
                },
                ["putin-heart"] = p =>
                {
                    Opened(p);
                    p.Down(350, 112).To(202, 98, 900).To(350, 112, 900);
                },
            };
            Assert.Multiple(() =>
            {
                foreach (var (name, play) in sloppy)
                {
                    var player = new Player("sloppy", Games[name].Msg);
                    play(player);
                    Assert.That(player.Mistakes, Is.GreaterThan(0), $"{name}: doing it wrong hurts");
                    Assert.That(player.Game.Finished, Is.False, $"{name}: and it isn't done yet");
                    player.Game.Dispose();
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SpritesAreReadPixelForPixel()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            var res = IoCManager.Resolve<IResourceManager>();
            var files = res.ContentFindFiles(new ResPath("/Textures/_ReclamationProject/Interface/MedicalMinigames/")).Where(f => f.Extension == "png").ToList();
            Assert.That(files, Has.Count.GreaterThan(20));
            foreach (var file in files)
            {
                using var stream = res.ContentFileRead(file);
                using var image = Image.Load<Rgba32>(stream);
                var sprite = PixelSprite.Get(file.FilenameWithoutExtension);
                Assert.That((sprite.W, sprite.H), Is.EqualTo((image.Width, image.Height)));
                for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    var p = image[x, y];
                    var c = sprite[x, y];
                    if (c.AByte != p.A || p.A > 0 && (c.RByte, c.GByte, c.BByte) != (p.R, p.G, p.B))
                        Assert.Fail($"{file.Filename} differs at {x},{y}");
                }
            }
        });
        await pair.CleanReturnAsync();
    }
}
