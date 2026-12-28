using System.Linq;
using System.Numerics;
using Content.Shared._ReclamationProject.Bombs;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.Utility;
using Robust.Shared.Input;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using G = Content.Shared._ReclamationProject.Bombs.BombGeometry;

namespace Content.Client._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - the inside of the bomb: the wire tangle, the code display, the parts and their manual, or the core.</summary>
public sealed class BombDefuseCanvas : Control
{
    private static readonly Color[] WireColors = { BombColors.Red, Color.FromHex("#4aa3ff"), Color.FromHex("#ffe14a"), Color.FromHex("#dcdcd6") };
    private static readonly Color[] CoreColors = { BombColors.Red, Color.FromHex("#5c5c68"), Color.FromHex("#ffe14a"), Color.FromHex("#e8e8e4"), Color.FromHex("#4fb03a") };
    private static readonly Color[] LampColors = { Color.FromHex("#ff4a3d"), Color.FromHex("#ffd83a"), Color.FromHex("#5be04a"), Color.FromHex("#4aa3ff") };

    /// <summary>The game's own sprites, and where in their 32 x 32 the picture starts.</summary>
    private static readonly Dictionary<string, (string Rsi, string State, int X, int Y)> Sprites = new()
    {
        ["Igniter"] = ("Objects/Devices/igniter.rsi", "icon", 8, 6),
        ["Battery"] = ("Objects/Power/power_cells.rsi", "antique", 10, 11),
        ["Timer"] = ("Objects/Devices/timer.rsi", "timer", 8, 9),
        ["Board"] = ("Objects/Misc/module.rsi", "cpuboard", 6, 10),
        ["Clockwork"] = ("Objects/Misc/module.rsi", "clock_mod", 7, 9),
        ["Radio"] = ("Objects/Misc/module.rsi", "radio", 9, 6),
        ["PlugBoard"] = ("Objects/Misc/module.rsi", "charger_wire", 6, 11),
        ["Coil"] = ("Objects/Misc/module.rsi", "cell", 10, 11),
        ["CutterBlades"] = ("Objects/Tools/wirecutters.rsi", "cutters", 0, 0),
        ["CutterGrip"] = ("Objects/Tools/wirecutters.rsi", "cutters-cutty-thingy", 0, 0),
    };

    /// <summary>The face the bomb pulls when it says it was kidding (user, 2026-12-28).</summary>
    private static readonly string[] EvilFace =
    {
        "#..............#",
        "##............##",
        "###.########.###",
        ".###........###.",
        ".#............#.",
        "#..##......##..#",
        "#..####..####..#",
        "#...###..###...#",
        "#....##..##....#",
        "#..............#",
        "#.############.#",
        "#.#.##.##.##.#.#",
        ".#.##########.#.",
        ".#..#.#..#.#..#.",
        "..##.######.##..",
        "....########....",
    };
    /// <summary>How long the failsafe hatch takes to slam shut, and to open again.</summary>
    private const float HatchTime = 0.18f;

    private readonly Dictionary<string, Texture> _textures = new();
    private readonly Font[] _fonts;
    private BombDefuseBuiState? _state;
    private Vector2 _mouse = new(-100f);
    private bool _drag;
    private bool _waiting;
    private float _clock;
    private float _locked;
    private float _hatch;
    private float _fake;

    // The panel: how far each bolt is turned (1 is out), how far it has fallen since, and the one being turned.
    private readonly float[] _turned = new float[G.BoltCount];
    private readonly float[] _fallen = new float[G.BoltCount];
    private int _bolt = -1;

    // The wires: how they ran before they last moved, how long they are still moving, and the steel plate over them.
    private const float WireTime = 0.7f;
    private const int WireLength = 94;
    private const int PlateWidth = 24;
    private const float PlateLeft = 14f;
    private const float PlateRight = 82f;
    private List<int[]> _oldWires = new();
    private float _moving;
    private float _plate = 50f;
    private float? _grab;

    // The part in hand, the ones falling out of sight, and the one that won't come off.
    private int _held = -1;
    private readonly List<(BombLoose Kind, Vector2 At, float Time)> _falling = new();
    private int _stuck = -1;
    private float _shake;

    // The core: how high it is held (0 to 1), where the mouse wants it, and whether its wires have been in reach yet.
    private float _height;
    private float _wanted;
    private bool _raised;

    /// <summary>The failsafe hatch is shut.</summary>
    public bool Locked => _locked > 0f;
    /// <summary>The bomb is pretending to be defused.</summary>
    public bool Faking => _fake > 0f;

    public readonly List<int> Typed = new();
    public event Action<int>? OnWire;
    /// <summary>A part, and whether its wire is to be cut rather than the part lifted.</summary>
    public event Action<int, bool>? OnPart;
    public event Action<int>? OnSwitch;
    public event Action<int>? OnCore;
    public event Action<int>? OnBolt;

