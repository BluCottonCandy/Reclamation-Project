using System.Numerics;
using Content.Shared._ReclamationProject.Bombs;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using G = Content.Shared._ReclamationProject.Bombs.BombGeometry;

namespace Content.Client._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - the inside of the bomb: the wire tangle, the code display, or the detonator's channel.</summary>
public sealed class BombDefuseCanvas : Control
{
    private static readonly Color Back = Color.FromHex("#23272b");
    private static readonly Color Dark = Color.FromHex("#15181a");
    private static readonly Color Metal = Color.FromHex("#878787");
    private static readonly Color Plate = Color.FromHex("#444c52");
    private static readonly Color Green = Color.FromHex("#97c459");
    private static readonly Color DarkGreen = Color.FromHex("#3b6d11");
    private static readonly Color Amber = Color.FromHex("#efc027");
    private static readonly Color DarkAmber = Color.FromHex("#854f0b");
    private static readonly Color Red = Color.FromHex("#e24b4a");
    private static readonly Color[] WireColors = { Red, Color.FromHex("#378add"), Amber };
    private const float DetonatorSize = 8f;

    private readonly Font _font;
    private readonly Font _big;
    private BombDefuseBuiState? _state;
    private Vector2 _pos;
    private bool _drag;
    private bool _waiting;
    private float _clock;

    public readonly List<int> Typed = new();
    public event Action<int>? OnWire;
    public event Action<bool>? OnHands;

    public BombDefuseCanvas()
    {
        var cache = IoCManager.Resolve<IResourceCache>();
        _font = new VectorFont(cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 11);
        _big = new VectorFont(cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 20);
        MinSize = new Vector2(G.Width, G.Height);
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
    }

    public void UpdateState(BombDefuseBuiState state)
    {
        // A mistake or a new step puts the detonator back at the start.
        if (state.Step == 3 && (_state?.Step != 3 || _waiting))
            Return(state);
        if (state.Step != _state?.Step)
            Typed.Clear();
        _waiting = false;
        _state = state;
    }

    private void Return(BombDefuseBuiState state)
    {
        _drag = false;
        _pos = state.Path.Count > 0 ? state.Path[0] : default;
    }

