// #Reclamation Project - soldering extras for the energy weapon workbench.
using System.Numerics;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>Heat and solder of the pad under the iron, with the good zones marked in green.</summary>
public sealed class SolderGauges : Control
{
    public SolderCanvas? Source;

    public SolderGauges()
    {
        MinSize = new Vector2(510, 26);
        HorizontalAlignment = HAlignment.Center;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Source?.Board is not { } board)
            return;

        var pad = Source.Current;
        var row = PixelSize.Y / 2f;
        Bar(0f, 430f, pad?.Heat ?? 25f, SolderBoard.MeltHeat, SolderBoard.HotHeat, true);
        Bar(row, 150f, pad?.Solder ?? 0f, board.MinSolder, board.MaxSolder, false);

        void Bar(float top, float max, float value, float low, float high, bool heat)
        {
            var width = PixelSize.X;
            var height = row - 4f * UIScale;
            Fill(0f, width, "#0d1f19");
            if (heat)
            {
                Fill(0f, width * low / max, "#1d3d55");
                Fill(width * high / max, width, "#552319");
            }

            Fill(width * low / max, width * high / max, "#2c7a45");
            var at = width * Math.Clamp(value / max, 0f, 0.99f);
            Fill(at - 2f * UIScale, at + 2f * UIScale, "#ffffff");

            void Fill(float from, float to, string color) =>
                handle.DrawRect(new UIBox2(MathF.Round(from), top, MathF.Round(to), top + height), HardCanvas.Hex(color));
        }
    }
}

/// <summary>The tuning screen: line your wave up with the dotted one.</summary>
public sealed class WaveCanvas : Control
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly HardCanvas _canvas = new(170, 100, 1f);
    private Texture? _texture;

    public SolderBoard? Board;
    public Color Wave = Color.White;
    public Vector3 Dials = new(10, 20, 50);

    /// <summary>Stops the drift, so the screen shows the match that was locked in.</summary>
    public bool Held;

    private float _time;

    /// <summary>0 to 100.</summary>
    public float Match => Board == null ? 0f : Board.Match(Target(), Dials);

    public WaveCanvas()
    {
        IoCManager.InjectDependencies(this);
        MinSize = new Vector2(510, 300);
        HorizontalAlignment = HAlignment.Center;
    }

    /// <summary>The wave to match drifts around, so locking in takes timing.</summary>
    private Vector3 Target()
    {
        if (!Held)
            _time = (float) (_timing.RealTime.TotalSeconds % 100000);
        var t = _time;
        return new Vector3(
            Board!.Target[0] + Board.Drift * MathF.Sin(t / 1.7f + Board.Seed),
            Board.Target[1] + Board.Drift * MathF.Sin(t / 2.3f + 1f),
            Board.Target[2]);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (Board == null || !VisibleInTree)
            return;

        var c = _canvas;
        c.Pixels(0, 0, c.Width, c.Height, HardCanvas.Hex("#04160f"));
        var grid = HardCanvas.Hex("#1c5a42");
        for (var i = 0; i <= 10; i++)
            c.Pixels(c.Width * i / 10, 0, i == 5 ? 2 : 1, c.Height, grid);
        for (var i = 0; i <= 8; i++)
            c.Pixels(0, c.Height * i / 8, c.Width, i == 4 ? 2 : 1, grid);

        Line(Dials, Wave.WithAlpha(0.2f), 11, false);
        Line(Dials, Wave, 4, false);
        Line(Target(), HardCanvas.Hex("#eef6ee"), 3, true);
        _texture = c.Upload(_clyde);

        void Line(Vector3 wave, Color color, int thick, bool dotted)
        {
            for (var x = 0; x < c.Width; x++)
            {
                if (dotted && x / 3 % 2 == 1)
                    continue;
                var y = c.Height / 2f + MathF.Sin(x / (float) c.Width * (5f + wave.X * 0.22f) + wave.Z * 0.0628f) * (8f + wave.Y) * c.Height * 0.0042f;
                c.Pixels(x, HardCanvas.Round(y - thick / 2f), 1, thick, color);
            }
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_texture != null)
            handle.DrawTextureRect(_texture, UIBox2.FromDimensions(Vector2.Zero, PixelSize));
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        _texture = null;
        _canvas.Dispose();
    }
}