    public BombDefuseCanvas()
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        Font Load(string name, int size) => new VectorFont(cache.GetResource<FontResource>($"/Fonts/NotoSans/NotoSans-{name}.ttf"), size);
        _fonts = new[] { Load("Regular", 9), Load("Bold", 11), Load("Bold", 20) };
        foreach (var (id, sprite) in Sprites)
            _textures[id] = new SpriteSpecifier.Rsi(new ResPath(sprite.Rsi), sprite.State).Frame0();
        MinSize = new Vector2(G.Width, G.Height);
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    public void UpdateState(BombDefuseBuiState state)
    {
        // A part that just came out is in your hand, if you are still holding on. Otherwise it falls.
        if (state.Step == BombDefuseComponent.PartsStep && _state?.Parts.Count == state.Parts.Count && state.Locked <= 0f)
        {
            for (var i = 0; i < state.Parts.Count; i++)
            {
                if (!state.Parts[i].Out || _state.Parts[i].Out)
                    continue;
                if (_held != i)
                    _falling.Add((state.Parts[i].Kind, new Vector2(state.Parts[i].X, state.Parts[i].Y), 0f));
            }
        }
        else
        {
            _held = -1;
            _falling.Clear();
        }

        if (state.Step != _state?.Step)
        {
            Typed.Clear();
            _oldWires.Clear();
            _moving = 0f;
            _grab = null;
            _plate = 50f;
        }
        else if (_state is { Step: 1 } old && old.Wires.Count == state.Wires.Count
                 && Enumerable.Range(0, old.Wires.Count).Any(i => !old.Wires[i].Rows.SequenceEqual(state.Wires[i].Rows)))
        {
            // They crawl to their new places, and the plate slams somewhere else (user, 2026-12-28).
            _oldWires = old.Wires.Select(WireHeights).ToList();
            _moving = WireTime;
            _grab = null;
            _plate = IoCManager.Resolve<IRobustRandom>().NextFloat(PlateLeft, PlateRight);
        }

        // So does the core, whenever the hatch shuts on it.
        if (state.Step != _state?.Step || state.Locked > 0f)
        {
            _drag = false;
            _height = _wanted = 0f;
            _raised = false;
        }

        for (var i = 0; i < state.Bolts.Length && i < G.BoltCount; i++)
        {
            // Out is out, and one the server wouldn't have goes back in. The rest stay where they were turned to.
            if (state.Bolts[i])
                _turned[i] = 1f;
            else if (_turned[i] >= 1f || state.Step != _state?.Step)
                _turned[i] = _fallen[i] = 0f;
        }

        _locked = state.Locked;
        _fake = state.Fake;
        _waiting = false;
        _state = state;
    }