    private float Scale => Math.Min(PixelSize.X / G.Width, PixelSize.Y / G.Height);
    private Vector2 Origin => new((PixelSize.X - G.Width * Scale) / 2f, (PixelSize.Y - G.Height * Scale) / 2f);
    private Vector2 ToBomb(Vector2 pixel) => (pixel - Origin) / Scale;

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || _state == null)
            return;

        var pos = ToBomb(args.RelativePixelPosition);
        if (_state.Step == 1 && pos.X < 150)
        {
            var row = (int) MathF.Round((pos.Y - G.RowTop) / G.RowGap);
            if (row >= 0 && row < _state.Wires.Count && !_state.Wires[row].Cut)
                OnWire?.Invoke(row);
            args.Handle();
        }
        else if (_state.Step == 3 && !_waiting && (pos - _pos).Length() < 18)
        {
            _drag = true;
            args.Handle();
        }
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function == EngineKeyFunctions.UIClick)
            _drag = false;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (!_drag || _waiting || _state is not { Step: 3 })
            return;

        // In small steps, so a fast mouse can't jump over a wall.
        var from = _pos;
        var to = ToBomb(args.RelativePixelPosition);
        var steps = Math.Max(1, (int) MathF.Ceiling((to - from).Length() / 3f));
        for (var i = 1; i <= steps; i++)
        {
            var next = Vector2.Lerp(from, to, i / (float) steps);
            if (G.DistanceToPath(_state.Path, next) > G.Slack || TouchesContact(next))
            {
                Finish(false);
                return;
            }

            _pos = next;
            if (next.X <= G.ExitX)
                continue;
            Finish(true);
            return;
        }
    }

    private bool TouchesContact(Vector2 pos)
    {
        foreach (var contact in _state!.Contacts)
        {
            if (G.TouchesContact(contact, pos, _clock))
                return true;
        }

        return false;
    }

    // Waits for the server's answer before anything else can happen.
    private void Finish(bool done)
    {
        _drag = false;
        _waiting = true;
        if (!done)
            _pos = _state!.Path[0];
        OnHands?.Invoke(done);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _clock += Math.Min(0.05f, args.DeltaSeconds);
        if (_state is { Step: 3 } && !_waiting && TouchesContact(_pos))
            Finish(false);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var s = Scale;
        var o = Origin;
        if (_state == null || s <= 0)
            return;

        void Rect(float x, float y, float w, float h, Color c)
            => handle.DrawRect(new UIBox2(o.X + x * s, o.Y + y * s, o.X + (x + w) * s, o.Y + (y + h) * s), c);
        void Thick(Vector2 a, Vector2 b, float width, Color c)
        {
            var dir = b - a;
            if (dir.LengthSquared() < 0.001f)
                return;
            var n = new Vector2(-dir.Y, dir.X) / dir.Length() * (width / 2f);
            var quad = new[] { o + (a + n) * s, o + (b + n) * s, o + (a - n) * s, o + (b - n) * s };
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, quad, c);
        }

        void Text(Font font, string text, float x, float y, Color c)
        {
            var size = handle.GetDimensions(font, text, s);
            handle.DrawString(font, o + new Vector2(x, y) * s - size / 2f, text, s, c);
        }

        Rect(0, 0, G.Width, G.Height, Back);
        switch (_state.Step)
        {
            case 1:
                for (var i = 0; i < _state.Wires.Count; i++)
                {
                    var wire = _state.Wires[i];
                    DrawWire(wire, 11, Dark, Thick);
                    DrawWire(wire, 6, _state.Tested == i ? Color.White : WireColors[wire.Color], Thick);
                }

                for (var i = 0; i < _state.Wires.Count; i++)
                {
                    var wire = _state.Wires[i];
                    var y = G.RowY(i);
                    var end = G.RowY(wire.Rows[^1]);
                    if (wire.Cut)
                        Rect(94, y - 9, 18, 18, Back);
                    Rect(20, y - 14, 50, 28, Plate);
                    Text(_font, (i + 1).ToString(), 45, y, Color.White);
                    Rect(540, end - 14, 90, 28, _state.Tested == i ? DarkGreen : Plate);
                    Text(_font, Loc.GetString($"bomb-defuse-part-{wire.Part.ToString().ToLowerInvariant()}"), 585, end, Color.White);
                }

                break;
            case 2:
                for (var i = 0; i <= _state.Guesses.Count; i++)
                {
                    var guess = i < _state.Guesses.Count ? _state.Guesses[i] : null;
                    for (var k = 0; k < G.CodeLength; k++)
                    {
                        var x = 225 + k * 50;
                        var color = guess == null ? Dark : guess.Marks[k] switch
                        {
                            BombMark.Right => DarkGreen,
                            BombMark.WrongSpot => DarkAmber,
                            _ => Plate,
                        };
                        Rect(x, 14 + i * 35, 40, 31, color);
                        var digit = guess != null ? guess.Digits[k].ToString() : k < Typed.Count ? Typed[k].ToString() : "_";
                        Text(_big, digit, x + 20, 29 + i * 35, guess == null ? Green : Color.White);
                    }
                }

                break;
            case 3:
                Channel(42, Metal);
                Channel(38, Dark);
                foreach (var contact in _state.Contacts)
                {
                    var closed = G.Closed(contact, _clock);
                    var color = closed ? Red : Plate;
                    var half = closed ? 19 : 4;
                    var p = contact.Pos;
                    if (contact.Vertical)
                    {
                        Rect(p.X - 19, p.Y - 4, half, 8, color);
                        Rect(p.X + 19 - half, p.Y - 4, half, 8, color);
                    }
                    else
                    {
                        Rect(p.X - 4, p.Y - 19, 8, half, color);
                        Rect(p.X - 4, p.Y + 19 - half, 8, half, color);
                    }
                }

                if (_state.Path.Count > 0)
                    Text(_font, Loc.GetString("bomb-defuse-hands-exit"), 608, _state.Path[^1].Y, Green);
                handle.DrawCircle(o + _pos * s, DetonatorSize * s, _drag ? Color.White : Amber);
                break;
        }

        void Channel(float width, Color c)
        {
            for (var i = 1; i < _state.Path.Count; i++)
            {
                // Square ends fill the corners.
                var a = _state.Path[i - 1];
                var b = _state.Path[i];
                var dir = (b - a).LengthSquared() < 0.001f ? Vector2.Zero : Vector2.Normalize(b - a) * (width / 2f);
                Thick(a - dir, b + dir, width, c);
            }
        }
    }

    private static void DrawWire(BombWire wire, float width, Color color, Action<Vector2, Vector2, float, Color> thick)
    {
        // Straight at both ends, smooth bends in between.
        var rows = new[] { wire.Rows[0], wire.Rows[0], wire.Rows[1], wire.Rows[2], wire.Rows[3], wire.Rows[4], wire.Rows[4] };
        var prev = new Vector2(G.Columns[0], G.RowY(rows[0]));
        for (var i = 1; i < rows.Length; i++)
        {
            var a = new Vector2(G.Columns[i - 1], G.RowY(rows[i - 1]));
            var b = new Vector2(G.Columns[i], G.RowY(rows[i]));
            for (var k = 1; k <= 14; k++)
            {
                var t = k / 14f;
                var next = new Vector2(MathHelper.Lerp(a.X, b.X, t), MathHelper.Lerp(a.Y, b.Y, t * t * (3 - 2 * t)));
                // A touch longer, so there are no gaps in the bends.
                var over = next == prev ? Vector2.Zero : Vector2.Normalize(next - prev) * 1.2f;
                thick(prev - over, next + over, width, color);
                prev = next;
            }
        }
    }
}
