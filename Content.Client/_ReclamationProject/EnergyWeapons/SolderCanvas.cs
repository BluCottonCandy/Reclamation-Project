using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.EnergyWeapons;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._ReclamationProject.EnergyWeapons;

/// <summary>
/// #Reclamation Project - the circuit board. First drag wires between matching letters, then solder both ends:
/// rest the iron on a pad until it's hot, hold the mouse button to feed solder, and lift off before it burns.
/// </summary>
public sealed class SolderCanvas : Control
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float BoardHeight = 8.35f;
    private const float PixelsPerUnit = 17f;
    private const float IronHeat = 350f;
    private const float MaxSolder = 150f;

    private static readonly string[] WireColors = { "#d8402f", "#2f7fd8", "#e8c12e", "#8d4fd0", "#2fae5c", "#e07ab8" };
    private static readonly SoundSpecifier Ding = new SoundPathSpecifier("/Audio/Machines/ding.ogg");
    private static readonly SoundSpecifier Sizzle = new SoundPathSpecifier("/Audio/Effects/sizzle.ogg");
    private static readonly SoundSpecifier Burn = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    public sealed class Pad
    {
        public int Hole;
        public int Wire;
        public float Heat = 25f;
        public float Solder;
        public float Damage;
        public bool Cold;
        public float Reheated;
        public bool Big;
        public bool Scorched;
        public float FullAt = -99f;
        public float GoodAt = -99f;
    }

    private record struct Smoke(Vector2 At, float Time, string Color);

    private readonly HardCanvas _canvas = new(170, 142, PixelsPerUnit);
    private readonly HardCanvas _background = new(170, 142, PixelsPerUnit);
    private readonly List<Smoke> _smoke = new();
    private System.Random _random = new();
    private Texture? _texture;
    private EntityUid? _sizzle;

    public SolderBoard? Board { get; private set; }
    public List<List<int>> Routes { get; private set; } = new();
    public List<Pad> Pads { get; private set; } = new();

    /// <summary>False while wiring, true while soldering.</summary>
    public bool Soldering { get; private set; }
    public bool Locked;
    public bool Wick;
    public int Burns { get; private set; }
    public Pad? Current { get; private set; }
    public float Dirt { get; private set; } = 0.1f;
    private int _streak;

    private Vector2 _iron = new(8, 5);
    private bool _inside;
    private bool _feeding;
    private int _dragging = -1;

    public event Action? OnChanged;
    public event Action? OnBurn;
    /// <summary>A line of text for under the board, and whether it's good news.</summary>
    public event Action<string, bool>? OnSay;

    public SolderCanvas()
    {
        IoCManager.InjectDependencies(this);
        MinSize = new Vector2(510, 426);
        HorizontalAlignment = HAlignment.Center;
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    private float Now => (float) _timing.RealTime.TotalSeconds;
    public int WireUsed => Routes.Sum(r => Math.Max(0, r.Count - 1));
    public bool AllSoldered => Board != null && Pads.All(p => Judge(p) != SolderJoint.Empty && p.Heat < SolderBoard.SetHeat);
    public SolderJoint Judge(Pad pad) => Board!.Judge(pad.Solder, pad.Cold);

    public void Start(SolderBoard board)
    {
        Board = board;
        _random = new System.Random(board.Seed);
        Routes = board.Wires.Select(_ => new List<int>()).ToList();
        Pads = board.Wires.SelectMany((w, i) => new[] { w.X, w.Y }.Select(hole => new Pad { Hole = hole, Wire = i, Big = _random.NextSingle() < 0.25f })).ToList();
        Soldering = Wick = Locked = _feeding = false;
        Burns = _streak = 0;
        Dirt = 0.1f;
        Current = null;
        _dragging = -1;
        _smoke.Clear();
        PaintBackground();
        OnChanged?.Invoke();
    }

    public void ClearWires()
    {
        if (Soldering)
            return;
        foreach (var route in Routes)
            route.Clear();
        OnChanged?.Invoke();
    }

    /// <summary>Counts a burn, here or from tuning badly.</summary>
    public void AddBurn(string why)
    {
        Burns++;
        Play(Burn, -6f);
        OnSay?.Invoke(Loc.GetString("energy-solder-burn", ("why", why), ("count", Burns), ("max", SolderBoard.MaxBurns)), false);
        OnBurn?.Invoke();
        OnChanged?.Invoke();
    }

    #region Wiring

    private static Vector2 Centre(int hole)
    {
        var at = SolderBoard.At(hole);
        return new Vector2(at.X + 0.5f, at.Y + 0.5f);
    }

    public bool Wired(int wire)
    {
        var route = Routes[wire];
        var ends = Board!.Wires[wire];
        return route.Count > 1 && (route[0] == ends.X && route[^1] == ends.Y || route[0] == ends.Y && route[^1] == ends.X);
    }

    private int WireAt(int hole) => Board!.Wires.FindIndex(w => w.X == hole || w.Y == hole);

    private void Extend(int to)
    {
        var route = Routes[_dragging];
        for (var guard = 0; guard < 20 && route[^1] != to; guard++)
        {
            var at = SolderBoard.At(route[^1]);
            var goal = SolderBoard.At(to);
            var sideways = Math.Abs(goal.X - at.X) >= Math.Abs(goal.Y - at.Y) && goal.X != at.X;
            var next = sideways ? SolderBoard.Hole(at.X + Math.Sign(goal.X - at.X), at.Y) : SolderBoard.Hole(at.X, at.Y + Math.Sign(goal.Y - at.Y));

            if (route.Count > 1 && route[^2] == next)
            {
                route.RemoveAt(route.Count - 1);
                continue;
            }

            if (Wired(_dragging) || Board!.Blocked.Contains(next))
                return;
            var owner = WireAt(next);
            if (owner >= 0 && owner != _dragging || Routes.Any(r => r.Contains(next)))
                return;
            if (WireUsed >= Board.Spool)
            {
                OnSay?.Invoke(Loc.GetString("energy-solder-spool-empty"), false);
                return;
            }

            route.Add(next);
        }
    }

    #endregion

    #region Mouse

    private Vector2 ToBoard(Vector2 pixel) => pixel / (PixelSize.X / 10f);

    private static int HoleAt(Vector2 at) =>
        at.X < 0 || at.Y < 0 || at.X >= SolderBoard.Width || at.Y >= SolderBoard.Height ? -1 : SolderBoard.Hole((int) at.X, (int) at.Y);

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        var at = ToBoard(args.RelativePixelPosition);
        _iron = Vector2.Clamp(at, Vector2.Zero, new Vector2(10f, BoardHeight));
        _inside = true;
        if (Soldering || _dragging < 0 || Board == null)
            return;

        var hole = HoleAt(at);
        if (hole < 0)
            return;
        Extend(hole);
        OnChanged?.Invoke();
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _inside = false;
        _feeding = false;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || Board == null || Locked)
            return;

        args.Handle();
        if (Soldering)
        {
            _feeding = true;
            return;
        }

        var hole = HoleAt(ToBoard(args.RelativePixelPosition));
        if (hole < 0)
            return;

        var wire = WireAt(hole);
        if (wire >= 0)
        {
            _dragging = wire;
            Routes[wire] = new List<int> { hole };
        }
        else
        {
            _dragging = Routes.FindIndex(r => r.Contains(hole));
            if (_dragging >= 0)
            {
                var keep = Routes[_dragging].IndexOf(hole) + 1;
                Routes[_dragging].RemoveRange(keep, Routes[_dragging].Count - keep);
            }
        }

        OnChanged?.Invoke();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _feeding = false;
        if (_dragging < 0)
            return;

        _dragging = -1;
        if (!Soldering && Enumerable.Range(0, Routes.Count).All(Wired))
        {
            Soldering = true;
            OnSay?.Invoke(Loc.GetString("energy-solder-all-wired"), true);
        }

        OnChanged?.Invoke();
    }

    #endregion

    #region Heat and solder

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (Board == null || !VisibleInTree)
            return;

        if (Soldering)
            Step(MathF.Min(0.05f, args.DeltaSeconds));
        Draw();
        _texture = _canvas.Upload(_clyde);
    }

    private void Step(float dt)
    {
        var now = Now;
        var working = _inside && !Locked;
        Current = working
            ? Pads.Where(p => Vector2.Distance(Centre(p.Hole), _iron) < 0.62f).MinBy(p => Vector2.Distance(Centre(p.Hole), _iron))
            : null;

        var onSponge = working && _iron.X is > 0.2f and < 2.5f && _iron.Y > 7.1f;
        if (onSponge)
        {
            Dirt = Math.Max(0f, Dirt - 2.5f * dt);
            if (_random.NextSingle() < 0.4f)
                _smoke.Add(new Smoke(_iron, now, "#ebf5fa"));
        }

        foreach (var pad in Pads)
        {
            var wasMolten = pad.Heat >= SolderBoard.SetHeat && pad.Solder > 2f;
            if (pad == Current)
            {
                HeatPad(pad, dt, now);
                if (pad.Damage >= Board!.BurnLimit)
                {
                    (pad.Solder, pad.Heat, pad.Damage, pad.Cold, pad.Scorched) = (0f, 160f, 0f, false, true);
                    _feeding = false;
                    AddBurn(Loc.GetString("energy-solder-burnt-pad"));
                    break;
                }
            }
            else
            {
                pad.Heat = 25f + (pad.Heat - 25f) * MathF.Exp(-0.9f * dt);
                pad.Damage = Math.Max(0f, pad.Damage - 0.6f * dt);
            }

            if (wasMolten && pad.Heat < SolderBoard.SetHeat && pad.Solder > 2f)
                Hardened(pad, now);
        }

        _smoke.RemoveAll(s => now - s.Time > 1.5f);
        SetSizzle(onSponge && Dirt > 0.02f || Current is { Heat: > SolderBoard.MeltHeat } && (_feeding || Wick));
    }

    private void HeatPad(Pad pad, float dt, float now)
    {
        pad.Heat += (25f + (IronHeat - 25f) * 0.9f - pad.Heat) * (1f - MathF.Exp(-1.8f * (pad.Big ? 0.65f : 1f) * (1f - 0.6f * Dirt) * dt));
        Dirt = Math.Min(1f, Dirt + 0.05f * dt);

        if (Wick)
        {
            if (pad.Heat >= 215f)
                pad.Solder = Math.Max(0f, pad.Solder - 75f * dt);
        }
        else if (_feeding)
        {
            var before = pad.Solder;
            if (pad.Heat >= SolderBoard.MeltHeat)
            {
                pad.Solder += 52f * dt;
                pad.Heat -= 22f * dt;
            }
            else if (pad.Heat > 150f)
            {
                pad.Solder += 14f * dt;
                pad.Cold = true;
                pad.Reheated = 0f;
            }

            pad.Solder = Math.Min(MaxSolder, pad.Solder);
            var enough = Board!.MinSolder + 6f;
            if (before < enough && pad.Solder >= enough)
            {
                pad.FullAt = now;
                Play(Ding, -14f, 0.9f);
                OnSay?.Invoke(Loc.GetString("energy-solder-enough"), true);
            }
        }

        if (pad.Cold && pad.Heat > 230f && (pad.Reheated += dt) > 0.15f)
            pad.Cold = false;

        if (pad.Heat > SolderBoard.HotHeat)
        {
            var before = pad.Damage;
            pad.Damage += (pad.Heat - SolderBoard.HotHeat) / 60f * dt;
            var half = Board!.BurnLimit * 0.5f;
            if (before < half && pad.Damage >= half)
                OnSay?.Invoke(Loc.GetString("energy-solder-too-hot"), false);
        }

        if (pad.Heat > 190f && _random.NextSingle() < (_feeding ? 0.55f : 0.12f))
            _smoke.Add(new Smoke(_iron, now, pad.Damage > Board!.BurnLimit * 0.4f ? "#463c37" : "#d7dee1"));
    }

    private void Hardened(Pad pad, float now)
    {
        var joint = Judge(pad);
        var good = joint == SolderJoint.Good;
        _streak = good ? _streak + 1 : 0;
        if (good)
        {
            pad.GoodAt = now;
            Play(Ding, -9f, 1f + 0.06f * Math.Min(8, _streak));
        }

        if (joint != SolderJoint.Empty)
        {
            var text = AllSoldered && Pads.All(p => Judge(p) == SolderJoint.Good) ? Loc.GetString("energy-solder-all-good")
                : good && _streak > 1 ? Loc.GetString("energy-solder-streak", ("count", _streak))
                : Loc.GetString($"energy-solder-joint-{joint.ToString().ToLowerInvariant()}");
            OnSay?.Invoke(text, good);
        }

        OnChanged?.Invoke();
    }

    private void Play(SoundSpecifier sound, float volume, float pitch = 1f) =>
        _entities.System<SharedAudioSystem>().PlayGlobal(sound, Filter.Local(), false, AudioParams.Default.WithVolume(volume).WithPitchScale(pitch));

    private void SetSizzle(bool on)
    {
        if (on == _sizzle is not null)
            return;

        var audio = _entities.System<SharedAudioSystem>();
        if (on)
            _sizzle = audio.PlayGlobal(Sizzle, Filter.Local(), false, AudioParams.Default.WithVolume(-12f).WithLoop(true))?.Entity;
        else
            _sizzle = audio.Stop(_sizzle);
    }

    /// <summary>Lifts the iron: no more sizzling or feeding.</summary>
    public void Rest()
    {
        _feeding = false;
        _inside = false;
        SetSizzle(false);
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Rest();
        _texture = null;
        _canvas.Dispose();
    }

    #endregion

    #region Drawing

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (_texture != null)
            handle.DrawTextureRect(_texture, UIBox2.FromDimensions(Vector2.Zero, PixelSize));
    }

    private void PaintBackground()
    {
        var c = _background;
        var p = c.Px;
        c.Rect(0, 0, 10, 8.4f, "#36424a");
        for (var x = 0; x < c.Width; x += 2)
        for (var y = 0; y < c.Height; y += 2)
            c.Pixels(x + y / 2 % 2, y, 1, 1, HardCanvas.Hex("#2e3a41"));

        c.Rect(0.1f, 0.12f, 9.9f, 6.92f, "#071d14");
        c.Box(0.06f, 0.06f, 9.9f, 6.9f, "#1d7a52", "#2da06a", "#0f5236", "#05231a");
        for (var i = 0; i < 34; i++)
        {
            var at = new Vector2(_random.Next(9) + 1, _random.Next(6) + 1);
            for (var k = 0; k < 3; k++)
            {
                var length = 1 + _random.Next(3);
                var step = _random.Next(4) switch { 0 => new Vector2(length, 0), 1 => new Vector2(-length, 0), 2 => new Vector2(0, length), _ => new Vector2(0, -length) };
                var next = Vector2.Clamp(at + step, new Vector2(0.6f, 0.6f), new Vector2(9.4f, 6.4f));
                c.Line(at, next, i % 3 != 0 ? "#2fae6e" : "#1f8a55", i % 4 != 0 ? 2 : 3);
                at = next;
            }
        }

        for (var hole = 0; hole < SolderBoard.Holes; hole++)
        {
            var at = Centre(hole);
            c.Ring(at.X, at.Y, 0.15f, "#b8903c");
            c.Disc(at.X, at.Y, 0.07f, "#0d2117");
        }

        for (var i = 0; i < Board!.Blocked.Count; i++)
        {
            var (x, y) = Centre(Board.Blocked[i]);
            c.Rect(x - 0.47f, y - 0.47f, 0.94f, p, "#cfe0d6");
            c.Rect(x - 0.47f, y + 0.46f, 0.94f, p, "#cfe0d6");
            c.Rect(x - 0.47f, y - 0.47f, p, 0.94f, "#cfe0d6");
            c.Rect(x + 0.46f, y - 0.47f, p, 0.94f, "#cfe0d6");
            PaintComponent(c, x, y, i % 6);
        }

        c.Box(0.2f, 7.1f, 2.2f, 1f, "#2b3338", null, null, "#0d1113");
        c.Box(0.3f, 7.2f, 2f, 0.8f, "#e0bb3e", "#f6da71", "#a8801c", "#3b2c06");
        for (var i = 0; i < 40; i++)
            c.Dot(0.4f + _random.NextSingle() * 1.8f, 7.3f + _random.NextSingle() * 0.6f, "#b8921f", 2);
        c.Text("SPONGE", 1.3f, 7.8f, "#4a3500", 1);
        PaintSpool(3.35f, "#8f9aa0", "#dfe7ea", "#aab4ba");
        PaintSpool(4.6f, "#c87a3c", "#f0a768", "#a85c22");

        void PaintSpool(float x, string outer, string middle, string inner)
        {
            c.Disc(x, 7.6f, 0.52f, "#0d1113");
            c.Disc(x, 7.6f, 0.48f, outer);
            c.Ring(x, 7.6f, 0.36f, middle);
            c.Ring(x, 7.6f, 0.26f, inner);
            c.Disc(x, 7.6f, 0.14f, "#2c3438");
            c.Dot(x - 0.2f, 7.38f, "#ffffff66", 2);
        }
    }

    /// <summary>Resistors, a capacitor, a chip, a lamp and a ceramic disc, so the board looks like a real one.</summary>
    private void PaintComponent(HardCanvas c, float x, float y, int kind)
    {
        switch (kind)
        {
            case 0 or 3:
                var upright = _random.NextSingle() > 0.5f;
                var (w, h) = upright ? (0.3f, 0.62f) : (0.62f, 0.3f);
                if (upright)
                    c.Rect(x - 0.05f, y - 0.46f, 0.1f, 0.92f, "#8e989c");
                else
                    c.Rect(x - 0.46f, y - 0.05f, 0.92f, 0.1f, "#8e989c");
                c.Box(x - w / 2, y - h / 2, w, h, "#d9b073", "#f0d3a2", "#9b7340", "#160f06");
                var bands = new[] { "#7a3b16", "#15181a", "#d8402f", "#d9a520" };
                for (var i = 0; i < bands.Length; i++)
                {
                    var o = -0.21f + i * 0.12f;
                    if (upright)
                        c.Rect(x - w / 2, y + o, w, 0.055f, bands[i]);
                    else
                        c.Rect(x + o, y - h / 2, 0.055f, h, bands[i]);
                }

                break;
            case 1:
                c.Box(x - 0.3f, y - 0.36f, 0.6f, 0.72f, "#33497a", "#5f7ab0", "#1d2b4c", "#0b1120");
                c.Rect(x - 0.3f, y - 0.36f, 0.6f, 0.1f, "#9fb0cc");
                c.Rect(x - 0.08f, y - 0.3f, 0.16f, 0.6f, "#c9d6ea");
                c.Rect(x - 0.3f, y + 0.26f, 0.6f, 0.1f, "#1a2540");
                break;
            case 2:
                for (var i = 0; i < 4; i++)
                    c.Rect(x - 0.46f, y - 0.3f + i * 0.18f, 0.92f, 0.075f, "#aab4b8");
                c.Box(x - 0.32f, y - 0.42f, 0.64f, 0.84f, "#23282b", "#3b4347", "#101314", "#060708");
                c.Dot(x - 0.2f, y - 0.3f, "#5a6368", 2);
                c.Rect(x - 0.06f, y - 0.2f, 0.06f, 0.4f, "#59636a");
                break;
            case 4:
                c.Disc(x, y, 0.3f, "#1d0603");
                c.Disc(x, y, 0.26f, "#d6332a");
                c.Disc(x - 0.07f, y - 0.07f, 0.12f, "#ff7f68");
                c.Dot(x - 0.09f, y - 0.1f, "#ffd9d2", 2);
                c.Rect(x - 0.14f, y + 0.22f, 0.28f, 0.1f, "#8e989c");
                break;
            default:
                c.Disc(x, y, 0.3f, "#2b1a06");
                c.Disc(x, y, 0.26f, "#dc9d35");
                c.Disc(x - 0.06f, y - 0.08f, 0.12f, "#f6c871");
                c.Rect(x - 0.16f, y + 0.2f, 0.08f, 0.18f, "#8e989c");
                c.Rect(x + 0.08f, y + 0.2f, 0.08f, 0.18f, "#8e989c");
                break;
        }
    }

    private void Draw()
    {
        var c = _canvas;
        var now = Now;
        c.CopyFrom(_background);

        foreach (var pad in Pads)
        {
            var (x, y) = Centre(pad.Hole);
            if (pad.Scorched)
                c.Disc(x, y, 0.5f, "#1a0d04");
            if (pad.Big)
                c.Box(x - 0.36f, y - 0.36f, 0.72f, 0.72f, "#d9a846", "#f5de9c", "#9a6d20", "#4a3410");
            else
            {
                c.Disc(x, y, 0.34f, "#9a6d20");
                c.Disc(x, y, 0.31f, "#d9a846");
                c.Disc(x - 0.1f, y - 0.1f, 0.14f, "#f3dc9a");
            }

            var bad = pad.Damage / Board!.BurnLimit;
            if (bad > 0.25f)
                c.Ring(x, y, pad.Big ? 0.4f : 0.35f, "#5a2a08");
            if (bad > 0.6f)
                c.Disc(x, y, 0.3f, "#5a2a08");
            c.Disc(x, y, 0.1f, "#140e06");
        }

        for (var i = 0; i < Routes.Count; i++)
            PaintWire(c, i);

        foreach (var pad in Pads)
        {
            var (x, y) = Centre(pad.Hole);
            if (!Soldering)
            {
                c.Disc(x, y, 0.39f, "#10171a");
                c.Disc(x, y, 0.34f, "#eef6ee");
                c.Disc(x, y, 0.28f, WireColors[pad.Wire % 6]);
                c.Text(((char) ('A' + pad.Wire)).ToString(), x + c.Px / 2, y + 0.3f, pad.Wire is 2 or 5 ? "#1b1206" : "#ffffff", 2);
                continue;
            }

            if (pad.Solder < 15f)
                c.Disc(x, y, 0.08f, "#e0a05c");
            PaintBlob(c, pad, x, y);
            if (pad.Heat > 70f)
            {
                c.Arc(x, y, 0.56f, 1f, HardCanvas.Hex("#04140e"));
                c.Arc(x, y, 0.56f, pad.Heat / 430f, HardCanvas.Hex(pad.Heat < SolderBoard.MeltHeat ? "#5ab4ff" : pad.Heat < SolderBoard.HotHeat ? "#6fe08a" : "#ff6a55"));
            }
            else if (pad.Solder > 2f && Judge(pad) != SolderJoint.Good)
                PaintWarning(c, x, y);
        }

        foreach (var pad in Pads)
        {
            var (x, y) = Centre(pad.Hole);
            var full = (now - pad.FullAt) / 0.35f;
            if (full < 1f)
                c.Arc(x, y, 0.5f + full * 0.35f, 1f, HardCanvas.Hex("#6fe08a").WithAlpha(1f - full));
            var good = (now - pad.GoodAt) / 0.6f;
            if (good >= 1f)
                continue;
            for (var i = 0; i < 8; i++)
            for (var d = 0; d < 3; d++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 4f + 0.3f);
                var r = 0.36f + good * 0.5f + d * 0.07f;
                c.Dot(x + cos * r, y + sin * r, HardCanvas.Hex("#fff0aa").WithAlpha(1f - good), 2);
            }
        }

        foreach (var smoke in _smoke)
        {
            var q = (now - smoke.Time) / 1.5f;
            c.Disc(smoke.At.X + MathF.Sin(q * 5f + smoke.Time * 1000f) * 0.12f, smoke.At.Y - q * 1.7f, 0.08f + q * 0.3f,
                HardCanvas.Hex(smoke.Color).WithAlpha(0.22f * (1f - q)));
        }

        if (Soldering && !Locked && _inside)
            PaintTools(c, now);
    }

    private void PaintWire(HardCanvas c, int wire)
    {
        var route = Routes[wire];
        if (route.Count < 2)
            return;

        // Stop short of the pads, so the letters and solder stay clear.
        var points = route.Select(Centre).ToList();
        var start = points[0] + Toward(points[0], points[1]);
        var end = Wired(wire) ? points[^1] + Toward(points[^1], points[^2]) : points[^1];
        points[0] = start;
        points[^1] = end;

        Run(0.06f, 5, "#06231a66");
        Run(0f, 5, "#10251c");
        Run(0f, 3, WireColors[wire % 6]);
        Run(-0.03f, 1, "#ffffff55");

        static Vector2 Toward(Vector2 a, Vector2 b) => new(Math.Sign(b.X - a.X) * 0.34f, Math.Sign(b.Y - a.Y) * 0.34f);

        void Run(float offset, int width, string color)
        {
            var o = new Vector2(offset, offset);
            for (var i = 1; i < points.Count; i++)
                c.Line(points[i - 1] + o, points[i] + o, color, width);
        }
    }

    private void PaintBlob(HardCanvas c, Pad pad, float x, float y)
    {
        if (pad.Solder < 2f)
            return;

        var molten = pad.Heat >= SolderBoard.SetHeat;
        var cold = pad.Cold && !molten;
        var r = 0.14f + 0.2f * Math.Min(1f, pad.Solder / 75f) + Math.Max(0f, pad.Solder - Board!.MaxSolder) / 60f * 0.16f;
        c.Disc(x + 0.05f, y + 0.06f, r, "#06231a66");
        c.Disc(x, y, r, cold ? "#4e5457" : molten ? "#9fb6c0" : "#79868c");
        c.Disc(x, y, r - c.Px, cold ? "#7d8280" : molten ? "#dfeef4" : "#b7c3c9");
        c.Disc(x - r * 0.3f, y - r * 0.3f, r * 0.45f, cold ? "#90958f" : molten ? "#ffffff" : "#e8f0f3");
        if (molten)
            c.Ring(x, y, r + c.Px * 2f, "#ffb76a99");
        if (cold)
        {
            c.Dot(x + 0.1f, y - 0.1f, "#3d4040", 2);
            c.Dot(x - 0.12f, y + 0.07f, "#3d4040", 2);
        }
        else
            c.Dot(x - r * 0.42f, y - r * 0.45f, "#ffffff", 2);

        if (Judge(pad) == SolderJoint.Blob)
            return;
        c.Disc(x, y, 0.08f, "#8a5a2c");
        c.Dot(x - 0.03f, y - 0.03f, "#f0c48c", 2);
    }

    private static void PaintWarning(HardCanvas c, float x, float y)
    {
        for (var i = 0; i < 7; i++)
            c.Rect(x + 0.36f - i * 0.037f - c.Px, y - 0.57f + i * 0.055f - c.Px, i * 0.075f + 0.1f + 2 * c.Px, 0.055f + 2 * c.Px, "#1b1206");
        for (var i = 0; i < 7; i++)
            c.Rect(x + 0.36f - i * 0.037f, y - 0.57f + i * 0.055f, i * 0.075f + 0.1f, 0.055f, "#ffd35a");
        c.Rect(x + 0.345f, y - 0.44f, 0.045f, 0.1f, "#1b1206");
        c.Rect(x + 0.345f, y - 0.3f, 0.045f, 0.045f, "#1b1206");
    }

    /// <summary>The iron comes in from the lower right, the solder or the copper wick from the lower left.</summary>
    private void PaintTools(HardCanvas c, float now)
    {
        var p = c.Px;
        var (x, y) = _iron;
        var shift = _feeding && !Wick ? (int) (now / 0.09f) % 3 * p : 0f;
        for (var k = 0f; k < 2.9f; k += p)
        {
            var (fx, fy) = (x - 0.22f - 0.86f * k, y + 0.26f + 0.5f * k);
            if (Wick)
            {
                c.Rect(fx, fy, 3 * p, 3 * p, "#10171a");
                c.Rect(fx, fy, 2 * p, 2 * p, (int) (k / p) % 3 != 0 ? "#c06f38" : "#f2b47e");
                continue;
            }

            c.Rect(fx, fy, 3 * p, 3 * p, "#55626a");
            c.Rect(fx, fy, 2 * p, 2 * p, (int) ((k + shift) / p) % 4 < 2 ? "#e8f0f3" : "#aeb9bf");
        }

        for (var pass = 0; pass < 2; pass++)
        for (var k = 5.4f; k >= 0f; k -= p / 2f)
        {
            var (width, light, fill, dark) = k switch
            {
                < 0.45f => (2, "#e8975c", "#ffb070", "#7d3f16"),
                < 0.95f => (3, "#eaf2f5", "#b7c3c9", "#6d787d"),
                < 2.9f => (5, "#f2f8fa", Dirt > 0.55f ? "#7c6246" : Dirt > 0.3f ? "#9fa79c" : "#cfd8dc", "#78848a"),
                < 3.5f => (7, "#79838a", "#454d52", "#23282b"),
                _ => (8, "#5e9ade", "#2f6fb0", "#1b4372"),
            };
            var (cx, cy) = (x + 0.7071f * k, y + 0.7071f * k);
            var half = width / 2f * p;
            if (pass == 0)
            {
                c.Rect(cx - half - p, cy - half - p, (width + 2) * p, (width + 2) * p, "#10171a");
                continue;
            }

            c.Rect(cx - half, cy - half, width * p, width * p, fill);
            c.Rect(cx - half, cy - half, p, width * p, light);
            c.Rect(cx + half - p, cy - half, p, width * p, dark);
        }

        c.Dot(x - 0.04f, y - 0.04f, "#ffd9a0", 2);
    }

    #endregion
}