    private float Scale => Math.Min(PixelSize.X / G.Width, PixelSize.Y / G.Height);
    private Vector2 Origin => new((PixelSize.X - G.Width * Scale) / 2f, (PixelSize.Y - G.Height * Scale) / 2f);
    private Vector2 ToBomb(Vector2 pixel) => (pixel - Origin) / Scale;

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || _state == null || Locked || Faking)
            return;

        var pos = ToBomb(args.RelativePixelPosition);
        if (_state.Step == BombDefuseComponent.PanelStep)
        {
            for (var i = 0; i < G.BoltCount; i++)
            {
                if (_turned[i] < 1f && (pos - G.BoltAt(i)).Length() < 24f)
                    _bolt = i;
            }

            args.Handle();
        }
        else if (_state.Step == 1)
        {
            ClickWires(pos / G.Pixel);
            args.Handle();
        }
        else if (_state.Step == BombDefuseComponent.PartsStep)
        {
            ClickParts(pos / G.Pixel);
            args.Handle();
        }
        else if (_state.Step == BombDefuseComponent.CoreStep && !_waiting)
        {
            ClickCore(pos);
            args.Handle();
        }
    }

    private void ClickWires(Vector2 at)
    {
        if (_moving > 0f)
            return;
        if (at.X >= _plate && at.X < _plate + PlateWidth)
        {
            _grab = at.X - _plate;
            return;
        }

        // Its number, or anywhere along the wire itself. The top one if they cross.
        var hit = -1;
        for (var i = 0; i < _state!.Wires.Count; i++)
        {
            var wire = _state.Wires[i];
            if (wire.Cut)
                continue;
            var x = (int) at.X - 14;
            if (at.X < 15f ? Math.Abs(at.Y - 6.5f - i * 7) < 3.5f : x < WireLength && Math.Abs(at.Y - 0.5f - WireHeights(wire)[x]) < 2.2f)
                hit = i;
        }

        if (hit >= 0)
            OnWire?.Invoke(hit);
    }

    /// <summary>The topmost part or wire here, or -1.</summary>
    private (int Part, bool Wire) PartAt(Vector2 at)
    {
        for (var i = _state!.Parts.Count - 1; i >= 0; i--)
        {
            var part = _state.Parts[i];
            if (part.Out)
                continue;
            if (G.Touches(part, at.X, at.Y))
                return (i, false);
            if (part is { Wire: not null, WireCut: false } && G.WireDistance(part, at - new Vector2(0.5f)) < 1.8f)
                return (i, true);
        }

        return (-1, false);
    }

    private void ClickParts(Vector2 at)
    {
        for (var i = 0; i < _state!.Switches.Length; i++)
        {
            if (at.X < 23 + i * 12 || at.X >= 34 + i * 12 || at.Y < 48 || at.Y >= 59)
                continue;
            OnSwitch?.Invoke(i);
            return;
        }

        var (part, wire) = PartAt(at);
        if (part < 0)
            return;
        if (!wire && G.Covered(_state.Parts, part))
        {
            _stuck = part;
            _shake = 0.3f;
        }
        else if (!wire)
            _held = part;
        OnPart?.Invoke(part, wire);
    }

    private void ClickCore(Vector2 pos)
    {
        // The wires first: they hang right under the core.
        if (_height >= G.CoreReach)
        {
            for (var i = 0; i < _state!.CoreWires.Count; i++)
            {
                if (_state.CoreWires[i].Cut || (pos - G.CoreClip(i, _height, _clock)).Length() > 13f)
                    continue;
                OnCore?.Invoke(i);
                return;
            }
        }

        var off = Vector2.Abs(pos - G.CoreAt(_height, _clock));
        if (off.X > 30f || off.Y > 38f)
            return;
        _drag = true;
        _wanted = _height;
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;
        _drag = false;
        _grab = null;
        _bolt = -1;
        if (_held >= 0 && _state is { } state && _held < state.Parts.Count && state.Parts[_held].Out)
        {
            var (w, h) = G.PartSize(state.Parts[_held].Kind);
            _falling.Add((state.Parts[_held].Kind, _mouse / G.Pixel - new Vector2(w, h) / 2f, 0f));
        }

        _held = -1;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _mouse = ToBomb(args.RelativePixelPosition);
        if (_grab is { } grab)
            _plate = Math.Clamp(_mouse.X / G.Pixel - grab, PlateLeft, PlateRight);
        if (_drag && !_waiting && _state is { Step: BombDefuseComponent.CoreStep })
        {
            var y = ToBomb(args.RelativePixelPosition).Y;
            _wanted = Math.Clamp((y - G.CoreDown) / (G.CoreUp - G.CoreDown), 0f, 1f);
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _clock += Math.Min(0.05f, args.DeltaSeconds);
        _shake = Math.Max(0f, _shake - args.DeltaSeconds);
        for (var i = _falling.Count - 1; i >= 0; i--)
        {
            var (kind, at, time) = _falling[i];
            _falling[i] = (kind, at, time + args.DeltaSeconds);
            if (time > 0.6f)
                _falling.RemoveAt(i);
        }

        if (Locked)
        {
            _locked = Math.Max(0f, _locked - args.DeltaSeconds);
            _hatch = _locked < HatchTime ? _locked / HatchTime : Math.Min(1f, _hatch + args.DeltaSeconds / HatchTime);
            return;
        }

        _hatch = 0f;
        _moving = Math.Max(0f, _moving - args.DeltaSeconds);
        if (Faking)
        {
            _fake = Math.Max(0f, _fake - args.DeltaSeconds);
            return;
        }

        if (_state is { Step: BombDefuseComponent.PanelStep })
            TurnBolts(Math.Min(0.05f, args.DeltaSeconds));
        if (_state is { Step: BombDefuseComponent.CoreStep } && !_waiting)
            MoveCore(Math.Min(0.05f, args.DeltaSeconds));
    }

    private void TurnBolts(float time)
    {
        for (var i = 0; i < G.BoltCount; i++)
        {
            if (_turned[i] >= 1f)
                _fallen[i] = Math.Min(1f, _fallen[i] + time * 2f);
        }

        if (_bolt < 0)
            return;
        _turned[_bolt] += time / G.BoltTime;
        if (_turned[_bolt] < 1f)
            return;
        _turned[_bolt] = 1f;
        OnBolt?.Invoke(_bolt);
        _bolt = -1;
    }

    /// <summary>It is heavy: it only comes up slowly, and sinks when nobody holds it. Faster after every mistake.</summary>
    private void MoveCore(float time)
    {
        if (_drag)
            _height = _wanted > _height ? Math.Min(_wanted, _height + G.CoreLift * time) : _wanted;
        else
            _height = Math.Max(0f, _height - G.CoreSink * _state!.Speed * time);

        _raised |= _height >= G.CoreReach;
        if (!_raised || _height > 0f)
            return;

        // All the way back down onto its contacts.
        _drag = false;
        _raised = false;
        _waiting = true;
        OnCore?.Invoke(BombCoreMessage.Dropped);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        if (_state != null && Scale > 0f)
            Paint(new HandlePaint(this, handle));
    }

    private sealed class HandlePaint(BombDefuseCanvas canvas, DrawingHandleScreen handle) : BombPaint
    {
        private readonly float _scale = canvas.Scale;
        private readonly Vector2 _origin = canvas.Origin;

        // Edges land on whole screen pixels, so neighbours never leave a gap.
        private UIBox2 Snap(int x, int y, int w, int h)
        {
            var size = G.Pixel * _scale;
            return new UIBox2(MathF.Round(_origin.X + x * size), MathF.Round(_origin.Y + y * size),
                MathF.Round(_origin.X + (x + w) * size), MathF.Round(_origin.Y + (y + h) * size));
        }

        public override void Px(int x, int y, int w, int h, Color color)
        {
            if (w > 0 && h > 0)
                handle.DrawRect(Snap(x, y, w, h), color);
        }

        public override void Sprite(string id, int x, int y, Color? modulate = null)
        {
            var sprite = Sprites[id];
            handle.DrawTextureRect(canvas._textures[id], Snap(x - sprite.X, y - sprite.Y, 32, 32), modulate);
        }

        public override void Text(string text, float x, float y, Color color, BombFont font = BombFont.Normal, bool left = false)
        {
            var size = handle.GetDimensions(canvas._fonts[(int) font], text, _scale);
            var at = _origin + new Vector2(x, y) * _scale - new Vector2(left ? 0f : size.X / 2f, size.Y / 2f);
            handle.DrawString(canvas._fonts[(int) font], at, text, _scale, color);
        }

        public override float Width(string text, BombFont font)
            => handle.GetDimensions(canvas._fonts[(int) font], text, _scale).X / _scale;
    }

    /// <summary>The whole picture. Public so a test can look at it without a screen.</summary>
    public void Paint(BombPaint paint)
    {
        if (_state == null)
            return;
        paint.Px(0, 0, 128, 60, Color.FromHex("#1b1e21"));
        switch (_state.Step)
        {
            case 1:
                PaintWires(paint, _state);
                break;
            case 2:
                PaintCode(paint, _state);
                break;
            case BombDefuseComponent.PartsStep:
                PaintParts(paint, _state);
                break;
            case BombDefuseComponent.CoreStep:
                PaintCore(paint, _state);
                break;
            case BombDefuseComponent.PanelStep:
                PaintPanel(paint);
                break;
        }

        if (_hatch > 0f)
            PaintHatch(paint);
    }

    private void PaintWires(BombPaint paint, BombDefuseBuiState state)
    {
        paint.Case(0, 0, 128, 60, 2, 2);
        for (var i = 0; i < state.Wires.Count; i++)
        {
            var wire = state.Wires[i];
            var color = state.Tested == i ? Color.White : WireColors[wire.Color];
            var heights = WireHeights(wire);
            if (_moving > 0f && i < _oldWires.Count)
            {
                var t = 1f - _moving / WireTime;
                t = t * t * (3 - 2 * t);
                for (var x = 0; x < heights.Length; x++)
                    heights[x] = (int) MathF.Round(MathHelper.Lerp(_oldWires[i][x], heights[x], t));
            }

            PaintWire(paint, heights, color);
        }

        for (var i = 0; i < state.Wires.Count; i++)
        {
            var wire = state.Wires[i];
            var y = 6 + i * 7;
            var end = 6 + wire.Rows[^1] * 7;
            if (wire.Cut)
            {
                // A gap with bare copper on both sides.
                paint.Px(18, y - 1, 6, 3, BombColors.FloorPlate);
                paint.Px(17, y, 2, 1, BombColors.Copper);
                paint.Px(23, y, 2, 1, BombColors.Copper);
            }

            paint.Box(3, y - 3, 12, 7, BombColors.Case);
            paint.Px(13, y - 1, 2, 3, BombColors.Copper);
            paint.Text((i + 1).ToString(), 42, y * 5 + 2.5f, Color.White);
            paint.Box(106, end - 3, 20, 7, state.Tested == i ? BombColors.DarkGreen : BombColors.Case);
            paint.Px(106, end - 1, 2, 3, BombColors.Copper);
            if (_moving <= 0f)
                paint.Text(Loc.GetString($"bomb-defuse-part-{wire.Part.ToString().ToLowerInvariant()}"), 584, end * 5 + 2.5f, Color.White);
        }

        // The steel plate, on its rails, with a grip to slide it by.
        var plate = (int) MathF.Round(_plate);
        paint.Px(plate + 1, 3, PlateWidth, 56, BombColors.Shadow);
        paint.Box(plate, 1, PlateWidth, 58, BombColors.Case, BombColors.CaseLight, BombColors.CaseDark);
        paint.Hazard(plate + 3, 4, 18, 4);
        paint.Hazard(plate + 3, 52, 18, 4);
        paint.Screw(plate + 2, 10);
        paint.Screw(plate + 20, 10);
        paint.Screw(plate + 2, 48);
        paint.Screw(plate + 20, 48);
        paint.Hole(plate + 7, 22, 10, 16, BombColors.CaseDark);
        for (var k = 0; k < 5; k++)
            paint.Px(plate + 9, 25 + k * 2, 6, 1, BombColors.Shine);
    }

    /// <summary>How high a wire runs at every pixel. Straight at both ends, smooth bends in between.</summary>
    private static int[] WireHeights(BombWire wire)
    {
        var rows = new[] { wire.Rows[0], wire.Rows[0], wire.Rows[1], wire.Rows[2], wire.Rows[3], wire.Rows[4], wire.Rows[4] };
        var heights = new int[WireLength];
        var part = 0;
        for (var x = 0; x < heights.Length; x++)
        {
            var at = 72.5f + x * G.Pixel;
            while (part < G.Columns.Length - 2 && at > G.Columns[part + 1])
                part++;
            var t = Math.Clamp((at - G.Columns[part]) / (G.Columns[part + 1] - G.Columns[part]), 0f, 1f);
            t = t * t * (3 - 2 * t);
            heights[x] = (int) MathF.Round(6 + 7 * MathHelper.Lerp(rows[part], rows[part + 1], t));
        }

        return heights;
    }

    private static void PaintWire(BombPaint paint, int[] heights, Color color)
    {
        var dark = BombColors.Shade(color, -0.65f);
        var middle = BombColors.Shade(color, -0.25f);
        var light = BombColors.Shade(color, 0.25f);
        for (var layer = 0; layer < 2; layer++)
        {
            for (var x = 0; x < heights.Length; x++)
            {
                // Up to the next column's height, so steep bits stay in one piece.
                var next = x + 1 < heights.Length ? heights[x + 1] : heights[x];
                var top = Math.Min(heights[x], next);
                var bottom = Math.Max(heights[x], next);
                if (layer == 0)
                {
                    paint.Px(14 + x, top - 2, 1, bottom - top + 5, dark);
                    continue;
                }

                paint.Px(14 + x, top - 1, 1, bottom - top + 3, middle);
                paint.Px(14 + x, top - 1, 1, 1, light);
                paint.Px(14 + x, top, 1, bottom - top + 1, color);
            }
        }
    }

    private void PaintCode(BombPaint paint, BombDefuseBuiState state)
    {
        paint.Case(0, 0, 128, 60, 2, 2);

        // What the code box is wired up to, on both sides of it.
        paint.Wire(new Vector2(20, 14), new Vector2(42, 14), BombColors.Red);
        paint.Wire(new Vector2(20, 30), new Vector2(42, 30), WireColors[1]);
        paint.Wire(new Vector2(20, 46), new Vector2(42, 46), WireColors[2]);
        paint.Wire(new Vector2(86, 18), new Vector2(110, 18), WireColors[1]);
        paint.Wire(new Vector2(86, 42), new Vector2(110, 42), BombColors.Red);
        foreach (var (id, x, y) in new[] { ("Battery", 12, 9), ("Board", 9, 24), ("Timer", 11, 41), ("Clockwork", 98, 11), ("PlugBoard", 98, 37) })
        {
            paint.Sprite(id, x + 1, y + 1, BombColors.Shadow);
            paint.Sprite(id, x, y);
        }

        paint.Screen(38, 1, 52, 58);
        for (var i = 0; i <= state.Guesses.Count && i < 7; i++)
        {
            var guess = i < state.Guesses.Count ? state.Guesses[i] : null;
            for (var k = 0; k < G.CodeLength; k++)
            {
                var color = guess == null ? BombColors.Rim : guess.Marks[k] switch
                {
                    BombMark.Right => BombColors.DarkGreen,
                    BombMark.WrongSpot => BombColors.DarkAmber,
                    _ => BombColors.CaseDark,
                };
                paint.Px(42 + k * 11, 4 + i * 8, 10, 7, color);
                if (guess != null)
                    paint.Px(42 + k * 11, 4 + i * 8, 10, 1, BombColors.Shade(color, 0.25f));
                var digit = guess != null ? guess.Digits[k].ToString() : k < Typed.Count ? Typed[k].ToString() : "_";
                paint.Text(digit, 235 + k * 55, 37 + i * 40, guess == null ? BombColors.ScreenText : Color.White, BombFont.Big);
            }
        }
    }

    private void PaintParts(BombPaint paint, BombDefuseBuiState state)
    {
        paint.Case(1, 1, 78, 58, 10, 11);

        // The outside: a lamp, the serial number and the switches.
        var lamp = LampColors[(int) state.Lamp];
        var lit = (int) (_clock * 2) % 2 == 0;
        paint.Text(Loc.GetString("bomb-manual-lamp"), 40, 32, Color.White, BombFont.Small);
        paint.Hole(12, 3, 7, 7, BombColors.CaseDark);
        paint.Px(13, 4, 5, 5, BombColors.Shade(lamp, lit ? 0f : -0.4f));
        paint.Px(14, 5, 1, 1, BombColors.Shade(lamp, lit ? 0.7f : 0f));
        paint.Text(Loc.GetString("bomb-manual-serial"), 180, 32, Color.White, BombFont.Small);
        paint.Box(43, 3, 31, 7, Color.FromHex("#c9b36a"));
        paint.Text(state.Serial, 293, 32.5f, BombColors.Ink);
        paint.Text(Loc.GetString("bomb-manual-switch"), 66, 267, Color.White, BombFont.Small);
        for (var i = 0; i < state.Switches.Length; i++)
        {
            var x = 23 + i * 12;
            var up = state.Switches[i];
            paint.Hole(x, 48, 11, 10, BombColors.CaseDark);
            paint.Px(x + 4, 50, 2, 6, BombColors.Rim);
            paint.Px(x + 3, up ? 49 : 54, 4, 3, BombColors.Shine);
            paint.Px(x + 3, up ? 51 : 56, 4, 1, BombColors.CaseLight);
            paint.Px(x + 8, up ? 50 : 55, 1, 1, up ? BombColors.Green : BombColors.Red);
            paint.Text((i + 1).ToString(), x * 5 + 11, 266, Color.White, BombFont.Small);
        }

        // The steel core everything is mounted around, with the igniter in the middle of it.
        paint.Disc(40, 29, 14, BombColors.Rim);
        paint.Disc(40, 29, 13, BombColors.CaseLight);
        paint.Disc(41, 30, 12, BombColors.CaseDark);
        paint.Disc(40, 29, 12, BombColors.Case);
        paint.Disc(40, 29, 9, BombColors.Rim);
        paint.Disc(40, 29, 8, BombColors.Floor);
        foreach (var (x, y) in new[] { (40, 18), (40, 40), (29, 29), (51, 29), (32, 21), (48, 21), (32, 37), (48, 37) })
            paint.Px(x, y, 1, 1, BombColors.Shine);

        // A bracket behind each side, so the parts sit on something.
        foreach (var x in new[] { 6, 56 })
        {
            paint.Hole(x, 13, 19, 33, BombColors.CaseDark);
            paint.Screw(x + 1, 14);
            paint.Screw(x + 16, 14);
            paint.Screw(x + 1, 43);
            paint.Screw(x + 16, 43);
        }

        for (var i = 0; i < state.Parts.Count; i++)
        {
            var part = state.Parts[i];
            if (part.Wire is { } wire)
                PaintPartWire(paint, part, LampColors[(int) wire]);
            if (part.Out)
                continue;
            var x = part.X + (_stuck == i && _shake > 0f ? (int) MathF.Round(MathF.Sin(_clock * 60f)) : 0);
            paint.Sprite(part.Kind.ToString(), x + 1, part.Y + 1, BombColors.Shadow);
            paint.Sprite(part.Kind.ToString(), x, part.Y);
        }

        PaintManual(paint, state);

        foreach (var (kind, at, time) in _falling)
            paint.Sprite(kind.ToString(), (int) at.X, (int) (at.Y + time * time * 160f), Color.White.WithAlpha(Math.Clamp(1f - time / 0.6f, 0f, 1f)));

        var mouse = _mouse / G.Pixel;
        if (_held >= 0 && _held < state.Parts.Count && state.Parts[_held].Out)
        {
            var kind = state.Parts[_held].Kind;
            var (w, h) = G.PartSize(kind);
            paint.Sprite(kind.ToString(), (int) mouse.X - w / 2 + 2, (int) mouse.Y - h / 2 + 3, BombColors.Shadow);
            paint.Sprite(kind.ToString(), (int) mouse.X - w / 2, (int) mouse.Y - h / 2);
            return;
        }

        // What the mouse is on.
        var (over, onWire) = PartAt(mouse);
        if (over < 0 || Locked)
            return;
        var hovered = state.Parts[over];
        var name = onWire
            ? Loc.GetString("bomb-defuse-loose-wire", ("color", Loc.GetString($"bomb-defuse-color-{hovered.Wire.ToString()!.ToLowerInvariant()}")))
            : Loc.GetString($"bomb-defuse-loose-{hovered.Kind.ToString().ToLowerInvariant()}");
        if (onWire)
        {
            paint.Sprite("CutterBlades", (int) mouse.X - 3, (int) mouse.Y - 16, BombColors.Red);
            paint.Sprite("CutterGrip", (int) mouse.X - 3, (int) mouse.Y - 16);
        }

        var width = (int) (paint.Width(name, BombFont.Normal) / G.Pixel) + 4;
        var left = Math.Clamp((int) mouse.X - width / 2, 0, 128 - width);
        var above = mouse.Y > 12 ? (int) mouse.Y - 9 : (int) mouse.Y + 5;
        paint.Box(left, above, width, 6, BombColors.Floor);
        paint.Text(name, (left + width / 2f) * 5, above * 5 + 15, Color.White);
    }

    private static void PaintPartWire(BombPaint paint, BombLoosePart part, Color color)
    {
        var (from, bend, to) = G.WirePath(part);
        if (!part.WireCut)
        {
            paint.Wire(from, bend, color);
            paint.Wire(bend, to, color);
        }
        else
        {
            // Cut near the terminal: bare copper on the stub that is left there.
            if (!part.Out)
                paint.Wire(from, bend, color);
            paint.Wire(bend, to, color, 0.7f);
            var end = Vector2.Lerp(bend, to, 0.6f);
            paint.Px((int) end.X, (int) end.Y, 1, 1, BombColors.Copper);
        }

        paint.Box((int) to.X - 2, (int) to.Y - 1, 5, 3, BombColors.Steel);
    }

    private static void PaintManual(BombPaint paint, BombDefuseBuiState state)
    {
        paint.Px(81, 2, 47, 58, BombColors.Shadow);
        paint.Px(80, 1, 47, 58, BombColors.Rim);
        paint.Px(81, 1, 45, 57, BombColors.Paper);
        paint.Px(81, 1, 45, 1, BombColors.PaperLight);
        paint.Px(81, 57, 45, 1, BombColors.PaperDark);
        paint.Text(Loc.GetString("bomb-manual-title"), 518, 17, BombColors.InkRed);
        const float line = 13f;
        var y = 34f;
        foreach (var page in state.Manual)
        {
            paint.Text(page.Title, 410, y, BombColors.InkRed, left: true);
            y += line + 1;
            foreach (var rule in page.Lines)
            {
                var row = string.Empty;
                var x = 410f;
                foreach (var word in rule.Split(' '))
                {
                    var longer = row.Length == 0 ? word : $"{row} {word}";
                    if (x + paint.Width(longer, BombFont.Small) > 626f)
                    {
                        paint.Text(row, x, y, BombColors.Ink, BombFont.Small, true);
                        y += line;
                        x = 420f;
                        longer = word;
                    }

                    row = longer;
                }

                paint.Text(row, x, y, BombColors.Ink, BombFont.Small, true);
                y += line;
            }

            y += 4;
        }
    }

    // The panel that covers it all: a warning plate, and six bolts in deep holes.
    private void PaintPanel(BombPaint paint)
    {
        paint.Case(0, 0, 128, 60, 2, 2);
        paint.Box(6, 3, 116, 54, BombColors.Case, BombColors.CaseLight, BombColors.CaseDark);
        paint.Box(30, 6, 68, 48, BombColors.Shade(BombColors.Case, -0.12f));
        paint.Hazard(36, 21, 56, 18);
        paint.Box(39, 24, 50, 12, BombColors.Amber);
        paint.Text(Loc.GetString("bomb-defuse-panel-warning"), 320, 149, BombColors.Rim, BombFont.Big);
        for (var i = 0; i < G.BoltCount; i++)
        {
            var at = G.BoltAt(i) / G.Pixel;
            var (x, y) = ((int) at.X, (int) at.Y);
            paint.Disc(x, y, 5, BombColors.CaseDark);
            if (_turned[i] >= 1f)
            {
                paint.Disc(x, y, 3, BombColors.Rim);
                paint.Px(x - 1, y + 2, 3, 1, BombColors.CaseLight);
                if (_fallen[i] < 1f)
                    PaintBolt(paint, x, y + (int) (_fallen[i] * _fallen[i] * 24f), _fallen[i] * 9f, 2, 1f - _fallen[i]);
                continue;
            }

            // It rises out of its hole as it turns.
            var lift = (int) (_turned[i] * 2.9f);
            PaintBolt(paint, x, y - lift, _turned[i] * 19f, lift, 1f);
            if (_bolt != i)
                continue;
            for (var k = 0; k < (int) (_turned[i] * 28f); k++)
            {
                var angle = MathF.Tau * k / 28f - MathF.PI / 2f;
                paint.Px((int) MathF.Round(x + MathF.Cos(angle) * 7f), (int) MathF.Round(y + MathF.Sin(angle) * 7f), 1, 1, BombColors.Green);
            }
        }
    }

    private static void PaintBolt(BombPaint paint, int x, int y, float turn, int lift, float alpha)
    {
        Color Fade(Color color) => color.WithAlpha(color.A * alpha);
        paint.Disc(x + lift / 2, y + 1 + lift, 4, Fade(BombColors.Shadow));
        paint.Disc(x, y, 4, Fade(BombColors.Rim));
        paint.Disc(x, y, 3, Fade(BombColors.Steel));
        paint.Px(x - 1, y - 3, 3, 1, Fade(BombColors.Shine));
        paint.Px(x - 1, y + 3, 3, 1, Fade(BombColors.CaseLight));

        // The slot has four ways to lie, which reads as turning.
        var way = (int) (turn / (MathF.PI / 4f)) % 4;
        for (var k = -2; k <= 2; k++)
        {
            var (dx, dy) = way switch { 0 => (k, 0), 1 => (k, -k), 2 => (0, k), _ => (k, k) };
            paint.Px(x + dx, y + dy, 1, 1, Fade(BombColors.Rim));
        }
    }

    private void PaintCore(BombPaint paint, BombDefuseBuiState state)
    {
        var reach = _height >= G.CoreReach;
        var core = G.CoreAt(_height, _clock) / G.Pixel;
        var (x, y) = ((int) MathF.Round(core.X), (int) MathF.Round(core.Y));
        paint.Case(0, 0, 77, 60, 2, 2);

        // The housing it sits in.
        paint.Box(8, 35, 68, 24, BombColors.Case, BombColors.CaseLight, BombColors.CaseDark);
        paint.Hole(11, 38, 62, 19, BombColors.Rim);
        paint.Hazard(12, 36, 60, 2);

        // Its wires, from the housing up to the core.
        for (var i = 0; i < state.CoreWires.Count; i++)
        {
            var wire = state.CoreWires[i];
            var bottom = G.CoreAnchor(i) / G.Pixel;
            var clip = G.CoreClip(i, _height, _clock) / G.Pixel;
            var color = CoreColors[(int) wire.Color];
            if (wire.Cut)
            {
                paint.Wire(bottom, clip, color, 0f, 0.55f);
                var end = Vector2.Lerp(bottom, clip, 0.7f);
                paint.Px((int) end.X, (int) end.Y, 1, 2, BombColors.Copper);
            }
            else
            {
                paint.Wire(bottom, clip, color);
                paint.Wire(clip, new Vector2(x - 4 + i * 2, y + 6), color);
            }

            paint.Box((int) bottom.X - 2, (int) bottom.Y - 1, 5, 4, BombColors.Steel);
        }

        // The core itself: a fusion core, standing up, with a grip on top.
        var body = Color.FromHex("#e0a010");
        for (var column = -5; column <= 5; column++)
        {
            var side = 0.35f - Math.Abs(column + 2) * 0.13f;
            paint.Px(x + column, y - 7, 1, 14, BombColors.Shade(body, side));
            paint.Px(x + column, y - 7, 1, 3, BombColors.Shade(BombColors.CaseDark, side));
            paint.Px(x + column, y + 5, 1, 2, BombColors.Shade(BombColors.CaseDark, side));
        }

        paint.Px(x - 6, y - 7, 1, 14, BombColors.Rim);
        paint.Px(x + 6, y - 7, 1, 14, BombColors.Rim);
        paint.Px(x - 5, y - 8, 11, 1, BombColors.Rim);
        paint.Px(x - 5, y + 7, 11, 1, BombColors.Rim);
        paint.Px(x - 3, y - 2, 7, 5, BombColors.Rim);
        paint.Px(x - 2, y - 1, 5, 3, (int) (_clock * 3) % 2 == 0 ? BombColors.Red : BombColors.DarkRed);
        paint.Px(x - 3, y - 11, 7, 3, BombColors.Rim);
        paint.Px(x - 2, y - 10, 5, 1, _drag ? Color.White : BombColors.Steel);

        // Where each wire can be cut, once it is up far enough.
        for (var i = 0; i < state.CoreWires.Count; i++)
        {
            var wire = state.CoreWires[i];
            if (wire.Cut)
                continue;
            var clip = G.CoreClip(i, _height, _clock) / G.Pixel;
            var (cx, cy) = ((int) clip.X, (int) clip.Y);
            paint.Px(cx - 2, cy - 2, 5, 5, reach ? Color.White : BombColors.Rim);
            paint.Px(cx - 1, cy - 1, 3, 3, CoreColors[(int) wire.Color]);
            var light = wire.Color is BombCoreColor.White or BombCoreColor.Yellow;
            paint.Text(CoreName(wire.Color)[..1].ToUpperInvariant(), cx * 5 + 2.5f, cy * 5 + 2.5f, light ? Color.Black : Color.White);
        }

        // The bomb's screen says which wires, in which order.
        paint.Screen(79, 1, 48, 41);
        if (Faking)
            PaintFake(paint, state);
        else
        {
            paint.Text(Loc.GetString("bomb-defuse-core-screen"), 515, 28, BombColors.ScreenText);
            for (var i = 0; i < state.CoreOrder.Count; i++)
            {
                var row = 9 + i * 8;
                if (i == state.CoreCut)
                    paint.Px(82, row, 42, 7, BombColors.DarkGreen);
                paint.Text($"{i + 1}  {CoreName(state.CoreOrder[i]).ToUpperInvariant()}", 515, row * 5 + 17, i < state.CoreCut ? BombColors.DarkGreen : BombColors.ScreenText, BombFont.Big);
            }
        }

        // How high it is, and how high it has to be.
        paint.Hole(79, 44, 48, 7, BombColors.Rim);
        paint.Px(81, 46, (int) (44 * _height), 3, reach ? BombColors.Green : BombColors.Amber);
        paint.Px(81 + (int) (44 * G.CoreReach), 45, 1, 5, Color.White);
        paint.Text(Loc.GetString(reach ? "bomb-defuse-core-reach" : "bomb-defuse-core-low"), 515, 274, reach ? BombColors.Green : BombColors.Amber);
    }

    // It is over. No it isn't (user, 2026-12-28).
    private void PaintFake(BombPaint paint, BombDefuseBuiState state)
    {
        var color = state.Kidding ? BombColors.Amber : (int) (_fake * 3) % 2 == 0 ? Color.White : BombColors.ScreenText;
        var line = state.Kidding ? "bomb-defuse-fake-kidding-" : "bomb-defuse-fake-screen-";
        var shake = state.Kidding ? MathF.Sin(_clock * 40f) * 2f : 0f;
        var top = state.Kidding ? 146 : 92;
        paint.Text(Loc.GetString(line + "1"), 515 + shake, top, color, BombFont.Big);
        paint.Text(Loc.GetString(line + "2"), 515 - shake, top + 30, color, BombFont.Big);
        if (!state.Kidding)
            return;

        // It laughs: the face bounces up and down.
        var bounce = (int) (MathF.Abs(MathF.Sin(_clock * 9f)) * 2.5f);
        for (var row = 0; row < EvilFace.Length; row++)
        {
            for (var column = 0; column < EvilFace[row].Length; column++)
            {
                if (EvilFace[row][column] == '#')
                    paint.Px(95 + column, 7 - bounce + row, 1, 1, BombColors.Amber);
            }
        }
    }

    // The failsafe: two plates slam shut over the lot, and stay shut for a moment.
    private void PaintHatch(BombPaint paint)
    {
        var half = (int) MathF.Round(30 * _hatch);
        paint.Px(0, 0, 128, half, BombColors.Case);
        paint.Px(0, 60 - half, 128, half, BombColors.Case);
        paint.Px(0, half - 6, 128, 1, BombColors.CaseLight);
        paint.Hazard(0, half - 5, 128, 4);
        paint.Px(0, half - 1, 128, 1, BombColors.Rim);
        paint.Px(0, 60 - half, 128, 1, BombColors.Rim);
        paint.Hazard(0, 61 - half, 128, 4);
        paint.Px(0, 65 - half, 128, 1, BombColors.CaseDark);
        for (var x = 6; x < 128; x += 23)
        {
            paint.Screw(x, half - 24);
            paint.Screw(x, 82 - half);
        }

        if (_hatch < 1f)
            return;
        paint.Screen(24, 21, 80, 18);
        paint.Text(Loc.GetString("bomb-defuse-failsafe"), 320, 149, (int) (_clock * 4) % 2 == 0 ? BombColors.Amber : BombColors.ScreenText, BombFont.Big);
    }

    private static string CoreName(BombCoreColor color) => Loc.GetString($"bomb-defuse-core-{color.ToString().ToLowerInvariant()}");
}
